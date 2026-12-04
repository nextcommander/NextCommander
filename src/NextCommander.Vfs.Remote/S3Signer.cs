using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace NextCommander.Vfs.Remote;

/// <summary>AWS Signature Version 4 for S3 requests (header based).</summary>
public static class S3Signer
{
    /// <summary>Hash of an empty body (GET, HEAD, DELETE).</summary>
    public const string EmptyPayloadHash = "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855";

    /// <summary>Body not hashed (uploads over HTTPS; S3 and compatible servers accept it).</summary>
    public const string UnsignedPayload = "UNSIGNED-PAYLOAD";

    public static string Hash(byte[] data) => Convert.ToHexStringLower(SHA256.HashData(data));

    /// <summary>The hash of a part of a buffer, without copying it (a multipart upload's part: up to 5 GB).</summary>
    public static string Hash(ReadOnlySpan<byte> data) => Convert.ToHexStringLower(SHA256.HashData(data));

    /// <summary>
    /// Adds x-amz-date, x-amz-content-sha256 and Authorization to <paramref name="request"/>. Signed: host, range
    /// and every x-amz-* header.
    /// </summary>
    public static void Sign(HttpRequestMessage request, string accessKey, string secretKey, string region, string payloadHash, DateTime utcNow)
    {
        var amzDate = utcNow.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        request.Headers.Remove("x-amz-date");
        request.Headers.Remove("x-amz-content-sha256");
        request.Headers.TryAddWithoutValidation("x-amz-date", amzDate);
        request.Headers.TryAddWithoutValidation("x-amz-content-sha256", payloadHash);
        var uri = request.RequestUri!;
        var headers = new SortedDictionary<string, string>(StringComparer.Ordinal) { ["host"] = uri.Authority };
        foreach (var (name, values) in request.Headers)
        {
            var lower = name.ToLowerInvariant();
            if (lower.StartsWith("x-amz-", StringComparison.Ordinal) || lower == "range")
            {
                headers[lower] = string.Join(",", values).Trim();
            }
        }
        var authorization = Authorization(request.Method.Method, uri.AbsolutePath, uri.Query.TrimStart('?'), headers, payloadHash, amzDate, region, accessKey, secretKey);
        request.Headers.TryAddWithoutValidation("Authorization", authorization);
    }

    /// <summary>The Authorization header value for a canonical request (also the test vector entry point).</summary>
    public static string Authorization(string method, string path, string query, IReadOnlyDictionary<string, string> headers, string payloadHash,
        string amzDate, string region, string accessKey, string secretKey)
    {
        var sorted = headers.OrderBy(h => h.Key, StringComparer.Ordinal).ToList();
        var canonicalHeaders = string.Concat(sorted.Select(h => h.Key + ":" + h.Value.Trim() + "\n"));
        var signedHeaders = string.Join(";", sorted.Select(h => h.Key));
        var canonicalQuery = string.Join("&", query.Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Contains('=', StringComparison.Ordinal) ? p : p + "=")
            .OrderBy(p => p, StringComparer.Ordinal));
        var canonicalRequest = string.Join("\n", method, string.IsNullOrEmpty(path) ? "/" : path, canonicalQuery, canonicalHeaders, signedHeaders, payloadHash);

        var signature = Signature(canonicalRequest, amzDate, region, secretKey, out var scope);
        return $"AWS4-HMAC-SHA256 Credential={accessKey}/{scope},SignedHeaders={signedHeaders},Signature={signature}";
    }

    /// <summary>The signature of a canonical request: string to sign, derived key, HMAC.</summary>
    private static string Signature(string canonicalRequest, string amzDate, string region, string secretKey, out string scope)
    {
        var date = amzDate[..8];
        scope = $"{date}/{region}/s3/aws4_request";
        var stringToSign = $"AWS4-HMAC-SHA256\n{amzDate}\n{scope}\n{Hash(Encoding.UTF8.GetBytes(canonicalRequest))}";
        var key = Hmac(Hmac(Hmac(Hmac(Encoding.UTF8.GetBytes("AWS4" + secretKey), date), region), "s3"), "aws4_request");
        return Convert.ToHexStringLower(Hmac(key, stringToSign));
    }

    /// <summary>
    /// A presigned GET address of <paramref name="uri"/> (query parameters X-Amz-*; only the host header signed, the body
    /// not): anyone with it can download the object until <paramref name="expires"/> has passed (at most 7 days).
    /// </summary>
    public static Uri Presign(Uri uri, string region, string accessKey, string secretKey, string? sessionToken, TimeSpan expires, DateTime utcNow)
    {
        var amzDate = utcNow.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        var seconds = (long)Math.Clamp(expires.TotalSeconds, 1, 604800);
        var parameters = new List<(string Name, string Value)>
        {
            ("X-Amz-Algorithm", "AWS4-HMAC-SHA256"),
            ("X-Amz-Credential", $"{accessKey}/{amzDate[..8]}/{region}/s3/aws4_request"),
            ("X-Amz-Date", amzDate),
            ("X-Amz-Expires", seconds.ToString(CultureInfo.InvariantCulture)),
            ("X-Amz-SignedHeaders", "host"),
        };
        if (!string.IsNullOrEmpty(sessionToken))
        {
            parameters.Add(("X-Amz-Security-Token", sessionToken));
        }
        var query = string.Join("&", uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Contains('=', StringComparison.Ordinal) ? p : p + "=")
            .Concat(parameters.Select(p => Encode(p.Name) + "=" + Encode(p.Value)))
            .OrderBy(p => p, StringComparer.Ordinal));
        var path = string.IsNullOrEmpty(uri.AbsolutePath) ? "/" : uri.AbsolutePath;
        var canonicalRequest = string.Join("\n", "GET", path, query, "host:" + uri.Authority + "\n", "host", UnsignedPayload);
        var signature = Signature(canonicalRequest, amzDate, region, secretKey, out _);
        return new Uri(uri.GetLeftPart(UriPartial.Path) + "?" + query + "&X-Amz-Signature=" + signature);
    }

    private static byte[] Hmac(byte[] key, string data) => HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(data));

    /// <summary>Query value as S3 wants it (RFC 3986 unreserved characters only).</summary>
    public static string Encode(string value) => Uri.EscapeDataString(value);
}
