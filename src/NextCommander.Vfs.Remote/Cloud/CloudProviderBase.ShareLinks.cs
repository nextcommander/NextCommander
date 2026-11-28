using System.Net;
using NextCommander.Core.Vfs;

namespace NextCommander.Vfs.Remote.Cloud;

/// <summary>
/// Share links of cloud drives: the service's own link that anyone who has it can open (view only); when the account's
/// rules refuse that, a link for the people of the same organization.
/// </summary>
public abstract partial class CloudProviderBase : IShareLinkSupport
{
    /// <summary>Any item below the root.</summary>
    public virtual ShareLinkKind ShareLinkKindOf(VfsPath path) =>
        CanHandle(path) && Relative(path.Path).Length > 0 ? ShareLinkKind.Public : ShareLinkKind.None;

    public Task<ShareLink> CreateShareLinkAsync(VfsPath path, TimeSpan lifetime, CancellationToken cancellationToken) =>
        UseAsync(path, async client => Logged(await ShareAsync(client, path, cancellationToken).ConfigureAwait(false)), cancellationToken);

    /// <summary>Makes (or finds) the view link of an item.</summary>
    protected abstract Task<ShareLink> ShareAsync(CloudClient client, VfsPath path, CancellationToken ct);

    /// <summary>The service refused the kind of link asked for (the account's or organization's sharing rules).</summary>
    protected static bool Refused(HttpResponseMessage response) =>
        response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.BadRequest;
}
