using System.Globalization;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using NextCommander.Core.Config;
using NextCommander.Core.Net;
using NextCommander.Core.Vfs;

namespace NextCommander.Vfs.Remote;

/// <summary>One login to a Swift account: the HTTP client, the storage address and the token the identity service gave.</summary>
public sealed class SwiftSession(HttpRemoteClient client, string? password) : IDisposable
{
    public HttpRemoteClient Client => client;

    public string? Password => password;

    /// <summary>The account's address (https://host/v1/AUTH_project); containers are below it.</summary>
    public string StorageUrl { get; set; } = string.Empty;

    public string Token { get; set; } = string.Empty;

    /// <summary>One renewal of the token at a time.</summary>
    public SemaphoreSlim Gate { get; } = new(1, 1);

    public void Dispose()
    {
        client.Dispose();
        Gate.Dispose();
    }
}

/// <summary>
/// OpenStack Swift object storage (user's request, 6 December 2026): OpenStack clouds (OVHcloud, Infomaniak, a company's
/// own) and Rackspace Cloud Files. <c>swift://user@identity-server/container/folder/file</c>: containers at the root,
/// folders as name prefixes ("a/b/"), objects as files. The login goes to the identity service (Keystone v3 or v2, the
/// v1 TempAuth of small installations; <see cref="RemoteConnection.SwiftAuthPath"/>), which gives a token and the
/// account's address (for the connection's region). Files from <see cref="SegmentThreshold"/> are uploaded as static
/// large objects (segments in "&lt;container&gt;_segments", as rclone does). Modification times are kept in the object's
/// metadata (X-Object-Meta-Mtime, Unix seconds, as rclone).
/// </summary>
public sealed partial class SwiftFileSystemProvider(RemoteHooks hooks) : RemoteProviderBase<SwiftSession>(hooks)
{
    private const string MtimeHeader = "X-Object-Meta-Mtime";
    private const string DirectoryType = "application/directory";

    public override string Scheme => "swift";

    /// <summary>Tests: the HTTP handler of all requests (a fake service).</summary>
    public Func<HttpMessageHandler>? HandlerFactory { get; init; }

    /// <summary>Files from this size are uploaded in segments (one object holds 5 GiB at most).</summary>
    public long SegmentThreshold { get; set; } = 4L * 1024 * 1024 * 1024;

    /// <summary>The size of one segment.</summary>
    public long SegmentSize { get; set; } = 1L * 1024 * 1024 * 1024;

    /// <summary>Names per listing request (the server's limit is usually 10,000).</summary>
    public int PageSize { get; set; } = 10_000;

    /// <summary>Folders with at most this many files get their kept modification times (one HEAD per file).</summary>
    public int StoredTimesLimit { get; set; } = 300;

    /// <summary>"/container/a/b.txt" → ("container", "a/b.txt").</summary>
    public static (string Container, string Name) Split(string path) => S3FileSystemProvider.Split(path);

    // ---------------------------------------------------------------- login

    /// <summary>The identity service's version by its path: the last part "v3", "v2.0" / "v2", anything else v1.</summary>
    public enum AuthVersion
    {
        V1,
        V2,
        V3,
    }

    /// <summary>The version and the base path of the identity service ("/v3/auth/tokens" typed whole is the same as "/v3").</summary>
    public static (AuthVersion Version, string Path) AuthOf(string? authPath)
    {
        var path = "/" + (authPath ?? string.Empty).Trim().Trim('/');
        foreach (var tail in new[] { "/auth/tokens", "/tokens" })
        {
            if (path.EndsWith(tail, StringComparison.OrdinalIgnoreCase))
            {
                path = path[..^tail.Length];
            }
        }
        var last = path[(path.LastIndexOf('/') + 1)..].ToLowerInvariant();
        var version = last switch
        {
            "v3" => AuthVersion.V3,
            "v2.0" or "v2" => AuthVersion.V2,
            _ => AuthVersion.V1,
        };
        return (version, path.Length == 1 && version == AuthVersion.V1 ? "/auth/v1.0" : path);
    }

