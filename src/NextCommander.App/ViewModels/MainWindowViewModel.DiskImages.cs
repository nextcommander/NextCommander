using NextCommander.App.Services;
using NextCommander.Core.Vfs;
using NextCommander.Platform;

namespace NextCommander.App.ViewModels;

/// <summary>
/// macOS disk images (user's request, 5 December 2026): Enter mounts a .dmg like Finder (its license agreed to, its
/// password given) and opens its volume; nc_InstallApp copies the app it holds into Applications or opens its installer.
/// </summary>
public sealed partial class MainWindowViewModel
{
    /// <summary>Where apps are installed; null: /Applications, or ~/Applications when it is not writable (tests set it).</summary>
    public string? AppInstallTarget { get; set; }

    /// <summary>Moves an installed app that is replaced away; null: the system's trash (tests set it).</summary>
    public Func<string, Task>? MoveToTrash { get; set; }

#pragma warning disable CA1863 // the pattern is the translation of the running language
    /// <summary>A text of the language files filled in.</summary>
    private static string Translated(string pattern, params object[] args) =>
        string.Format(System.Globalization.CultureInfo.CurrentCulture, Core.Localization.Localizer.T(pattern), args);
#pragma warning restore CA1863

    private Task TrashAsync(string path) => (MoveToTrash ?? (p => _platform.MoveToTrashAsync(p, CancellationToken.None)))(path);

    /// <summary>What mounting asks the user: the license (Agree / Disagree) and the password of an encrypted image.</summary>
    private DiskImages.MountQuestions MountQuestions(string image) => new()
    {
        AgreeToLicense = async text => await _dialogs.ChooseAsync("License agreement", text, ["Agree", "Disagree"]) == 0,
        AskPassword = () => _dialogs.PromptPasswordAsync("Disk image password", Translated("{0} is encrypted. Type its password:", Path.GetFileName(image))),
    };

    /// <summary>Mounts the image and gives its folder; null when the user said no (license, password) or it failed (said).</summary>
    private async Task<string?> MountWithQuestionsAsync(string image, string title)
    {
        try
        {
            return await DiskImages.MountAsync(image, MountQuestions(image), CancellationToken.None);
        }
        catch (OperationCanceledException)
        {
            return null; // refused by the user: nothing to say
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await _dialogs.ShowMessageAsync(title, ex.Message);
            return null;
        }
    }

    /// <summary>The panel on a mounted image's folder, the cursor on what can be installed from it.</summary>
    private Task OpenMountedAsync(string folder) =>
        ActivePanel.NavigateAsync(VfsPath.Local(folder), MacAppInstaller.FindInstallables(folder).Select(Path.GetFileName).FirstOrDefault());

    /// <summary>Enter on a .dmg (macOS, no association of the user): mounted like Finder does, its volume opened.</summary>
    private async Task<bool> MountAppleImageOnEnterAsync(VfsEntry entry)
    {
        if (!OperatingSystem.IsMacOS() || !entry.Path.IsLocal || !DiskImages.IsAppleImage(entry.Name))
        {
            return false;
        }
        if (await MountWithQuestionsAsync(entry.Path.Path, "Mount disc image") is { } folder)
        {
            await OpenMountedAsync(folder);
        }
        return true;
    }

    /// <summary>
    /// nc_InstallApp: the app or installer package under the cursor, the one on the .dmg under the cursor (mounted first)
    /// or on the mounted image the panel shows. An app is copied into Applications (the same app there: replaced after a
    /// question, the old one to the trash); a package opens in Apple's Installer. Then the image can be unmounted.
    /// </summary>
    private async Task InstallAppAsync()
    {
        const string title = "Install application";
        if (!OperatingSystem.IsMacOS())
        {
            await _dialogs.ShowMessageAsync(title, "Installing applications from disk images is for macOS.");
            return;
        }
        var cursor = ActivePanel.CursorItem?.Entry;
        string? image = null;
        string? folder = null;
        string? chosen = null;
        if (cursor is { Path.IsLocal: true } c && (MacApplications.IsBundle(c.Path.Path) || (!c.IsDirectory && MacAppInstaller.IsPackage(c.Name))))
        {
            chosen = c.Path.Path;
            image = await DiskImages.ImageOfFolderAsync(Path.GetDirectoryName(chosen)!, CancellationToken.None);
        }
        else if (cursor is { IsDirectory: false, Path.IsLocal: true } file && DiskImages.IsAppleImage(file.Name))
        {
            image = file.Path.Path;
            if ((folder = await MountWithQuestionsAsync(image, title)) is null)
            {
                return;
            }
        }
        else if (ActivePanel.CurrentPath is { IsLocal: true } here
            && await DiskImages.ImageOfFolderAsync(here.Path, CancellationToken.None) is { } mountedImage)
        {
            image = mountedImage;
            folder = here.Path;
        }
        else
        {
            await _dialogs.ShowMessageAsync(title, "Put the cursor on an app, an installer package or a .dmg disk image, or open a mounted disk image.");
            return;
        }

        if (chosen is null)
        {
            var found = MacAppInstaller.FindInstallables(folder!);
            if (found.Count == 0)
            {
                await _dialogs.ShowMessageAsync(title, Translated("There is no app or installer package on {0}.", Path.GetFileName(image ?? folder!)));
                return;
            }
            chosen = found.Count == 1 ? found[0]
                : (await _dialogs.ShowQuickListAsync(title, [.. found.Select(f => new QuickListItem(Path.GetFileName(f), null, f))]))?.Item.Value as string;
            if (chosen is null)
            {
                return;
            }
        }

        if (MacAppInstaller.IsPackage(chosen))
        {
            _platform.OpenWithDefaultApp(chosen); // Apple's Installer
            return;
        }
        var target = AppInstallTarget ?? MacAppInstaller.TargetFolder();
        var name = Path.GetFileName(chosen.TrimEnd('/'));
        string installed;
        try
        {
            var existing = Path.Combine(target, name);
            if (Directory.Exists(existing))
            {
                if (!await _dialogs.ConfirmAsync(title, Translated("{0} is already in {1}. Replace it? The installed one goes to the trash.", name, target), "Replace"))
                {
                    return;
                }
                await TrashAsync(existing);
            }
            installed = await MacAppInstaller.InstallAppAsync(chosen, target, CancellationToken.None);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await _dialogs.ShowMessageAsync(title, ex.Message);
            return;
        }

        // the panel shows the installed app (and leaves the image, which it would keep busy)
        await ActivePanel.NavigateAsync(VfsPath.Local(target), name);
        if (image is null)
        {
            return;
        }
        var answer = await _dialogs.ChooseAsync(title, Translated("{0} is installed in {1}.", name, target),
            ["Unmount and move the image to the trash", "Unmount", "Keep mounted"]);
        if (answer is not (0 or 1))
        {
            return;
        }
        try
        {
            if (await DiskImages.MountedAtAsync(image, CancellationToken.None) is { } mounted
                && OtherPanel.CurrentPath is { IsLocal: true } other && IsInsideFolder(other.Path, mounted)
                && Path.GetDirectoryName(image) is { } imageFolder)
            {
                await OtherPanel.NavigateAsync(VfsPath.Local(imageFolder), Path.GetFileName(image));
            }
            await DiskImages.UnmountAsync(image, CancellationToken.None);
            if (answer == 0)
            {
                await _platform.MoveToTrashAsync(image, CancellationToken.None);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await _dialogs.ShowMessageAsync(title, ex.Message);
        }
    }
}
