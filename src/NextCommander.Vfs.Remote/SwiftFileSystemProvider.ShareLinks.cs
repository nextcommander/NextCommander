using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using NextCommander.Core.Vfs;

namespace NextCommander.Vfs.Remote;

/// <summary>
/// Share links of Swift objects (user's request, 6 December 2026): temporary URLs signed with the Temp URL key of the
/// account (or of the container), which the account's owner sets; the digest is the strongest the cluster allows (its
/// /info), SHA-1 for a cluster that does not tell (Rackspace).
/// </summary>
public sealed partial class SwiftFileSystemProvider : IShareLinkSupport
{
    /// <summary>Objects only (a container or the root has no address to download).</summary>
    public ShareLinkKind ShareLinkKindOf(VfsPath path) =>
        CanHandle(path) && Split(path.Path).Name.Length > 0 ? ShareLinkKind.Expiring : ShareLinkKind.None;

    public Task<ShareLink> CreateShareLinkAsync(VfsPath path, TimeSpan lifetime, CancellationToken cancellationToken) =>
        UseAsync(path, async session =>
        {
            var (container, name) = Split(path.Path);
            if (name.Length == 0)
            {
                throw new NotSupportedException($"Swift: only files can get a share link: {path.Path}");
            }
            var key = await TempUrlKeyAsync(session, container, cancellationToken).ConfigureAwait(false)
                ?? throw new IOException("Swift: the account has no Temp URL key, which share links are signed with. Its owner sets one (e.g. swift post -m \"Temp-URL-Key:<secret>\").");
            var digest = await DigestAsync(session, cancellationToken).ConfigureAwait(false);
            lifetime = ShareLinks.Clamp(lifetime);
            var expires = DateTimeOffset.UtcNow + lifetime;
            var url = TempUrl(session.StorageUrl, container, name, key, digest, expires.ToUnixTimeSeconds());
            return Logged(new ShareLink(path, url, expires, false));
        }, cancellationToken);

    /// <summary>
    /// A temporary URL: the HMAC of "GET\n&lt;expires&gt;\n&lt;object path&gt;" (the path not escaped, as the middleware
    /// signs it) with the key, in hex.
    /// </summary>
    public static string TempUrl(string storageUrl, string container, string name, string key, string digest, long expires)
    {
        var storage = new Uri(storageUrl.TrimEnd('/'));
        var path = Uri.UnescapeDataString(storage.AbsolutePath).TrimEnd('/') + "/" + container + "/" + name;
        var data = Encoding.UTF8.GetBytes("GET\n" + expires.ToString(CultureInfo.InvariantCulture) + "\n" + path);
        var secret = Encoding.UTF8.GetBytes(key);
        var signature = digest switch
        {
#pragma warning disable CA5350 // SHA-1 only where the cluster allows nothing else (Rackspace)
            "sha1" => HMACSHA1.HashData(secret, data),
#pragma warning restore CA5350
            "sha512" => HMACSHA512.HashData(secret, data),
            _ => HMACSHA256.HashData(secret, data),
        };
        var escaped = storage.GetLeftPart(UriPartial.Path).TrimEnd('/') + "/" + Uri.EscapeDataString(container) + "/" + string.Join('/', name.Split('/').Select(Uri.EscapeDataString));
        return escaped + "?temp_url_sig=" + Convert.ToHexStringLower(signature) + "&temp_url_expires=" + expires.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>The account's Temp URL key, else the container's (null: none is set, or this login may not read it).</summary>
    private static async Task<string?> TempUrlKeyAsync(SwiftSession session, string container, CancellationToken ct)
    {
        using (var account = await SendAsync(session, HttpMethod.Head, null, string.Empty, null, ct).ConfigureAwait(false))
        {
            if (account.IsSuccessStatusCode && (Header(account, "X-Account-Meta-Temp-URL-Key") ?? Header(account, "X-Account-Meta-Temp-URL-Key-2")) is { Length: > 0 } key)
            {
                return key;
            }
        }
        using var head = await SendAsync(session, HttpMethod.Head, container, string.Empty, null, ct).ConfigureAwait(false);
        return head.IsSuccessStatusCode ? Header(head, "X-Container-Meta-Temp-URL-Key") ?? Header(head, "X-Container-Meta-Temp-URL-Key-2") : null;
    }

    /// <summary>The digest of the cluster's /info (sha256 when it allows it); sha1 when it does not say.</summary>
    private static async Task<string> DigestAsync(SwiftSession session, CancellationToken ct)
    {
        try
        {
            var info = new Uri(new Uri(session.StorageUrl).GetLeftPart(UriPartial.Authority) + "/info");
            using var response = await session.Client.SendAsync(new HttpRequestMessage(HttpMethod.Get, info), ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return "sha1";
            }
            if (JsonNode.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false))?["tempurl"] is not { } tempurl)
            {
                throw new IOException("Swift: this cluster does not offer temporary URLs (no tempurl middleware).");
            }
            var allowed = tempurl["allowed_digests"]?.AsArray().Select(d => d?.GetValue<string>()).OfType<string>().ToList() ?? [];
            return allowed.Count == 0 || allowed.Contains("sha256") ? "sha256" : allowed.Contains("sha512") ? "sha512" : allowed[0];
        }
        catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException)
        {
            return "sha1";
        }
    }
}
