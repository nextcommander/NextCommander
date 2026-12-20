using System.Runtime.CompilerServices;
using NextCommander.Core.Config;
using NextCommander.Core.Search;
using NextCommander.Core.Vfs;
using Renci.SshNet;
using Renci.SshNet.Common;

namespace NextCommander.Vfs.Remote;

/// <summary>
/// Find files on the server for SFTP and SCP: an SSH session of its own for the search (opened with the login of the
/// pooled connection, closed after it), so the pooled sessions stay free for the files the search still reads here.
/// </summary>
internal static class SshRemoteSearch
{
    public static async IAsyncEnumerable<RemoteSearchMatch> RunAsync(RemoteFindRunner runner, RemoteHooks hooks,
        Func<CancellationToken, Task<(RemoteConnection Connection, string? Password, string? TrustedFingerprint)>> login,
        VfsPath root, SearchOptions options, IProgress<RemoteSearchReport>? progress, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var (connection, password, trusted) = await login(cancellationToken).ConfigureAwait(false);
        SshClient client;
        try
        {
            client = (await SshLogin.ConnectAsync(connection, password, trusted, hooks,
                info => SshLogin.KeepAlive(new SshClient(info), connection), 1, cancellationToken).ConfigureAwait(false))[0];
        }
        catch (Exception ex) when (ex is SshException or System.Net.Sockets.SocketException or UntrustedServerException)
        {
            throw new RemoteSearchUnavailableException("Could not open an SSH session for the search: " + ex.Message, ex);
        }
        try
        {
            await foreach (var match in runner.SearchAsync(new Rsync.SshRemoteExec(client), connection, root, options, progress, cancellationToken)
                .ConfigureAwait(false))
            {
                yield return match;
            }
        }
        finally
        {
            try
            {
                client.Disconnect();
            }
            catch (Exception ex) when (ex is SshException or IOException or ObjectDisposedException)
            {
                // already gone
            }
            client.Dispose();
            SshLogin.Release(client);
        }
    }
}
