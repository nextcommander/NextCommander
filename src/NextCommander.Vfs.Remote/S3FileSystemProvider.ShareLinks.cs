using NextCommander.Core.Vfs;

namespace NextCommander.Vfs.Remote;

/// <summary>Share links of S3 objects: presigned GET addresses (Signature Version 4 in the query, at most 7 days).</summary>
public sealed partial class S3FileSystemProvider : IShareLinkSupport
{
    /// <summary>Objects only (a bucket or the root has no address to download).</summary>
    public ShareLinkKind ShareLinkKindOf(VfsPath path) =>
        CanHandle(path) && Split(path.Path).Key.Length > 0 ? ShareLinkKind.Expiring : ShareLinkKind.None;

    public Task<ShareLink> CreateShareLinkAsync(VfsPath path, TimeSpan lifetime, CancellationToken cancellationToken) =>
        UseAsync(path, client =>
        {
            var (bucket, key) = Split(path.Path);
            if (key.Length == 0)
            {
                throw new NotSupportedException($"S3: only files can get a share link: {path.Path}");
            }
            lifetime = ShareLinks.Clamp(lifetime);
            var query = client.Connection.S3RequesterPays ? "x-amz-request-payer=requester" : null;
            var now = DateTime.UtcNow;
            var url = S3Signer.Presign(ObjectUri(client, bucket, key, query), RegionOf(client, bucket), client.Connection.User,
                client.Password ?? string.Empty, client.SessionToken, lifetime, now);
            return Task.FromResult(Logged(new ShareLink(path, url.AbsoluteUri, new DateTimeOffset(now + lifetime, TimeSpan.Zero), false)));
        }, cancellationToken);
}
