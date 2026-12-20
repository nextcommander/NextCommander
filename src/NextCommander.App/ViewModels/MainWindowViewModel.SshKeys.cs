using Avalonia.Input.Platform;
using NextCommander.Core.Config;
using NextCommander.Core.Ssh;
using NextCommander.Core.Vfs;

namespace NextCommander.App.ViewModels;

/// <summary>nc_SshKeys: the SSH key manager (keys of ~/.ssh, trusted hosts; user's request, 20 December 2026).</summary>
public sealed partial class MainWindowViewModel
{
    /// <summary>Tests: the SSH folder instead of ~/.ssh.</summary>
    internal string? SshFolderOverride { get; set; }

    /// <summary>Tests: ssh-keygen instead of the installed one.</summary>
    internal SshKeyGen? SshKeyGenOverride { get; set; }

    internal Views.Connections.SshKeysRequest SshKeysRequest() => new()
    {
        Folder = SshFolderOverride ?? SshKeyFolder.Default,
        Settings = _settings,
        Save = SaveSettings,
        KeyGen = SshKeyGenOverride ?? (SshKeyGen.Find() is { } program ? new SshKeyGen(program) : null),
        CopyText = async text =>
        {
            if (Clipboard is not null)
            {
                await Clipboard.SetTextAsync(text);
                RecordClipboardText(text);
            }
        },
        ShowInPanel = path => GoToFileAsync(new VfsEntry { Name = Path.GetFileName(path), Path = VfsPath.Local(path) }),
        MoveToTrash = TrashService is { } trash ? path => trash.MoveToTrashAsync(path, CancellationToken.None) : null,
        Install = InstallPublicKeyAsync,
        HasSavedPassword = c => c.CredentialId is not { Length: > 0 } && Remote?.Secrets.Contains(c.SecretId) == true,
        ForgetPassword = c => Remote?.Secrets.Remove(c.SecretId),
    };

    private void ShowSshKeys() => _dialogs.ShowSshKeys(SshKeysRequest());

    /// <summary>Logs in with the connection's settings (asking as usual) and adds the key to the server's authorized_keys.</summary>
    private async Task<AuthorizedKeyResult> InstallPublicKeyAsync(RemoteConnection connection, string publicKeyLine, CancellationToken cancellationToken)
    {
        var server = VfsPath.Create(connection.Scheme, connection.Authority, "/");
        if (_registry.Resolve(server) is not IAuthorizedKeysSupport support)
        {
            throw new NotSupportedException("Keys can be installed only through SFTP or SCP connections.");
        }
        return await support.AddAuthorizedKeyAsync(server, publicKeyLine, cancellationToken);
    }
}
