using NextCommander.Core.Ssh;
using NextCommander.Core.Vfs;

namespace NextCommander.Vfs.Remote;

/// <summary>A public key into ~/.ssh/authorized_keys through the session's shell (<see cref="AuthorizedKeys.ShellCommand"/>).</summary>
public sealed partial class ScpFileSystemProvider : IAuthorizedKeysSupport
{
    public Task<AuthorizedKeyResult> AddAuthorizedKeyAsync(VfsPath server, string publicKeyLine, CancellationToken cancellationToken)
    {
        var key = SshPublicKey.Parse(publicKeyLine) ?? throw new ArgumentException("Not a public key.", nameof(publicKeyLine));
        return UseAsync(server, session => Task.Run(() =>
        {
            var output = Run(session, AuthorizedKeys.ShellCommand(key), "~/.ssh/authorized_keys");
            return output.Contains("NC_ALREADY", StringComparison.Ordinal) ? AuthorizedKeyResult.AlreadyThere
                : output.Contains("NC_ADDED", StringComparison.Ordinal) ? AuthorizedKeyResult.Added
                : throw new IOException("The server did not say whether the key was added.");
        }, cancellationToken), cancellationToken);
    }
}
