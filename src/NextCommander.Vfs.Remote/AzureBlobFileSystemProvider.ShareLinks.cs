using System.Text;
using System.Xml.Linq;
using NextCommander.Core.Vfs;

namespace NextCommander.Vfs.Remote;

/// <summary>
/// Share links of Azure blobs and files: a read-only SAS of the one item. Signed with the account key (service SAS) or,
/// for blobs with an Entra ID sign-in, with a user delegation key. A connection that logs in with a SAS of its own
/// cannot make one: that token is never handed out (it may allow writing).
/// </summary>
public sealed partial class AzureBlobFileSystemProvider : IShareLinkSupport
{
    public ShareLinkKind ShareLinkKindOf(VfsPath path) =>
        CanHandle(path) && Split(path.Path).Name.Length > 0 ? ShareLinkKind.Expiring : ShareLinkKind.None;

    public Task<ShareLink> CreateShareLinkAsync(VfsPath path, TimeSpan lifetime, CancellationToken cancellationToken) =>
        UseAsync(path, async client =>
        {
            var (container, name) = Split(path.Path);
            var (url, expires) = await ShareUrlAsync(client, files: false, container, name, lifetime, cancellationToken).ConfigureAwait(false);
            return Logged(new ShareLink(path, url, expires, false));
        }, cancellationToken);

    /// <summary>The address of a blob / file with a read-only SAS of its own, and when it ends.</summary>
    internal static async Task<(string Url, DateTimeOffset Expires)> ShareUrlAsync(HttpRemoteClient client, bool files, string container, string name,
        TimeSpan lifetime, CancellationToken ct)
    {
        if (name.Length == 0)
        {
            throw new NotSupportedException($"Azure: only files can get a share link: /{container}");
        }
        var now = DateTime.UtcNow;
        var expires = now + ShareLinks.Clamp(lifetime);
        var protocol = client.BaseUri.Scheme == "https" ? "https" : "https,http";
        string sas;
        if (client.BearerToken is not null)
        {
            if (files)
            {
                throw new NotSupportedException("Azure Files: a share link needs the account key; a link cannot be signed with an Entra ID sign-in.");
            }
            var key = await UserDelegationKeyAsync(client, now.AddMinutes(-5), expires, ct).ConfigureAwait(false);
            sas = AzureSigner.UserDelegationSas(client.Connection.User, key, container, name, expires, protocol);
        }
        else if (AzureSigner.IsSas(client.Password) || !AzureSigner.IsAccountKey(client.Password))
        {
            throw new NotSupportedException("Azure: a share link needs the account key; this connection logs in with a SAS token, which is not handed out.");
        }
        else
        {
            sas = AzureSigner.ServiceSas(client.Connection.User, client.Password!, files, container, name, expires, protocol);
        }
        var path = (IsPathStyle(client.Connection) ? "/" + client.Connection.User : string.Empty) + "/" + container + "/" + name;
        return (client.UriOf(path, sas).AbsoluteUri, new DateTimeOffset(expires, TimeSpan.Zero));
    }

    /// <summary>Get User Delegation Key: a key for SAS tokens, given to the signed-in Entra ID account.</summary>
    private static async Task<AzureSigner.UserDelegationKey> UserDelegationKeyAsync(HttpRemoteClient client, DateTime start, DateTime expiry, CancellationToken ct)
    {
        var body = $"<?xml version=\"1.0\" encoding=\"utf-8\"?><KeyInfo><Start>{AzureSigner.SasTime(start)}</Start><Expiry>{AzureSigner.SasTime(expiry)}</Expiry></KeyInfo>";
        using var response = await SendAsync(client, HttpMethod.Post, null, string.Empty, "restype=service&comp=userdelegationkey", ct,
            () => new StringContent(body, Encoding.UTF8, "application/xml")).ConfigureAwait(false);
        await EnsureSuccessAsync(response, "/").ConfigureAwait(false);
        var root = NextCommander.Core.Text.SafeXml.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false)).Root;
        string Value(string element) => Child(root, element)?.Value ?? throw new IOException($"Azure: the user delegation key has no {element}.");
        return new AzureSigner.UserDelegationKey(Value("SignedOid"), Value("SignedTid"), Value("SignedStart"), Value("SignedExpiry"),
            Value("SignedService"), Value("SignedVersion"), Value("Value"));
    }
}
