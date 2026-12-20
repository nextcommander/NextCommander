using NextCommander.Core.Search;
using NextCommander.Core.Vfs;

namespace NextCommander.Vfs.Remote;

/// <summary>
/// Find files runs on the server (find / grep), on a session of its own: the pooled one may be needed meanwhile to
/// download the files whose text is read here (Office documents).
/// </summary>
public sealed partial class ScpFileSystemProvider : IRemoteSearch
{
    private readonly RemoteFindRunner _find = new();

    public bool CanSearchOnServer(VfsPath root) => _find.MayTry(root);

    public IAsyncEnumerable<RemoteSearchMatch> SearchAsync(VfsPath root, SearchOptions options, IProgress<RemoteSearchReport>? progress,
        CancellationToken cancellationToken) =>
        SshRemoteSearch.RunAsync(_find, Hooks, ct => LoginDetailsAsync(root, ct), root, options, progress, cancellationToken);
}
