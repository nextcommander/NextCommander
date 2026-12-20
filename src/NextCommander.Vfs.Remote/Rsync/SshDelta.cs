using System.Collections.Concurrent;
using NextCommander.Core.Config;
using NextCommander.Core.Net;
using NextCommander.Core.Vfs;

namespace NextCommander.Vfs.Remote.Rsync;

/// <summary>The delta copy of the SSH providers (SFTP, SCP): whether the server has rsync (asked once per server), the copy, the log.</summary>
internal sealed class SshDelta
{
    /// <summary>Per server ("scheme://authority"): whether it has rsync.</summary>
    private readonly ConcurrentDictionary<string, bool> _servers = new(StringComparer.Ordinal);

    private static string KeyOf(VfsPath path) => path.Scheme + "://" + path.Authority;

    /// <summary>False when this computer has no rsync or the server is known to have none (no need to open anything).</summary>
    public bool MayTry(VfsPath remote) =>
        !OperatingSystem.IsWindows() && RsyncDelta.FindLocal() is not null && (!_servers.TryGetValue(KeyOf(remote), out var has) || has);

    public async Task<DeltaCopyResult> CopyAsync(IRemoteExec exec, RemoteConnection connection, DeltaCopyRequest request, Action<long>? progress,
        CancellationToken cancellationToken)
    {
        var key = KeyOf(request.RemotePath);
        if (!_servers.TryGetValue(key, out var has))
        {
            var (exitCode, output) = await exec.RunAsync(RsyncDelta.ProbeCommand, cancellationToken).ConfigureAwait(false);
            has = RsyncDelta.ProbeFound(exitCode, output);
            _servers[key] = has;
            ConnectionLog.Info(connection, has
                ? $"The server has rsync ({output.Trim()}): big files whose older version is there are updated by sending only their changes."
                : "The server has no rsync: big files are copied whole.");
        }
        if (!has)
        {
            return DeltaCopyResult.NotDone("The server has no rsync.");
        }
        var result = await RsyncDelta.RunAsync(exec, request, progress, cancellationToken).ConfigureAwait(false);
        var name = request.RemotePath.Path;
        if (result.Done)
        {
            var literal = result.LiteralBytes is { } bytes ? $", {bytes:N0} bytes of changed data" : string.Empty;
            ConnectionLog.Info(connection, $"{name}: updated with rsync ({result.BytesSent:N0} bytes sent, {result.BytesReceived:N0} received{literal}).");
        }
        else
        {
            ConnectionLog.Info(connection, $"{name}: not updated with rsync ({result.Problem}); copied whole.");
        }
        return result;
    }
}
