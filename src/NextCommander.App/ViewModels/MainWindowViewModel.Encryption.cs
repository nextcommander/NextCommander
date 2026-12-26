using Avalonia.Input.Platform;
using Avalonia.Threading;
using NextCommander.App.Services;
using NextCommander.App.Views.Dialogs;
using NextCommander.Core.Commands;
using NextCommander.Core.Operations;
using NextCommander.Core.Vfs;
using NextCommander.Platform.Encryption;

using Nc = NextCommander.App.Services.Design.Nc;

namespace NextCommander.App.ViewModels;

/// <summary>
/// Files > Encryption (user's request, 19 December 2026): the selected local files encrypted with age (for the user's
/// own key, kept in the password store, or for other people's public keys) or GnuPG (a password), decrypted again, and
/// the user's public key copied for others. New files are made beside the originals; afterwards the originals can go to
/// the Recycle Bin.
/// </summary>
public partial class MainWindowViewModel
{
    /// <summary>Secrets kept here instead of the password store (tests).</summary>
    internal Dictionary<string, string>? SecretsOverride { get; set; }

    private void RegisterEncryptionCommands(CommandRegistry c)
    {
        c.Register("nc_Encrypt", "Encrypt the selected files (age for keys, GnuPG for a password)", _ => EncryptAsync());
        c.Register("nc_Decrypt", "Decrypt the selected .age / .gpg files", _ => DecryptAsync());
        c.Register("nc_CopyMyPublicKey", "Copy my public age key, so others can encrypt files for me", _ => CopyMyPublicKeyAsync());
    }

    /// <summary>The selection holds local files that are not encrypted and age or GnuPG is installed (the file list menu shows Encrypt...).</summary>
    public static bool EncryptAvailable(PanelViewModel panel) =>
        panel.GetSelectedEntries().Any(e => !e.IsDirectory && e.Path.IsLocal && !FileEncryption.IsEncrypted(e.Name)) && FileEncryption.Available().Count > 0;

    /// <summary>The selection holds encrypted local files (the file list menu shows Decrypt...).</summary>
    public static bool DecryptAvailable(PanelViewModel panel) =>
        panel.GetSelectedEntries().Any(e => !e.IsDirectory && e.Path.IsLocal && FileEncryption.IsEncrypted(e.Name));

    private async Task<string?> LoadSecretAsync(string id)
    {
        if (SecretsOverride is { } fake)
        {
            return fake.GetValueOrDefault(id);
        }
        return _remote?.Secrets is { } store && store.Contains(id) ? await store.GetAsync(id) : null;
    }

    private async Task<bool> SaveSecretAsync(string id, string secret)
    {
        if (SecretsOverride is { } fake)
        {
            fake[id] = secret;
            return true;
        }
        return _remote?.Secrets is { } store && await store.SetAsync(id, secret);
    }

    /// <summary>The user's age key from the password store, made with age-keygen and stored the first time; null: not possible (said).</summary>
    private async Task<string?> MyIdentityAsync(string title)
    {
        if (await LoadSecretAsync(FileEncryption.IdentitySecretId) is { Length: > 0 } identity)
        {
            return identity;
        }
        try
        {
            var made = await FileEncryption.NewIdentityAsync(CancellationToken.None);
            if (!await SaveSecretAsync(FileEncryption.IdentitySecretId, made))
            {
                await _dialogs.ShowMessageAsync(title, "Your key could not be kept in the password store.");
                return null;
            }
            return made;
        }
        catch (IOException ex)
        {
            await _dialogs.ShowMessageAsync(title, ex.Message);
            return null;
        }
    }

    /// <summary>No program for it: said, with an offer to install one under Extra programs.</summary>
    private async Task OfferEncryptionProgramsAsync(string title)
    {
        if (await _dialogs.ConfirmAsync(title, "Encrypting needs age or GnuPG. Install one under Tools > Extra programs?", "Extra programs..."))
        {
            await ExecuteAsync("nc_ExternalTools");
        }
    }

