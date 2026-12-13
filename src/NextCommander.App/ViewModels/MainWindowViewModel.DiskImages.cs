using NextCommander.App.Services;
using NextCommander.Core.Vfs;
using NextCommander.Platform;
using NextCommander.Platform.Linux;

namespace NextCommander.App.ViewModels;

/// <summary>
/// macOS disk images (user's request, 5 December 2026): Enter mounts a .dmg like Finder (its license agreed to, its
/// password given) and opens its volume; nc_InstallApp copies the app it holds into Applications or opens its installer.
/// Linux: a .deb / .rpm opens its install window the same way.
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
        AskPassword = again => _dialogs.PromptPasswordAsync("Disk image password", again
            ? Translated("Wrong password. Type the password of {0} again:", Path.GetFileName(image))
            : Translated("{0} is encrypted. Type its password:", Path.GetFileName(image))),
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

    /// <summary>
    /// Enter or a double click on a .dmg (macOS, no association of the user): mounted like Finder does; the install window
    /// when it holds an app or an installer package (user's request, 5 December 2026), the panel staying where it is
    /// (user's request, 12 December 2026: the volume opened first, then the window), else its volume opened.
    /// </summary>
    private async Task<bool> MountAppleImageOnEnterAsync(VfsEntry entry)
    {
        if (!OperatingSystem.IsMacOS() || !entry.Path.IsLocal || !DiskImages.IsAppleImage(entry.Name))
        {
            return false;
        }
        if (await MountWithQuestionsAsync(entry.Path.Path, "Mount disc image") is { } folder)
        {
            if (MacAppInstaller.FindInstallables(folder) is { Count: > 0 } items)
            {
                await ShowInstallWindowAsync(entry.Path.Path, folder, items);
            }
            else
            {
                await OpenMountedAsync(folder);
            }
        }
        return true;
    }

    /// <summary>
    /// nc_InstallApp (the file list menu's Install...): the install window (<see cref="Views.Dialogs.InstallAppWindow"/>,
    /// like Finder's image window) for the app or installer package under the cursor, the ones on the .dmg under the
    /// cursor (mounted first) or on the mounted image the panel shows.
    /// </summary>
    private async Task InstallAppAsync()
    {
        const string title = "Install application";
        if (LinuxPackageInstaller.Supported)
        {
            if (ActivePanel.CursorItem?.Entry is { IsDirectory: false, Path.IsLocal: true } package && LinuxPackageInstaller.IsPackage(package.Name))
            {
                await ShowPackageWindowAsync(package.Path.Path);
            }
            else
            {
                await _dialogs.ShowMessageAsync(title, "Put the cursor on a .deb or .rpm package.");
            }
            return;
        }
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

        var items = chosen is not null ? [chosen] : MacAppInstaller.FindInstallables(folder!);
        if (items.Count == 0)
        {
            await _dialogs.ShowMessageAsync(title, Translated("There is no app or installer package on {0}.", Path.GetFileName(image ?? folder!)));
            return;
        }
        await ShowInstallWindowAsync(image, folder ?? Path.GetDirectoryName(chosen!)!, items);
    }

    /// <summary>
    /// Enter or a double click on a .deb / .rpm (Linux, no association of the user): the install window, as a .dmg's on
    /// macOS (user's request, 13 December 2026); Ctrl+PgDn still opens the package as a folder.
    /// </summary>
    private async Task<bool> InstallLinuxPackageOnEnterAsync(VfsEntry entry)
    {
        if (!LinuxPackageInstaller.Supported || !entry.Path.IsLocal || entry.IsDirectory || !LinuxPackageInstaller.IsPackage(entry.Name))
        {
            return false;
        }
        await ShowPackageWindowAsync(entry.Path.Path);
        return true;
    }

    private Task ShowPackageWindowAsync(string package) =>
        _dialogs.ShowInstallPackageAsync(new Views.Dialogs.InstallPackageRequest
        {
            PackagePath = package,
            MoveToTrash = async path =>
            {
                await TrashAsync(path);
                await ActivePanel.RefreshAsync();
            },
        });

    /// <summary>The install window for the apps / packages on a volume (of the image, when it is a mounted one).</summary>
    private async Task ShowInstallWindowAsync(string? image, string volume, IReadOnlyList<string> items)
    {
        await _dialogs.ShowInstallAppAsync(new Views.Dialogs.InstallAppRequest
        {
            Title = Path.GetFileName(volume.TrimEnd('/')),
            ImagePath = image,
            Items = items,
            TargetFolder = AppInstallTarget ?? MacAppInstaller.TargetFolder(),
            MoveToTrash = TrashAsync,
            Open = _platform.OpenWithDefaultApp, // an app starts, a package opens in Apple's Installer
            ShowInFolder = installed => ActivePanel.NavigateAsync(VfsPath.Local(Path.GetDirectoryName(installed)!), Path.GetFileName(installed)),
            Eject = trash => EjectImageAsync(image!, trash),
        });
    }

    /// <summary>
    /// The volume nc_Eject acts on (macOS): the one under the cursor (a volume's folder in /Volumes), else the one the
    /// active panel is on; null when neither can be ejected.
    /// </summary>
    public string? VolumeToEject()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return null;
        }
        if (ActivePanel.CursorItem?.Entry is { IsDirectory: true, Path.IsLocal: true } folder && NextCommander.Platform.MacOS.MacVolumes.CanEject(folder.Path.Path))
        {
            return folder.Path.Path.TrimEnd('/');
        }
        return ActivePanel.CurrentPath is { IsLocal: true } here ? NextCommander.Platform.MacOS.MacVolumes.VolumeOf(here.Path) : null;
    }

    /// <summary>
    /// nc_Eject (user's request, 5 December 2026: the file list's and the drives' right-click menus on macOS): the panels
    /// on the volume leave it first (they would keep it busy): to the disk image's folder, else the home folder.
    /// </summary>
    public async Task EjectAsync(string? root = null)
    {
        const string title = "Eject";
        root ??= VolumeToEject();
        if (root is null)
        {
            await _dialogs.ShowMessageAsync(title, OperatingSystem.IsMacOS()
                ? "Put the cursor on an external disk or a mounted disk image, or open one."
                : "Ejecting from here is for macOS; on Windows use the drive's own menu.");
            return;
        }
        var image = await DiskImages.ImageOfFolderAsync(root, CancellationToken.None);
        var away = image is not null && Path.GetDirectoryName(image) is { } imageFolder && Directory.Exists(imageFolder) && !IsInsideFolder(imageFolder, root)
            ? (Folder: imageFolder, Cursor: Path.GetFileName(image))
            : (Folder: Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Cursor: (string?)null);
        foreach (var panel in new[] { ActivePanel, OtherPanel })
        {
            if (panel.CurrentPath is { IsLocal: true } here && IsInsideFolder(here.Path, root))
            {
                await panel.NavigateAsync(VfsPath.Local(away.Folder), away.Cursor ?? Path.GetFileName(root));
            }
        }
        try
        {
            await NextCommander.Platform.MacOS.MacVolumes.EjectAsync(root, CancellationToken.None);
        }
        catch (IOException ex)
        {
            await _dialogs.ShowMessageAsync(title, ex.Message);
        }
        finally
        {
            Left.RefreshDrives();
            Right.RefreshDrives();
            if (ActivePanel.CurrentPath is { IsLocal: true } shown && !IsInsideFolder(shown.Path, root))
            {
                await ActivePanel.RefreshAsync(); // a /Volumes listing loses the volume
            }
        }
    }

    /// <summary>The install window's eject: panels on the image's volume go to the image's folder first (they would keep it busy).</summary>
    private async Task EjectImageAsync(string image, bool trash)
    {
        try
        {
            if (await DiskImages.MountedAtAsync(image, CancellationToken.None) is { } mounted && Path.GetDirectoryName(image) is { } imageFolder)
            {
                foreach (var panel in new[] { ActivePanel, OtherPanel })
                {
                    if (panel.CurrentPath is { IsLocal: true } here && IsInsideFolder(here.Path, mounted))
                    {
                        await panel.NavigateAsync(VfsPath.Local(imageFolder), Path.GetFileName(image));
                    }
                }
                await DiskImages.UnmountAsync(image, CancellationToken.None);
            }
            if (trash)
            {
                await TrashAsync(image);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await _dialogs.ShowMessageAsync("Install application", ex.Message);
        }
    }
}
