namespace NextCommander.Core.Vfs;

/// <summary>What kind of link a provider can make for an item.</summary>
public enum ShareLinkKind
{
    /// <summary>No link for this item.</summary>
    None,

    /// <summary>A signed address that ends after a chosen time (S3 presigned URL, Azure SAS).</summary>
    Expiring,

    /// <summary>A link of the service that anyone who has it can open, until it is removed there (cloud drives).</summary>
    Public,
}

/// <summary>A link made for <paramref name="Path"/>.</summary>
/// <param name="Expires">When the link stops working; null when it does not end by itself.</param>
/// <param name="OrganizationOnly">The service refused a public link: only people of the same organization can open it.</param>
public sealed record ShareLink(VfsPath Path, string Url, DateTimeOffset? Expires, bool OrganizationOnly);

/// <summary>
/// Optional provider feature: a link to an item that others can open in a browser without the connection's login
/// (Files > Copy share link...).
/// </summary>
public interface IShareLinkSupport
{
    /// <summary>The kind of link <paramref name="path"/> can get; cheap, no request.</summary>
    ShareLinkKind ShareLinkKindOf(VfsPath path);

    /// <summary>
    /// Makes the link. <paramref name="lifetime"/> is used by <see cref="ShareLinkKind.Expiring"/> links (at most
    /// <see cref="ShareLinks.MaxLifetime"/>). Throws with a message for the user when the service or the login cannot
    /// make one.
    /// </summary>
    Task<ShareLink> CreateShareLinkAsync(VfsPath path, TimeSpan lifetime, CancellationToken cancellationToken);
}

public static class ShareLinks
{
    /// <summary>The longest lifetime of an expiring link (S3 presigned URLs and Azure user delegation SAS: 7 days).</summary>
    public static readonly TimeSpan MaxLifetime = TimeSpan.FromDays(7);

    /// <summary>The lifetime clamped to 1 minute ... <see cref="MaxLifetime"/>.</summary>
    public static TimeSpan Clamp(TimeSpan lifetime) =>
        lifetime < TimeSpan.FromMinutes(1) ? TimeSpan.FromMinutes(1) : lifetime > MaxLifetime ? MaxLifetime : lifetime;
}
