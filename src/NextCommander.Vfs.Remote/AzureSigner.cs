using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace NextCommander.Vfs.Remote;

/// <summary>Azure Storage Shared Key authorization (Blob service, version 2015-02-21 and later).</summary>
public static class AzureSigner
{
    /// <summary>The REST API version sent with every request.</summary>
    public const string Version = "2021-08-06";

    /// <summary>Adds x-ms-date, x-ms-version and (with a key) the Authorization header.</summary>
    public static void Sign(HttpRequestMessage request, string account, string? accountKey, DateTime utcNow)
    {
        request.Headers.Remove("x-ms-date");
        request.Headers.Remove("x-ms-version");
        request.Headers.TryAddWithoutValidation("x-ms-date", utcNow.ToString("R", CultureInfo.InvariantCulture));
        request.Headers.TryAddWithoutValidation("x-ms-version", Version);
        if (string.IsNullOrEmpty(accountKey))
        {
            return; // SAS: the token in the query authorizes
        }
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, values) in request.Headers)
        {
            headers[name] = string.Join(",", values);
        }
        if (request.Content is { } content)
        {
            foreach (var (name, values) in content.Headers)
            {
                headers[name] = string.Join(",", values);
            }
            if (content.Headers.ContentLength is { } length)
            {
                headers["Content-Length"] = length.ToString(CultureInfo.InvariantCulture);
            }
        }
        var signature = Signature(request.Method.Method, request.RequestUri!, headers, account, accountKey);
        request.Headers.TryAddWithoutValidation("Authorization", $"SharedKey {account}:{signature}");
    }

    /// <summary>The signature of a request (its headers by name, case-insensitive).</summary>
    public static string Signature(string method, Uri uri, IReadOnlyDictionary<string, string> headers, string account, string accountKey)
    {
        string H(string name) => headers.TryGetValue(name, out var v) ? v.Trim() : string.Empty;
        var length = H("Content-Length");
        var text = new StringBuilder();
        text.Append(method).Append('\n')
            .Append(H("Content-Encoding")).Append('\n')
            .Append(H("Content-Language")).Append('\n')
            .Append(length == "0" ? string.Empty : length).Append('\n')
            .Append(H("Content-MD5")).Append('\n')
            .Append(H("Content-Type")).Append('\n')
            .Append('\n') // Date: x-ms-date is used
            .Append(H("If-Modified-Since")).Append('\n')
            .Append(H("If-Match")).Append('\n')
            .Append(H("If-None-Match")).Append('\n')
            .Append(H("If-Unmodified-Since")).Append('\n')
            .Append(H("Range")).Append('\n');
        foreach (var (name, value) in headers.Where(h => h.Key.StartsWith("x-ms-", StringComparison.OrdinalIgnoreCase))
            .Select(h => (Name: h.Key.ToLowerInvariant(), Value: h.Value.Trim())).OrderBy(h => h.Name, StringComparer.Ordinal))
        {
            text.Append(name).Append(':').Append(value).Append('\n');
        }
        text.Append('/').Append(account).Append(uri.AbsolutePath);
        var query = uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split('=', 2))
            .GroupBy(p => Uri.UnescapeDataString(p[0]).ToLowerInvariant(), p => p.Length > 1 ? Uri.UnescapeDataString(p[1]) : string.Empty)
            .OrderBy(g => g.Key, StringComparer.Ordinal);
        foreach (var parameter in query)
        {
            text.Append('\n').Append(parameter.Key).Append(':').Append(string.Join(",", parameter.Order(StringComparer.Ordinal)));
        }
        var key = Convert.FromBase64String(accountKey);
        return Convert.ToBase64String(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(text.ToString())));
    }

    /// <summary>A SAS time (UTC, whole seconds).</summary>
    public static string SasTime(DateTime utc) => utc.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    /// <summary>
    /// A read-only service SAS of one blob or file signed with the account key (the query, without "?"). The string to
    /// sign follows version <see cref="Version"/>: blobs with signedResource / snapshot / encryption scope, files without.
    /// </summary>
    public static string ServiceSas(string account, string accountKey, bool files, string container, string name, DateTime expiresUtc, string protocol = "https")
    {
        var expiry = SasTime(expiresUtc);
        var resource = $"/{(files ? "file" : "blob")}/{account}/{container}/{name}";
        var fields = files
            ? new[] { "r", string.Empty, expiry, resource, string.Empty, string.Empty, protocol, Version, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty }
            : new[] { "r", string.Empty, expiry, resource, string.Empty, string.Empty, protocol, Version, "b", string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty };
        var signature = Convert.ToBase64String(HMACSHA256.HashData(Convert.FromBase64String(accountKey), Encoding.UTF8.GetBytes(string.Join("\n", fields))));
        return SasQuery([("sv", Version), ("sr", files ? "f" : "b"), ("sp", "r"), ("se", expiry), ("spr", protocol), ("sig", signature)]);
    }

    /// <summary>The key of a user delegation SAS (Get User Delegation Key's answer).</summary>
    public sealed record UserDelegationKey(string ObjectId, string TenantId, string Start, string Expiry, string Service, string Version, string Value);

    /// <summary>A read-only user delegation SAS of one blob (signed with a key given to an Entra ID account; at most 7 days).</summary>
    public static string UserDelegationSas(string account, UserDelegationKey key, string container, string name, DateTime expiresUtc, string protocol = "https")
    {
        var expiry = SasTime(expiresUtc);
        var fields = new[]
        {
            "r", string.Empty, expiry, $"/blob/{account}/{container}/{name}",
            key.ObjectId, key.TenantId, key.Start, key.Expiry, key.Service, key.Version,
            string.Empty, string.Empty, string.Empty, // authorized / unauthorized object id, correlation id
            string.Empty, protocol, Version, "b", string.Empty, string.Empty, // ip, protocol, version, resource, snapshot, encryption scope
            string.Empty, string.Empty, string.Empty, string.Empty, string.Empty,
        };
        var signature = Convert.ToBase64String(HMACSHA256.HashData(Convert.FromBase64String(key.Value), Encoding.UTF8.GetBytes(string.Join("\n", fields))));
        return SasQuery([("sv", Version), ("sr", "b"), ("sp", "r"), ("se", expiry), ("spr", protocol),
            ("skoid", key.ObjectId), ("sktid", key.TenantId), ("skt", key.Start), ("ske", key.Expiry), ("sks", key.Service), ("skv", key.Version), ("sig", signature)]);
    }

    private static string SasQuery((string Name, string Value)[] parameters) =>
        string.Join("&", parameters.Select(p => p.Name + "=" + Uri.EscapeDataString(p.Value)));

    /// <summary>A SAS token (sv=...&amp;sig=...) instead of an account key.</summary>
    public static bool IsSas(string? secret) =>
        secret is not null && secret.TrimStart('?').Contains("sig=", StringComparison.Ordinal);

    /// <summary>An account key is base64; anything else cannot sign.</summary>
    public static bool IsAccountKey(string? secret)
    {
        if (string.IsNullOrEmpty(secret))
        {
            return false;
        }
        Span<byte> buffer = new byte[secret.Length];
        return Convert.TryFromBase64String(secret, buffer, out _);
    }
}