    /// <summary>The object storage address of the catalog for the region (empty region: the first one).</summary>
    public static string PickEndpoint(IReadOnlyList<(string Region, string Url)> endpoints, string? region)
    {
        if (endpoints.Count == 0)
        {
            throw new IOException("Swift: the identity service gave no object storage for this login; check the project.");
        }
        if (string.IsNullOrWhiteSpace(region))
        {
            return endpoints[0].Url;
        }
        foreach (var (name, url) in endpoints)
        {
            if (string.Equals(name, region.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return url;
            }
        }
        throw new IOException(string.Format(CultureInfo.InvariantCulture, "Swift: no object storage in the region {0}; the regions: {1}.",
            region.Trim(), string.Join(", ", endpoints.Select(e => e.Region).Distinct())));
    }

    /// <summary>Logs in at the identity service: the account's address and a token.</summary>
    internal static async Task<(string StorageUrl, string Token)> LoginAsync(HttpRemoteClient client, string? password, CancellationToken ct)
    {
        var c = client.Connection;
        var (version, path) = AuthOf(c.SwiftAuthPath);
        using var request = version switch
        {
            AuthVersion.V1 => new HttpRequestMessage(HttpMethod.Get, client.UriOf(path)),
            AuthVersion.V2 => new HttpRequestMessage(HttpMethod.Post, client.UriOf(path + "/tokens")) { Content = Json(V2Body(c, password)) },
            _ => new HttpRequestMessage(HttpMethod.Post, client.UriOf(path + "/auth/tokens")) { Content = Json(V3Body(c, password)) },
        };
        if (version == AuthVersion.V1)
        {
            request.Headers.TryAddWithoutValidation("X-Auth-User", c.User);
            request.Headers.TryAddWithoutValidation("X-Auth-Key", password ?? string.Empty);
        }
        using var response = await client.SendAsync(request, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw await ErrorOf(response, "login").ConfigureAwait(false);
        }
        if (version == AuthVersion.V1)
        {
            var url = Header(response, "X-Storage-Url");
            var token = Header(response, "X-Auth-Token") ?? Header(response, "X-Storage-Token");
            return url is null || token is null
                ? throw new IOException("Swift: the login answered without a storage address or a token.")
                : (url, token);
        }
        var body = JsonNode.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        if (version == AuthVersion.V2)
        {
            var access = body?["access"];
            var token = access?["token"]?["id"]?.GetValue<string>() ?? throw new IOException("Swift: the login answered without a token.");
            return (PickEndpoint(Endpoints(access?["serviceCatalog"], e => e["publicURL"]?.GetValue<string>()), c.Region), token);
        }
        var subject = Header(response, "X-Subject-Token") ?? throw new IOException("Swift: the login answered without a token.");
        return (PickEndpoint(Endpoints(body?["token"]?["catalog"],
            e => e["interface"]?.GetValue<string>() == "public" ? e["url"]?.GetValue<string>() : null), c.Region), subject);
    }

    private static List<(string Region, string Url)> Endpoints(JsonNode? catalog, Func<JsonNode, string?> url)
    {
        var result = new List<(string, string)>();
        foreach (var service in catalog?.AsArray() ?? [])
        {
            if (service?["type"]?.GetValue<string>() != "object-store")
            {
                continue;
            }
            foreach (var endpoint in service["endpoints"]?.AsArray() ?? [])
            {
                if (endpoint is not null && url(endpoint) is { Length: > 0 } address)
                {
                    var region = endpoint["region_id"]?.GetValue<string>() ?? endpoint["region"]?.GetValue<string>() ?? string.Empty;
                    result.Add((region, address));
                }
            }
        }
        return result;
    }

    private static JsonObject V3Body(RemoteConnection c, string? password)
    {
        if (c.SwiftAppCredential)
        {
            // an application credential is bound to its project: no scope may be sent
            return new JsonObject
            {
                ["auth"] = new JsonObject
                {
                    ["identity"] = new JsonObject
                    {
                        ["methods"] = new JsonArray("application_credential"),
                        ["application_credential"] = new JsonObject { ["id"] = c.User, ["secret"] = password ?? string.Empty },
                    },
                },
            };
        }
        var domain = string.IsNullOrWhiteSpace(c.SwiftDomain) ? "Default" : c.SwiftDomain.Trim();
        var auth = new JsonObject
        {
            ["identity"] = new JsonObject
            {
                ["methods"] = new JsonArray("password"),
                ["password"] = new JsonObject
                {
                    ["user"] = new JsonObject { ["name"] = c.User, ["domain"] = new JsonObject { ["name"] = domain }, ["password"] = password ?? string.Empty },
                },
            },
        };
        if (!string.IsNullOrWhiteSpace(c.SwiftProject))
        {
            auth["scope"] = new JsonObject { ["project"] = new JsonObject { ["name"] = c.SwiftProject.Trim(), ["domain"] = new JsonObject { ["name"] = domain } } };
        }
        return new JsonObject { ["auth"] = auth };
    }

    private static JsonObject V2Body(RemoteConnection c, string? password)
    {
        var auth = c.SwiftApiKey
            ? new JsonObject { ["RAX-KSKEY:apiKeyCredentials"] = new JsonObject { ["username"] = c.User, ["apiKey"] = password ?? string.Empty } }
            : new JsonObject { ["passwordCredentials"] = new JsonObject { ["username"] = c.User, ["password"] = password ?? string.Empty } };
        if (!string.IsNullOrWhiteSpace(c.SwiftProject))
        {
            auth["tenantName"] = c.SwiftProject.Trim();
        }
        return new JsonObject { ["auth"] = auth };
    }

    private static StringContent Json(JsonNode node) => new(node.ToJsonString(), Encoding.UTF8, "application/json");

    internal static string? Header(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues(name, out var values) ? values.FirstOrDefault() : null;

    protected override async Task<SwiftSession> ConnectAsync(RemoteConnection connection, string? password, string? trustedFingerprint, CancellationToken cancellationToken)
    {
        var client = HttpRemoteClient.Create(connection, password, trustedFingerprint, useCredentials: false, testHandler: HandlerFactory?.Invoke());
        var session = new SwiftSession(client, password);
        try
        {
            (session.StorageUrl, session.Token) = await LoginAsync(client, password, cancellationToken).ConfigureAwait(false);
            ConnectionLog.Info(connection, $"Swift storage: {session.StorageUrl}");
            return session;
        }
        catch
        {
            session.Dispose();
            throw;
        }
    }

    protected override bool IsAlive(SwiftSession client) => true;

    protected override ValueTask CloseAsync(SwiftSession client)
    {
        client.Dispose();
        return ValueTask.CompletedTask;
    }

    protected override bool IsAuthenticationFailure(Exception ex) => ex is HttpStatusException { Status: HttpStatusCode.Unauthorized, ErrorCode: "login" };

    protected override bool IsConnectionFailure(Exception ex) => ex is HttpRequestException or IOException and not FileNotFoundException;

    protected override Exception? Translate(Exception ex, string path) => ex switch
    {
        HttpStatusException { Status: HttpStatusCode.NotFound } => new FileNotFoundException($"Not found: {path}", path, ex),
        HttpStatusException { Status: HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized } => new UnauthorizedAccessException($"{path}: {ex.Message}", ex),
        HttpStatusException => new IOException($"Swift: {path}: {ex.Message}", ex),
        HttpRequestException => new IOException($"Swift: {ex.Message}", ex),
        JsonException => new IOException($"Swift: {ex.Message}", ex),
        IOException io when io is not FileNotFoundException and not UntrustedServerException && !io.Message.StartsWith("Swift", StringComparison.Ordinal)
            => new IOException($"Swift: {ex.Message}", ex),
        _ => null,
    };

    // ---------------------------------------------------------------- requests

    private static string Escape(string name) => string.Join('/', name.Split('/').Select(Uri.EscapeDataString));

    /// <summary>The address of the account, a container or an object.</summary>
    internal static Uri UriOf(SwiftSession session, string? container, string name, string? query)
    {
        var address = session.StorageUrl.TrimEnd('/');
        if (!string.IsNullOrEmpty(container))
        {
            address += "/" + Uri.EscapeDataString(container) + (name.Length > 0 ? "/" + Escape(name) : string.Empty);
        }
        return new Uri(address + (string.IsNullOrEmpty(query) ? string.Empty : "?" + query));
    }

    /// <summary>A request with the token; a token that ran out is renewed once (the content is made again for the second try).</summary>
    internal static async Task<HttpResponseMessage> SendAsync(SwiftSession session, HttpMethod method, string? container, string name, string? query,
        CancellationToken ct, Func<HttpContent?>? content = null, Action<HttpRequestMessage>? configure = null, bool headersOnly = false)
    {
        for (var attempt = 0; ; attempt++)
        {
            var token = session.Token;
            var request = new HttpRequestMessage(method, UriOf(session, container, name, query)) { Content = content?.Invoke() };
            if (request.Content is null && (method == HttpMethod.Put || method == HttpMethod.Post))
            {
                request.Content = new ByteArrayContent([]); // Content-Length: 0
            }
            request.Headers.TryAddWithoutValidation("X-Auth-Token", token);
            configure?.Invoke(request);
            var response = await session.Client.SendAsync(request, ct, headersOnly).ConfigureAwait(false);
            if (response.StatusCode != HttpStatusCode.Unauthorized || attempt > 0)
            {
                return response;
            }
            response.Dispose();
            await session.Gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (session.Token == token) // not renewed by another request meanwhile
                {
                    (session.StorageUrl, session.Token) = await LoginAsync(session.Client, session.Password, ct).ConfigureAwait(false);
                    ConnectionLog.Info(session.Client.Connection, "Swift: the token ran out; logged in again.");
                }
            }
            finally
            {
                session.Gate.Release();
            }
        }
    }

    /// <summary>The error of a response: its status and the first words of its body (Swift answers with short HTML).</summary>
    internal static async Task<HttpStatusException> ErrorOf(HttpResponseMessage response, string path)
    {
        var text = string.Empty;
        try
        {
            text = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
        }
        catch (HttpRequestException)
        {
        }
        text = Regex.Replace(Regex.Replace(text, "<[^>]+>", " "), @"\s+", " ").Trim();
        if (text.Length > 200)
        {
            text = text[..200] + "…";
        }
        // ErrorCode "login": a refused login asks for the password again; a token refused later is another matter
        return new HttpStatusException(response.StatusCode, $"{(int)response.StatusCode} {response.ReasonPhrase} {text}".Trim(), path == "login" ? "login" : null);
    }

    internal static async Task EnsureSuccessAsync(HttpResponseMessage response, string path)
    {
        if (!response.IsSuccessStatusCode)
        {
            throw await ErrorOf(response, path).ConfigureAwait(false);
        }
    }

    private static string Query(params (string Name, string? Value)[] parameters) =>
        string.Join("&", parameters.Where(p => p.Value is not null).Select(p => Uri.EscapeDataString(p.Name) + "=" + Uri.EscapeDataString(p.Value!)));

    private static DateTime TimeOf(string? text) =>
        DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var t) ? t.ToLocalTime() : DateTime.MinValue;

