using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using NextCommander.Core.Config;
using NextCommander.Core.Net;
using NextCommander.Core.Search;
using NextCommander.Core.Vfs;
using NextCommander.Vfs.Remote.Rsync;

namespace NextCommander.Vfs.Remote;

/// <summary>
/// Find files on an SSH server (SFTP, SCP): the server's tools asked once per server (<see cref="RemoteFind.ProbeCommand"/>),
/// then one <see cref="RemoteFind.Plan"/> command per search on an exec channel, its output read as it comes. Stopping
/// the search ends the command (the channel is closed). Errors on the way ("Permission denied") are counted, not raised.
/// </summary>
internal sealed class RemoteFindRunner
{
    /// <summary>Per server ("scheme://authority"): its tools.</summary>
    private readonly ConcurrentDictionary<string, RemoteFindTools> _servers = new(StringComparer.Ordinal);

    private static string KeyOf(VfsPath path) => path.Scheme + "://" + path.Authority;

    /// <summary>False when the server is known to have no find.</summary>
    public bool MayTry(VfsPath root) => !_servers.TryGetValue(KeyOf(root), out var tools) || tools.HasFind;

    public async IAsyncEnumerable<RemoteSearchMatch> SearchAsync(IRemoteExec exec, RemoteConnection? connection, VfsPath root, SearchOptions options,
        IProgress<RemoteSearchReport>? progress, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var key = KeyOf(root);
        if (!_servers.TryGetValue(key, out var tools))
        {
            (int? ExitCode, string Output) probe;
            try
            {
                probe = await exec.RunAsync(RemoteFind.ProbeCommand, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not RemoteSearchUnavailableException)
            {
                throw new RemoteSearchUnavailableException("The server runs no commands: " + ex.Message, ex);
            }
            tools = RemoteFind.ParseProbe(probe.Output);
            _servers[key] = tools;
            if (connection is not null)
            {
                ConnectionLog.Info(connection, tools.HasFind
                    ? $"Find files runs on the server ({(tools.GnuFind ? "GNU find" : "find without -printf")}, {(tools.HasGrep ? tools.GnuGrep ? "GNU grep" : "grep" : "no grep")})."
                    : "The server has no find: Find files lists its folders one by one.");
            }
        }
        if (!tools.HasFind)
        {
            throw new RemoteSearchUnavailableException("The server has no find command.");
        }
        var plan = RemoteFind.Plan(root.Path, options, tools, DateTime.Now);
        IRemoteProcess process;
        try
        {
            process = exec.Start(plan.Command);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not RemoteSearchUnavailableException)
        {
            throw new RemoteSearchUnavailableException("The server could not start the search: " + ex.Message, ex);
        }
        var any = false;
        await using (process.ConfigureAwait(false))
        {
            using (cancellationToken.Register(process.Cancel))
            {
                await foreach (var record in RemoteFind.ReadRecordsAsync(process.Output, cancellationToken).ConfigureAwait(false))
                {
                    if (RemoteFind.ParseRecord(record, tools.GnuFind) is not { } item || RemoteFind.ToEntry(root, item) is not { } entry)
                    {
                        continue;
                    }
                    any = true;
                    var checkedThere = plan.ContentOnServer && !(plan.LocalContentExtensions.Contains(entry.Extension) && !entry.IsDirectory);
                    yield return new RemoteSearchMatch(entry, checkedThere);
                }
                cancellationToken.ThrowIfCancellationRequested();
                var exitCode = await process.Completion.ConfigureAwait(false);
                if (exitCode == 127 && !any)
                {
                    throw new RemoteSearchUnavailableException("The server could not run find: " + process.Error.Trim());
                }
                var report = RemoteFind.Report(process.Error);
                if (connection is not null && (report.Denied > 0 || report.Error is not null))
                {
                    ConnectionLog.Info(connection, $"Find files in {root.Path}: {report.Denied} folders could not be read{(report.Error is { } e ? "; " + e : string.Empty)}.");
                }
                progress?.Report(report);
            }
        }
    }
}