    public async Task EncryptAsync()
    {
        const string title = "Encrypt";
        var files = ActivePanel.GetSelectedEntries().Where(e => !e.IsDirectory && e.Path.IsLocal && !FileEncryption.IsEncrypted(e.Name)).ToList();
        if (files.Count == 0)
        {
            await _dialogs.ShowMessageAsync(title, "Select files of this computer (a folder can be packed first).");
            return;
        }
        var methods = FileEncryption.Available();
        if (methods.Count == 0)
        {
            await OfferEncryptionProgramsAsync(title);
            return;
        }
        var rows = methods.Select(m => m switch
        {
            EncryptionMethod.AgeMyKey => new QuickListItem("For my key (age)", "Only you can open them; the key is in the password store", m),
            EncryptionMethod.AgeRecipients => new QuickListItem("For other people's keys (age)...", "Their public keys (age1… or ssh-…); you can open them too", m),
            _ => new QuickListItem("With a password (GnuPG)", "Anyone who knows the password can open them", m),
        }).ToList();
        if (await _dialogs.ShowQuickListAsync($"Encrypt {files.Count} files", rows) is not { Item.Value: EncryptionMethod method })
        {
            return;
        }
        var recipients = new List<string>();
        string? password = null;
        if (method == EncryptionMethod.GpgPassword)
        {
            password = await _dialogs.PromptPasswordAsync(title, "The password for the encrypted files:");
            if (string.IsNullOrEmpty(password))
            {
                return;
            }
            if (await _dialogs.PromptPasswordAsync(title, "The same password again:") != password)
            {
                await _dialogs.ShowMessageAsync(title, "The passwords are not the same.");
                return;
            }
        }
        else
        {
            if (await MyIdentityAsync(title) is not { } identity)
            {
                return;
            }
            recipients.Add(await FileEncryption.RecipientOfAsync(identity, CancellationToken.None));
            if (method == EncryptionMethod.AgeRecipients)
            {
                var typed = await _dialogs.PromptAsync(title, "Their public keys (age1… or ssh-ed25519 …), separated by commas:", string.Join(", ", _settings.EncryptionRecipients), false,
                    new PromptOptions(Icon: Nc.Icons.Lock, ConfirmText: "Encrypt", Validate: RecipientsProblem));
                if (string.IsNullOrWhiteSpace(typed))
                {
                    return;
                }
                var others = SplitRecipients(typed);
                _settings.EncryptionRecipients = others;
                recipients.AddRange(others.Where(o => !recipients.Contains(o, StringComparer.Ordinal)));
            }
        }
        var job = CryptoJob.Encrypt([.. files.Select(f => f.Path.Path)], method, recipients, password);
        job.Interaction = new UiJobInteraction(_dialogs);
        var panel = ActivePanel;
        await RunJobAsync(job, queue: false, source: panel, files);
        if (job.Created.Count == 0 || job.State is not (JobState.Completed or JobState.CompletedWithErrors))
        {
            return;
        }
        var encrypted = files.Where(f => job.Created.Any(c => c.StartsWith(f.Path.Path, StringComparison.Ordinal))).ToList();
        if (encrypted.Count > 0 && await _dialogs.ConfirmAsync(title,
            encrypted.Count == 1 ? $"“{encrypted[0].Name}” is encrypted. Move the original to the Recycle Bin?" : $"{encrypted.Count} files are encrypted. Move the originals to the Recycle Bin?",
            "Move to the Recycle Bin"))
        {
            var delete = new DeleteJob(_registry, encrypted, TrashService) { Interaction = new UiJobInteraction(_dialogs) };
            await RunJobAsync(delete, queue: false, source: panel, encrypted);
        }
    }

    public async Task DecryptAsync()
    {
        const string title = "Decrypt";
        var files = ActivePanel.GetSelectedEntries().Where(e => !e.IsDirectory && e.Path.IsLocal && FileEncryption.IsEncrypted(e.Name)).ToList();
        if (files.Count == 0)
        {
            await _dialogs.ShowMessageAsync(title, "Select encrypted files (.age, .gpg, .pgp, .asc) of this computer.");
            return;
        }
        var needsAge = files.Any(f => !FileEncryption.IsGpgFile(f.Name));
        var needsGpg = files.Any(f => FileEncryption.IsGpgFile(f.Name));
        if ((needsAge && FileEncryption.Age is null) || (needsGpg && FileEncryption.Gpg is null))
        {
            await OfferEncryptionProgramsAsync(title);
            return;
        }
        var identity = needsAge ? await LoadSecretAsync(FileEncryption.IdentitySecretId) : null;
        var job = CryptoJob.Decrypt([.. files.Select(f => f.Path.Path)], identity,
            (name, _) => Dispatcher.UIThread.InvokeAsync(() => _dialogs.PromptPasswordAsync(title, $"The password of “{name}”:")));
        job.Interaction = new UiJobInteraction(_dialogs);
        await RunJobAsync(job, queue: false, source: ActivePanel, files);
    }

    public async Task CopyMyPublicKeyAsync()
    {
        const string title = "My public key";
        if (FileEncryption.AgeKeygen is null)
        {
            await OfferEncryptionProgramsAsync(title);
            return;
        }
        if (await MyIdentityAsync(title) is not { } identity)
        {
            return;
        }
        var recipient = await FileEncryption.RecipientOfAsync(identity, CancellationToken.None);
        if (Clipboard is not null)
        {
            await Clipboard.SetTextAsync(recipient);
            RecordClipboardText(recipient);
        }
        await _dialogs.ShowMessageAsync(title, $"Your public key is on the clipboard. Others encrypt files for you with it:\n\n{recipient}");
    }

    private static List<string> SplitRecipients(string text) =>
        [.. text.Split([',', ';', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.Ordinal)];

    private static string? RecipientsProblem(string text)
    {
        var keys = SplitRecipients(text);
        if (keys.Count == 0)
        {
            return "Give at least one public key.";
        }
        return keys.Select(FileEncryption.RecipientProblem).FirstOrDefault(p => p is not null);
    }
}