    private static DateTime? StoredTime(HttpResponseMessage head) =>
        Header(head, MtimeHeader) is { } value && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds)
            ? DateTimeOffset.FromUnixTimeMilliseconds((long)(seconds * 1000)).LocalDateTime
            : null;

    private static bool IsDirectoryMarker(HttpResponseMessage head) =>
        string.Equals(head.Content.Headers.ContentType?.MediaType, DirectoryType, StringComparison.OrdinalIgnoreCase);

    /// <summary>One item of a listing: a container, an object or a "subdir" (a folder of a delimited listing).</summary>
    private readonly record struct Item(string Name, long Bytes, DateTime Modified, bool IsSubdir, bool IsDirectoryMarker);

    /// <summary>All items of a listing (the account's containers, or a container's objects), page by page.</summary>
    private async IAsyncEnumerable<Item> ListAsync(SwiftSession session, string? container, string prefix, bool delimited, int? max,
        [EnumeratorCancellation] CancellationToken ct)
    {
        string? marker = null;
        var limit = max ?? PageSize;
        while (true)
        {
            var count = 0;
            string? last = null;
            JsonDocument page;
            using (var response = await SendAsync(session, HttpMethod.Get, container, string.Empty, Query(("format", "json"),
                ("limit", limit.ToString(CultureInfo.InvariantCulture)), ("marker", marker), ("prefix", prefix.Length > 0 ? prefix : null),
                ("delimiter", delimited ? "/" : null)), ct).ConfigureAwait(false))
            {
                if (response.StatusCode == HttpStatusCode.NoContent)
                {
                    yield break; // an empty account or container (older servers answer 204)
                }
                await EnsureSuccessAsync(response, "/" + container + "/" + prefix).ConfigureAwait(false);
                page = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            }
            using (page)
            {
                foreach (var e in page.RootElement.EnumerateArray())
                {
                    count++;
                    if (e.TryGetProperty("subdir", out var subdir))
                    {
                        last = subdir.GetString() ?? string.Empty;
                        yield return new Item(last, 0, DateTime.MinValue, true, false);
                        continue;
                    }
                    last = e.GetProperty("name").GetString() ?? string.Empty;
                    var bytes = e.TryGetProperty("bytes", out var b) && b.TryGetInt64(out var n) ? n : 0;
                    var modified = e.TryGetProperty("last_modified", out var m) ? TimeOf(m.GetString()) : DateTime.MinValue;
                    var directory = e.TryGetProperty("content_type", out var type) && string.Equals(type.GetString(), DirectoryType, StringComparison.OrdinalIgnoreCase);
                    yield return new Item(last, bytes, modified, false, directory);
                }
            }
            if (max is not null || count < limit || last is null)
            {
                yield break;
            }
            marker = last;
        }
    }

    // ---------------------------------------------------------------- file system

    public override Task<IReadOnlyList<VfsEntry>> ListAsync(VfsPath directory, CancellationToken cancellationToken) =>
        UseAsync<IReadOnlyList<VfsEntry>>(directory, async session =>
        {
            var (container, name) = Split(directory.Path);
            var result = new List<VfsEntry>();
            if (container.Length == 0)
            {
                await foreach (var item in ListAsync(session, null, string.Empty, delimited: false, null, cancellationToken).ConfigureAwait(false))
                {
                    result.Add(ToEntry(directory, "/" + item.Name, item.Name, isDirectory: true, isLink: false, 0, item.Modified));
                }
                return result;
            }
            var prefix = name.Length > 0 ? name.TrimEnd('/') + "/" : string.Empty;
            var folders = new HashSet<string>(StringComparer.Ordinal);
            await foreach (var item in ListAsync(session, container, prefix, delimited: true, null, cancellationToken).ConfigureAwait(false))
            {
                var own = item.Name.Length > prefix.Length ? item.Name[prefix.Length..].TrimEnd('/') : string.Empty;
                if (own.Length == 0)
                {
                    continue; // the folder's own marker object
                }
                if (item.IsSubdir || item.IsDirectoryMarker || item.Name.EndsWith('/'))
                {
                    if (folders.Add(own))
                    {
                        result.Add(ToEntry(directory, "/" + container + "/" + prefix + own, own, isDirectory: true, isLink: false, 0, item.IsSubdir ? DateTime.MinValue : item.Modified));
                    }
                    continue;
                }
                result.Add(ToEntry(directory, "/" + container + "/" + item.Name, own, isDirectory: false, isLink: false, item.Bytes, item.Modified));
            }
            var files = result.Where(e => !e.IsDirectory).ToList();
            if (files.Count > 0 && files.Count <= StoredTimesLimit)
            {
                // the kept modification times (a listing only has the upload times)
                var times = new DateTime?[files.Count];
                await Parallel.ForAsync(0, files.Count, new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = cancellationToken }, async (i, ct) =>
                {
                    var (c, n) = Split(files[i].Path.Path);
                    using var head = await SendAsync(session, HttpMethod.Head, c, n, null, ct).ConfigureAwait(false);
                    times[i] = head.IsSuccessStatusCode ? StoredTime(head) : null;
                }).ConfigureAwait(false);
                for (var i = 0; i < files.Count; i++)
                {
                    if (times[i] is { } time)
                    {
                        result[result.IndexOf(files[i])] = files[i] with { LastWriteTime = time };
                    }
                }
            }
            return result;
        }, cancellationToken);

    public override async Task<VfsEntry?> GetEntryAsync(VfsPath path, CancellationToken cancellationToken)
    {
        var (container, name) = Split(path.Path);
        if (container.Length == 0)
        {
            return new VfsEntry { Name = path.Authority, Path = path, IsDirectory = true, LastWriteTime = DateTime.Now };
        }
        try
        {
            return await UseAsync(path, async session =>
            {
                if (name.Length == 0)
                {
                    using var head = await SendAsync(session, HttpMethod.Head, container, string.Empty, null, cancellationToken).ConfigureAwait(false);
                    if (head.StatusCode == HttpStatusCode.NotFound)
                    {
                        return null;
                    }
                    await EnsureSuccessAsync(head, path.Path).ConfigureAwait(false);
                    return ToEntry(path, path.Path, container, isDirectory: true, isLink: false, 0, head.Content.Headers.LastModified?.LocalDateTime ?? DateTime.MinValue);
                }
                var trimmed = name.TrimEnd('/');
                using (var head = await SendAsync(session, HttpMethod.Head, container, trimmed, null, cancellationToken).ConfigureAwait(false))
                {
                    if (head.IsSuccessStatusCode)
                    {
                        var modified = StoredTime(head) ?? head.Content.Headers.LastModified?.LocalDateTime ?? DateTime.MinValue;
                        return IsDirectoryMarker(head)
                            ? ToEntry(path, path.Path, path.Name, isDirectory: true, isLink: false, 0, modified)
                            : ToEntry(path, path.Path, path.Name, isDirectory: false, isLink: false, head.Content.Headers.ContentLength ?? 0, modified);
                    }
                    if (head.StatusCode != HttpStatusCode.NotFound)
                    {
                        await EnsureSuccessAsync(head, path.Path).ConfigureAwait(false);
                    }
                }
                // a folder: anything under "name/" (its marker object included)
                await foreach (var _ in ListAsync(session, container, trimmed + "/", delimited: true, max: 1, cancellationToken).ConfigureAwait(false))
                {
                    return ToEntry(path, path.Path, path.Name, isDirectory: true, isLink: false, 0, DateTime.MinValue);
                }
                return null;
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (FileNotFoundException)
        {
            return null;
        }
    }

    public override Task<Stream> OpenReadAsync(VfsPath path, CancellationToken cancellationToken) =>
        OpenStreamAsync(path, async session =>
        {
            var (container, name) = Split(path.Path);
            var response = await SendAsync(session, HttpMethod.Get, container, name, null, cancellationToken, headersOnly: true).ConfigureAwait(false);
            try
            {
                await EnsureSuccessAsync(response, path.Path).ConfigureAwait(false);
                return (Stream)new ResponseStream(await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false), response);
            }
            catch
            {
                response.Dispose();
                throw;
            }
        }, afterClose: null, cancellationToken);

    public override async Task<Stream> OpenWriteAsync(VfsPath path, bool overwrite, CancellationToken cancellationToken)
    {
        var (container, name) = Split(path.Path);
        if (container.Length == 0 || name.Length == 0)
        {
            throw new IOException("Swift: files are written into a container.");
        }
        if (!overwrite && await GetEntryAsync(path, cancellationToken).ConfigureAwait(false) is not null)
        {
            throw new IOException($"Already exists: {path.Name}");
        }
        return new UploadOnCloseStream((data, ct) => UseAsync(path, async session =>
        {
            // an object written over: its old segments go first (a large object), then the new data
            using (var old = await SendAsync(session, HttpMethod.Head, container, name, null, ct).ConfigureAwait(false))
            {
                if (old.IsSuccessStatusCode && Header(old, "X-Static-Large-Object") is { } large && large.Equals("true", StringComparison.OrdinalIgnoreCase))
                {
                    await DeleteObjectAsync(session, container, name, ct).ConfigureAwait(false);
                }
            }
            if (data.Length >= SegmentThreshold)
            {
                await UploadInSegmentsAsync(session, container, name, data, ct).ConfigureAwait(false);
            }
            else
            {
                await PutAsync(session, container, name, data, 0, data.Length, null, ct).ConfigureAwait(false);
            }
        }, ct), cancellationToken);
    }

    /// <summary>PUT of a part of the upload buffer; returns the object's ETag.</summary>
    private static async Task<string?> PutAsync(SwiftSession session, string container, string name, Stream data, long start, long length, string? query, CancellationToken ct)
    {
        using var response = await SendAsync(session, HttpMethod.Put, container, name, query, ct, () =>
        {
            var content = new StreamContent(new SliceStream(data, start, length));
            content.Headers.ContentLength = length;
            return content;
        }, r => r.Headers.TryAddWithoutValidation("X-Detect-Content-Type", "true")).ConfigureAwait(false);
        await EnsureSuccessAsync(response, "/" + container + "/" + name).ConfigureAwait(false);
        return response.Headers.ETag?.Tag.Trim('"') ?? Header(response, "ETag")?.Trim('"');
    }

    /// <summary>A static large object: the segments into "&lt;container&gt;_segments", then the manifest under the name.</summary>
    private async Task UploadInSegmentsAsync(SwiftSession session, string container, string name, Stream data, CancellationToken ct)
    {
        var segments = container + "_segments";
        using (var create = await SendAsync(session, HttpMethod.Put, segments, string.Empty, null, ct).ConfigureAwait(false))
        {
            await EnsureSuccessAsync(create, "/" + segments).ConfigureAwait(false);
        }
        var stamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture);
        var manifest = new JsonArray();
        var index = 0;
        for (long start = 0; start < data.Length; start += SegmentSize, index++)
        {
            var length = Math.Min(SegmentSize, data.Length - start);
            var segment = $"{name}/slo/{stamp}/{data.Length}/{index:D8}";
            var etag = await PutAsync(session, segments, segment, data, start, length, null, ct).ConfigureAwait(false);
            manifest.Add(new JsonObject { ["path"] = "/" + segments + "/" + segment, ["etag"] = etag, ["size_bytes"] = length });
        }
        var body = Encoding.UTF8.GetBytes(manifest.ToJsonString());
        using var response = await SendAsync(session, HttpMethod.Put, container, name, "multipart-manifest=put", ct, () => new ByteArrayContent(body),
            r => r.Headers.TryAddWithoutValidation("X-Detect-Content-Type", "true")).ConfigureAwait(false);
        await EnsureSuccessAsync(response, "/" + container + "/" + name).ConfigureAwait(false);
    }

    public override async Task CreateDirectoryAsync(VfsPath path, CancellationToken cancellationToken)
    {
        var (container, name) = Split(path.Path);
        if (container.Length == 0)
        {
            return;
        }
        await UseAsync(path, async session =>
        {
            // a container (201, or 202 when it is there), or a folder: an empty "name/" marker object
            using var response = name.Length == 0
                ? await SendAsync(session, HttpMethod.Put, container, string.Empty, null, cancellationToken).ConfigureAwait(false)
                : await SendAsync(session, HttpMethod.Put, container, name.TrimEnd('/') + "/", null, cancellationToken, () =>
                {
                    var content = new ByteArrayContent([]);
                    content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(DirectoryType);
                    return content;
                }).ConfigureAwait(false);
            await EnsureSuccessAsync(response, path.Path).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The object names under a prefix (folder markers included), page by page.</summary>
    private async IAsyncEnumerable<string> NamesAsync(SwiftSession session, string container, string prefix, [EnumeratorCancellation] CancellationToken ct)
    {
        await foreach (var item in ListAsync(session, container, prefix, delimited: false, null, ct).ConfigureAwait(false))
        {
            yield return item.Name;
        }
    }

    /// <summary>Deletes an object; a large object's segments go with it (a plain object is deleted as it is).</summary>
    private static async Task DeleteObjectAsync(SwiftSession session, string container, string name, CancellationToken ct)
    {
        using var response = await SendAsync(session, HttpMethod.Delete, container, name, "multipart-manifest=delete", ct,
            configure: r => r.Headers.TryAddWithoutValidation("Accept", "application/json")).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return;
        }
        await EnsureSuccessAsync(response, "/" + container + "/" + name).ConfigureAwait(false);
        // a large object's deletion answers 200 with what it did: its errors are in the body
        if (response.Content.Headers.ContentType?.MediaType == "application/json"
            && JsonNode.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false)) is JsonObject result
            && result["Errors"] is JsonArray { Count: > 0 } errors)
        {
            throw new IOException($"Swift: /{container}/{name}: {result["Response Status"]} {errors.ToJsonString()}");
        }
    }

    public override async Task DeleteAsync(VfsPath path, bool recursive, CancellationToken cancellationToken)
    {
        var entry = await GetEntryAsync(path, cancellationToken).ConfigureAwait(false) ?? throw new FileNotFoundException($"Not found: {path.Path}");
        var (container, name) = Split(path.Path);
        await UseAsync(path, async session =>
        {
            if (!entry.IsDirectory)
            {
                await DeleteObjectAsync(session, container, name, cancellationToken).ConfigureAwait(false);
                return;
            }
            var trimmed = name.TrimEnd('/');
            var prefix = trimmed.Length > 0 ? trimmed + "/" : string.Empty;
            if (!recursive)
            {
                await foreach (var n in NamesAsync(session, container, prefix, cancellationToken).ConfigureAwait(false))
                {
                    if (n != prefix)
                    {
                        throw new IOException($"Folder is not empty: {path.Name}");
                    }
                }
            }
            // deleted while listed; the next page starts after the last name, so nothing is skipped
            await foreach (var n in NamesAsync(session, container, prefix, cancellationToken).ConfigureAwait(false))
            {
                await DeleteObjectAsync(session, container, n, cancellationToken).ConfigureAwait(false);
            }
            if (trimmed.Length == 0)
            {
                using var response = await SendAsync(session, HttpMethod.Delete, container, string.Empty, null, cancellationToken).ConfigureAwait(false);
                await EnsureSuccessAsync(response, path.Path).ConfigureAwait(false);
            }
            else
            {
                // a folder object without the slash (as Cyberduck makes them)
                using var marker = await SendAsync(session, HttpMethod.Delete, container, trimmed, null, cancellationToken).ConfigureAwait(false);
                if (marker.StatusCode != HttpStatusCode.NotFound)
                {
                    await EnsureSuccessAsync(marker, path.Path).ConfigureAwait(false);
                }
            }
        }, cancellationToken).ConfigureAwait(false);
    }

    public override async Task MoveAsync(VfsPath source, VfsPath destination, bool overwrite, CancellationToken cancellationToken)
    {
        if (!CanHandle(destination) || source.Authority != destination.Authority)
        {
            throw new CrossDeviceMoveException("Moving between different servers is done by copying.");
        }
        var (fromContainer, fromName) = Split(source.Path);
        var (toContainer, toName) = Split(destination.Path);
        if (fromName.Length == 0 || toName.Length == 0)
        {
            throw new IOException("Swift: containers cannot be renamed.");
        }
        var entry = await GetEntryAsync(source, cancellationToken).ConfigureAwait(false) ?? throw new FileNotFoundException($"Not found: {source.Path}");
        if (!string.Equals(source.Path, destination.Path, StringComparison.Ordinal) && await GetEntryAsync(destination, cancellationToken).ConfigureAwait(false) is { } existing
            && (!overwrite || existing.IsDirectory))
        {
            throw new IOException($"Already exists: {destination.Name}");
        }
        await UseAsync(source, async session =>
        {
            var moves = new List<(string From, string To)>();
            if (entry.IsDirectory)
            {
                var prefix = fromName.TrimEnd('/') + "/";
                var target = toName.TrimEnd('/') + "/";
                await foreach (var n in NamesAsync(session, fromContainer, prefix, cancellationToken).ConfigureAwait(false))
                {
                    moves.Add((n, target + n[prefix.Length..]));
                }
                using var head = await SendAsync(session, HttpMethod.Head, fromContainer, fromName.TrimEnd('/'), null, cancellationToken).ConfigureAwait(false);
                if (head.IsSuccessStatusCode && IsDirectoryMarker(head))
                {
                    moves.Add((fromName.TrimEnd('/'), toName.TrimEnd('/')));
                }
            }
            else
            {
                moves.Add((fromName, toName));
            }
            foreach (var (from, to) in moves)
            {
                cancellationToken.ThrowIfCancellationRequested();
                // copied on the server (a large object's manifest itself: its segments stay where they are), then the old name
                // deleted without its segments
                using (var copy = await SendAsync(session, HttpMethod.Put, toContainer, to, "multipart-manifest=get", cancellationToken,
                    configure: r => r.Headers.TryAddWithoutValidation("X-Copy-From", "/" + Uri.EscapeDataString(fromContainer) + "/" + Escape(from))).ConfigureAwait(false))
                {
                    await EnsureSuccessAsync(copy, "/" + toContainer + "/" + to).ConfigureAwait(false);
                }
                using var delete = await SendAsync(session, HttpMethod.Delete, fromContainer, from, null, cancellationToken).ConfigureAwait(false);
                if (delete.StatusCode != HttpStatusCode.NotFound)
                {
                    await EnsureSuccessAsync(delete, "/" + fromContainer + "/" + from).ConfigureAwait(false);
                }
            }
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Keeps the modification time in the object's metadata (POST replaces the metadata: the others are sent again).</summary>
    public override async Task SetTimesAsync(VfsPath path, DateTime? creationTime, DateTime? lastWriteTime, CancellationToken cancellationToken)
    {
        var (container, name) = Split(path.Path);
        if (lastWriteTime is not { } time || time.Year < 1980 || container.Length == 0 || name.Length == 0 || name.EndsWith('/'))
        {
            return;
        }
        await UseAsync(path, async session =>
        {
            var metadata = new List<(string Name, string Value)>();
            using (var head = await SendAsync(session, HttpMethod.Head, container, name, null, cancellationToken).ConfigureAwait(false))
            {
                if (!head.IsSuccessStatusCode || IsDirectoryMarker(head))
                {
                    return; // a folder
                }
                foreach (var (key, values) in head.Headers)
                {
                    if (key.StartsWith("X-Object-Meta-", StringComparison.OrdinalIgnoreCase) && !key.Equals(MtimeHeader, StringComparison.OrdinalIgnoreCase))
                    {
                        metadata.AddRange(values.Select(v => (key, v)));
                    }
                }
            }
            using var response = await SendAsync(session, HttpMethod.Post, container, name, null, cancellationToken, configure: r =>
            {
                foreach (var (key, value) in metadata)
                {
                    r.Headers.TryAddWithoutValidation(key, value);
                }
                r.Headers.TryAddWithoutValidation(MtimeHeader, S3FileSystemProvider.MtimeValue(time));
            }).ConfigureAwait(false);
            await EnsureSuccessAsync(response, path.Path).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>A part of the upload buffer as a request body (made again for a second try: it seeks to its start).</summary>
    private sealed class SliceStream(Stream inner, long start, long length) : Stream
    {
        private long _position;

        public override bool CanRead => true;

        public override bool CanSeek => true;

        public override bool CanWrite => false;

        public override long Length => length;

        public override long Position
        {
            get => _position;
            set => _position = Math.Clamp(value, 0, length);
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            var left = (int)Math.Min(buffer.Length, length - _position);
            if (left <= 0)
            {
                return 0;
            }
            inner.Position = start + _position;
            var read = inner.Read(buffer[..left]);
            _position += read;
            return read;
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var left = (int)Math.Min(buffer.Length, length - _position);
            if (left <= 0)
            {
                return 0;
            }
            inner.Position = start + _position;
            var read = await inner.ReadAsync(buffer[..left], cancellationToken).ConfigureAwait(false);
            _position += read;
            return read;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override long Seek(long offset, SeekOrigin origin)
        {
            Position = origin switch
            {
                SeekOrigin.Begin => offset,
                SeekOrigin.Current => _position + offset,
                _ => length + offset,
            };
            return _position;
        }

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
