using NextCommander.Core.Search;
using NextCommander.Core.Vfs;

namespace NextCommander.Vfs.Remote;

/// <summary>Find files runs on the server (find / grep on an exec channel of a second SSH session).</summary>
public sealed partial class SftpFileSystemProvider : IRemoteSearch
{
    private readonly RemoteFindRunner _find = new();

    public bool CanSearchOnServer(VfsPath root) => _find.MayTry(root);

    public IAsyncEnumerable<RemoteSearchMatch> SearchAsync(VfsPath root, SearchOptions options, IProgress<RemoteSearchReport>? progress,
        CancellationToken cancellationToken) =>
        SshRemoteSearch.RunAsync(_find, Hooks, ct => LoginDetailsAsync(root, ct), root, options, progress, cancellationToken);
}
