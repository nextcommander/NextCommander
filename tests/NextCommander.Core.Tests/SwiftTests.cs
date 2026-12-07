using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using NextCommander.Core.Config;
using NextCommander.Core.Operations;
using NextCommander.Core.Vfs;
using NextCommander.Vfs.Local;
using NextCommander.Vfs.Remote;

namespace NextCommander.Core.Tests;

/// <summary>OpenStack Swift (user's request, 6 December 2026) against <see cref="FakeSwift"/>: the logins, folders, large objects, times.</summary>
public sealed class SwiftTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly FakeSwift _server = new();

    public void Dispose() => _dir.Dispose();

    private SwiftFileSystemProvider Provider(string authPath = "/v3", string region = "", string? project = "demo", bool apiKey = false, string password = FakeSwift.Password) =>
        new(new RemoteHooks
        {
            ResolveConnection = (_, _) => new RemoteConnection
            {
                Protocol = RemoteProtocol.Swift, Host = "auth.test", User = FakeSwift.User, PlainHttp = true,
                SwiftAuthPath = authPath, Region = region, SwiftProject = project, SwiftApiKey = apiKey,
            },
            GetPassword = (_, retry) => Task.FromResult<string?>(retry ? null : password),
        })
        { HandlerFactory = () => _server };

    private static VfsPath P(string path) => VfsPath.Create("swift", "tester@auth.test", path);

    [Theory]
    [InlineData("/v3", SwiftFileSystemProvider.AuthVersion.V3, "/v3")]
    [InlineData("v3/auth/tokens", SwiftFileSystemProvider.AuthVersion.V3, "/v3")]
    [InlineData("/identity/v3/", SwiftFileSystemProvider.AuthVersion.V3, "/identity/v3")]
    [InlineData("/v2.0", SwiftFileSystemProvider.AuthVersion.V2, "/v2.0")]
    [InlineData("/v2.0/tokens", SwiftFileSystemProvider.AuthVersion.V2, "/v2.0")]
    [InlineData("/auth/v1.0", SwiftFileSystemProvider.AuthVersion.V1, "/auth/v1.0")]
    [InlineData("", SwiftFileSystemProvider.AuthVersion.V1, "/auth/v1.0")]
    public void The_identity_service_s_version_comes_from_its_path(string typed, SwiftFileSystemProvider.AuthVersion version, string path) =>
        Assert.Equal((version, path), SwiftFileSystemProvider.AuthOf(typed));

    [Fact]
    public void The_region_picks_the_storage_address()
    {
        (string, string)[] endpoints = [("GRA", "https://gra/v1/AUTH_x"), ("SBG", "https://sbg/v1/AUTH_x")];
        Assert.Equal("https://gra/v1/AUTH_x", SwiftFileSystemProvider.PickEndpoint(endpoints, ""));
        Assert.Equal("https://sbg/v1/AUTH_x", SwiftFileSystemProvider.PickEndpoint(endpoints, "sbg"));
        var error = Assert.Throws<IOException>(() => SwiftFileSystemProvider.PickEndpoint(endpoints, "BHS"));
        Assert.Contains("GRA, SBG", error.Message, StringComparison.Ordinal);
        Assert.Throws<IOException>(() => SwiftFileSystemProvider.PickEndpoint([], ""));
    }

    [Fact]
    public void Swift_is_object_storage_with_its_scheme()
    {
        var info = RemoteProtocols.FromScheme("swift");
        Assert.NotNull(info);
        Assert.Equal(RemoteProtocol.Swift, info.Protocol);
        Assert.True(info.IsObjectStorage);
        Assert.Equal(80, new RemoteConnection { Protocol = RemoteProtocol.Swift, PlainHttp = true }.EffectivePort);
        Assert.True(new RemoteConnection { Protocol = RemoteProtocol.Swift }.IsHttp);
    }

    [Theory]
    [InlineData("/v3", "", false)]
    [InlineData("/v3", "SBG", false)]
    [InlineData("/v2.0", "", false)]
    [InlineData("/v2.0", "", true)]
    [InlineData("/auth/v1.0", "", false)]
    public async Task Every_login_kind_reaches_the_containers(string authPath, string region, bool apiKey)
    {
        _server.Containers["photos"] = new();
        await using var swift = Provider(authPath, region, apiKey: apiKey, password: apiKey ? FakeSwift.ApiKey : FakeSwift.Password);
        var root = await swift.ListAsync(P("/"), CancellationToken.None);
        Assert.Equal(["photos"], root.Select(e => e.Name));
        Assert.Equal(region == "SBG" ? "sbg" : "gra", _server.LastRegion);
    }

    [Fact]
    public async Task A_refused_login_asks_for_the_password_again()
    {
        var asked = new List<bool>();
        await using var swift = new SwiftFileSystemProvider(new RemoteHooks
        {
            ResolveConnection = (_, _) => new RemoteConnection { Protocol = RemoteProtocol.Swift, Host = "auth.test", User = FakeSwift.User, PlainHttp = true, SwiftProject = "demo" },
            GetPassword = (_, retry) =>
            {
                asked.Add(retry);
                return Task.FromResult<string?>(retry ? FakeSwift.Password : "wrong");
            },
        })
        { HandlerFactory = () => _server };
        _server.Containers["c"] = new();
        Assert.Single(await swift.ListAsync(P("/"), CancellationToken.None));
        Assert.Equal([false, true], asked);
    }

    [Fact]
    public async Task A_token_that_ran_out_is_renewed()
    {
        _server.Containers["c"] = new();
        await using var swift = Provider();
        await swift.ListAsync(P("/"), CancellationToken.None);
        var logins = _server.Logins;
        _server.ExpireTokens();
        Assert.Single(await swift.ListAsync(P("/"), CancellationToken.None));
        Assert.Equal(logins + 1, _server.Logins);
    }

    [Fact]
    public async Task Folders_files_renames_and_deletes()
    {
        await using var swift = Provider();
        var registry = new ProviderRegistry([new LocalFileSystemProvider(), swift]);
        await swift.CreateDirectoryAsync(P("/box"), CancellationToken.None);
        await swift.CreateDirectoryAsync(P("/box/sub"), CancellationToken.None);
        Assert.Equal("application/directory", _server.Containers["box"]["sub/"].Type);

        _dir.Write(Path.Combine("src", "a.txt"), "hello swift", new DateTime(2021, 6, 7, 8, 9, 10));
        _dir.Write(Path.Combine("src", "deep", "ğüş b.bin"), new string('x', 3000));
        var src = await registry.Resolve(VfsPath.Local(_dir.Root)).ListAsync(VfsPath.Local(Path.Combine(_dir.Root, "src")), CancellationToken.None);
        var upload = new CopyMoveJob(registry, src, P("/box/sub"), move: false);
        await upload.RunAsync();
        Assert.True(upload.State == JobState.Completed, upload.Failure?.ToString() ?? string.Join("; ", upload.Errors.Select(e => e.Message)));

        var listed = await swift.ListAsync(P("/box/sub"), CancellationToken.None);
        Assert.Equal(["a.txt", "deep"], listed.Select(e => e.Name).Order(StringComparer.Ordinal));
        var a = listed.Single(e => e.Name == "a.txt");
        Assert.Equal(11, a.Size);
        Assert.Equal(new DateTime(2021, 6, 7, 8, 9, 10), a.LastWriteTime, TimeSpan.FromSeconds(1));
        Assert.Equal(["ğüş b.bin"], (await swift.ListAsync(P("/box/sub/deep"), CancellationToken.None)).Select(e => e.Name));
        Assert.True((await swift.GetEntryAsync(P("/box/sub/deep"), CancellationToken.None))!.IsDirectory);

        await swift.MoveAsync(P("/box/sub"), P("/box/moved"), false, CancellationToken.None);
        Assert.Null(await swift.GetEntryAsync(P("/box/sub"), CancellationToken.None));
        await using (var read = await swift.OpenReadAsync(P("/box/moved/a.txt"), CancellationToken.None))
        using (var reader = new StreamReader(read))
        {
            Assert.Equal("hello swift", await reader.ReadToEndAsync());
        }
        Assert.Contains("moved/", _server.Containers["box"].Keys);

        await Assert.ThrowsAsync<IOException>(() => swift.DeleteAsync(P("/box/moved"), recursive: false, CancellationToken.None));
        await swift.DeleteAsync(P("/box"), recursive: true, CancellationToken.None);
        Assert.Empty(_server.Containers);
    }

    [Fact]
    public async Task Large_files_go_in_segments_and_their_segments_go_with_them()
    {
        _server.Containers["big"] = new();
        await using var swift = Provider();
        swift.SegmentThreshold = 1000;
        swift.SegmentSize = 400;
        var data = Enumerable.Range(0, 2500).Select(i => (byte)(i * 7)).ToArray();
        await using (var write = await swift.OpenWriteAsync(P("/big/file.bin"), false, CancellationToken.None))
        {
            await write.WriteAsync(data);
        }
        Assert.Equal(7, _server.Containers["big_segments"].Count);
        Assert.True(_server.Containers["big"]["file.bin"].Manifest is { Count: 7 });
        Assert.Equal(2500, (await swift.GetEntryAsync(P("/big/file.bin"), CancellationToken.None))!.Size);

        // renamed: the manifest moves, the segments stay and still serve the data
        await swift.MoveAsync(P("/big/file.bin"), P("/big/renamed.bin"), false, CancellationToken.None);
        Assert.Equal(7, _server.Containers["big_segments"].Count);
        using (var copy = new MemoryStream())
        {
            await using var read = await swift.OpenReadAsync(P("/big/renamed.bin"), CancellationToken.None);
            await read.CopyToAsync(copy);
            Assert.Equal(data, copy.ToArray());
        }

        // written over with a small file: the old segments go first
        await using (var write = await swift.OpenWriteAsync(P("/big/renamed.bin"), true, CancellationToken.None))
        {
            await write.WriteAsync(new byte[10]);
        }
        Assert.Empty(_server.Containers["big_segments"]);
        await using (var write = await swift.OpenWriteAsync(P("/big/again.bin"), false, CancellationToken.None))
        {
            await write.WriteAsync(data);
        }
        await swift.DeleteAsync(P("/big/again.bin"), recursive: false, CancellationToken.None);
        Assert.Empty(_server.Containers["big_segments"]);
    }

    [Fact]
    public async Task Setting_the_time_keeps_the_other_metadata_and_slashless_folders_are_folders()
    {
        _server.Containers["c"] = new()
        {
            ["f.txt"] = new FakeSwift.Obj { Data = "x"u8.ToArray(), Meta = { ["X-Object-Meta-Color"] = "blue" } },
            ["old"] = new FakeSwift.Obj { Type = "application/directory" },
            ["old/in.txt"] = new FakeSwift.Obj { Data = "y"u8.ToArray() },
        };
        await using var swift = Provider();
        var time = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Local);
        await swift.SetTimesAsync(P("/c/f.txt"), null, time, CancellationToken.None);
        Assert.Equal("blue", _server.Containers["c"]["f.txt"].Meta["X-Object-Meta-Color"]);
        Assert.Equal(time, (await swift.GetEntryAsync(P("/c/f.txt"), CancellationToken.None))!.LastWriteTime, TimeSpan.FromSeconds(1));

        var listed = await swift.ListAsync(P("/c"), CancellationToken.None);
        Assert.Equal(["f.txt", "old"], listed.Select(e => e.Name).Order(StringComparer.Ordinal));
        Assert.True(listed.Single(e => e.Name == "old").IsDirectory);
        await swift.DeleteAsync(P("/c/old"), recursive: true, CancellationToken.None);
        Assert.Equal(["f.txt"], _server.Containers["c"].Keys);
    }

    [Fact]
    public async Task An_application_credential_logs_in_without_a_project()
    {
        _server.AppCredential = ("cred-id", "cred-secret");
        _server.Containers["c"] = new();
        await using var swift = new SwiftFileSystemProvider(new RemoteHooks
        {
            ResolveConnection = (_, _) => new RemoteConnection
            {
                Protocol = RemoteProtocol.Swift, Host = "auth.test", User = "cred-id", PlainHttp = true, SwiftProject = "ignored", SwiftAppCredential = true,
            },
            GetPassword = (_, retry) => Task.FromResult<string?>(retry ? null : "cred-secret"),
        })
        { HandlerFactory = () => _server };
        Assert.Single(await swift.ListAsync(P("/"), CancellationToken.None));
    }

    [Fact]
    public void A_temporary_url_is_signed_over_the_unescaped_path()
    {
        var url = SwiftFileSystemProvider.TempUrl("https://gra.example/v1/AUTH_demo/", "my c", "a/b ü.txt", "key", "sha256", 1_700_000_000);
        var expected = Convert.ToHexStringLower(System.Security.Cryptography.HMACSHA256.HashData("key"u8.ToArray(),
            Encoding.UTF8.GetBytes("GET\n1700000000\n/v1/AUTH_demo/my c/a/b ü.txt")));
        Assert.Equal($"https://gra.example/v1/AUTH_demo/my%20c/a/b%20%C3%BC.txt?temp_url_sig={expected}&temp_url_expires=1700000000", url);
    }

    [Fact]
    public async Task Share_links_need_the_temp_url_key_and_use_the_cluster_s_digest()
    {
        _server.Containers["c"] = new() { ["f.txt"] = new FakeSwift.Obj { Data = [1] } };
        await using var swift = Provider();
        Assert.Equal(ShareLinkKind.Expiring, swift.ShareLinkKindOf(P("/c/f.txt")));
        Assert.Equal(ShareLinkKind.None, swift.ShareLinkKindOf(P("/c")));
        var missing = await Assert.ThrowsAnyAsync<IOException>(() => swift.CreateShareLinkAsync(P("/c/f.txt"), TimeSpan.FromHours(1), CancellationToken.None));
        Assert.Contains("Temp URL key", missing.Message, StringComparison.Ordinal);

        _server.AccountMeta["X-Account-Meta-Temp-URL-Key"] = "k1";
        _server.Info = "{\"tempurl\": {\"allowed_digests\": [\"sha1\", \"sha512\"]}}";
        var link = await swift.CreateShareLinkAsync(P("/c/f.txt"), TimeSpan.FromHours(1), CancellationToken.None);
        var expires = link.Expires!.Value.ToUnixTimeSeconds();
        Assert.Equal(SwiftFileSystemProvider.TempUrl("http://gra/v1/AUTH_demo", "c", "f.txt", "k1", "sha512", expires), link.Url);
        Assert.InRange(link.Expires.Value - DateTimeOffset.UtcNow, TimeSpan.FromMinutes(59), TimeSpan.FromMinutes(61));

        _server.Info = "{\"swift\": {}}";
        await Assert.ThrowsAnyAsync<IOException>(() => swift.CreateShareLinkAsync(P("/c/f.txt"), TimeSpan.FromHours(1), CancellationToken.None));
    }

    [Fact]
    public async Task Listings_go_page_by_page()
    {
        var container = new SortedDictionary<string, FakeSwift.Obj>(StringComparer.Ordinal);
        for (var i = 0; i < 25; i++)
        {
            container[$"f{i:D2}.txt"] = new FakeSwift.Obj { Data = [1] };
        }
        _server.Containers["many"] = container;
        await using var swift = Provider();
        swift.PageSize = 10;
        swift.StoredTimesLimit = 0;
        Assert.Equal(25, (await swift.ListAsync(P("/many"), CancellationToken.None)).Count);
        Assert.Equal(3, _server.Listings);
    }
}

/// <summary>
/// An in-memory Swift with Keystone v3 / v2 (password or Rackspace API key) and v1 logins: containers, objects with
/// metadata, delimited listings in pages, server copies, static large objects.
/// </summary>
internal sealed class FakeSwift : HttpMessageHandler
{
    public const string User = "tester";
    public const string Password = "secret";
    public const string ApiKey = "api-key";

    public sealed class Obj
    {
        public byte[] Data { get; set; } = [];

        public string Type { get; set; } = "application/octet-stream";

        public Dictionary<string, string> Meta { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        public DateTime Modified { get; set; } = DateTime.UtcNow;

        /// <summary>A static large object: its segments ("/container/name").</summary>
        public List<string>? Manifest { get; set; }
    }

    public Dictionary<string, SortedDictionary<string, Obj>> Containers { get; } = [];

    public int Logins { get; private set; }

    public int Listings { get; private set; }

    public string? LastRegion { get; private set; }

    /// <summary>The account's metadata (X-Account-Meta-...), sent with a HEAD of the account.</summary>
    public Dictionary<string, string> AccountMeta { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The cluster's /info (null: 404).</summary>
    public string? Info { get; set; }

    /// <summary>An application credential that logs in (id, secret).</summary>
    public (string Id, string Secret)? AppCredential { get; set; }

    private string _token = "t0";

    public void ExpireTokens() => _token = "t" + (Logins + 100);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri!.AbsolutePath;
        var query = System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query);
        var body = request.Content is null ? [] : await request.Content.ReadAsByteArrayAsync(cancellationToken);
        if (path.StartsWith("/v3/", StringComparison.Ordinal) || path.StartsWith("/v2.0/", StringComparison.Ordinal) || path == "/auth/v1.0")
        {
            return Login(request, path, body);
        }
        if (path == "/info")
        {
            return Info is null ? new HttpResponseMessage(HttpStatusCode.NotFound) : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Info) };
        }
        if (!request.Headers.TryGetValues("X-Auth-Token", out var tokens) || tokens.First() != _token)
        {
            return new HttpResponseMessage(HttpStatusCode.Unauthorized) { Content = new StringContent("<html><h1>Unauthorized</h1></html>") };
        }
        var parts = path.Split('/', 5); // "", "v1", "AUTH_demo", container, object
        LastRegion = request.RequestUri.Host;
        var container = parts.Length > 3 ? Uri.UnescapeDataString(parts[3]) : string.Empty;
        var name = parts.Length > 4 ? Uri.UnescapeDataString(parts[4]) : string.Empty;
        if (container.Length == 0 && request.Method == HttpMethod.Head)
        {
            var head = new HttpResponseMessage(HttpStatusCode.NoContent) { Content = new ByteArrayContent([]) };
            foreach (var (key, value) in AccountMeta)
            {
                head.Headers.TryAddWithoutValidation(key, value);
            }
            return head;
        }
        if (container.Length == 0)
        {
            Listings++;
            return JsonList(Containers.Keys.Order(StringComparer.Ordinal).Select(c => new JsonObject { ["name"] = c, ["count"] = Containers[c].Count }), query);
        }
        if (name.Length == 0)
        {
            return ContainerRequest(request.Method, container, query);
        }
        if (!Containers.TryGetValue(container, out var objects))
        {
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }
        var method = request.Method;
        if (method == HttpMethod.Put)
        {
            if (request.Headers.TryGetValues("X-Copy-From", out var from))
            {
                var source = Uri.UnescapeDataString(from.First()).TrimStart('/').Split('/', 2);
                if (!Containers.TryGetValue(source[0], out var sc) || !sc.TryGetValue(source[1], out var original))
                {
                    return new HttpResponseMessage(HttpStatusCode.NotFound);
                }
                objects[name] = query["multipart-manifest"] == "get" || original.Manifest is null
                    ? new Obj { Data = original.Data, Type = original.Type, Meta = new(original.Meta, StringComparer.OrdinalIgnoreCase), Manifest = original.Manifest, Modified = DateTime.UtcNow }
                    : new Obj { Data = Content(original), Type = original.Type, Meta = new(original.Meta, StringComparer.OrdinalIgnoreCase) };
                return new HttpResponseMessage(HttpStatusCode.Created);
            }
            var obj = new Obj { Data = body, Type = request.Content?.Headers.ContentType?.MediaType ?? "application/octet-stream" };
            if (query["multipart-manifest"] == "put")
            {
                obj.Manifest = [.. JsonNode.Parse(body)!.AsArray().Select(s => s!["path"]!.GetValue<string>())];
                obj.Data = [];
            }
            objects[name] = obj;
            var created = new HttpResponseMessage(HttpStatusCode.Created);
            created.Headers.TryAddWithoutValidation("ETag", "\"" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(body)[..16]) + "\"");
            return created;
        }
        if (!objects.TryGetValue(name, out var found))
        {
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }
        if (method == HttpMethod.Delete)
        {
            objects.Remove(name);
            if (query["multipart-manifest"] == "delete" && found.Manifest is not null)
            {
                foreach (var segment in found.Manifest)
                {
                    var s = segment.TrimStart('/').Split('/', 2);
                    Containers[s[0]].Remove(s[1]);
                }
            }
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        }
        if (method == HttpMethod.Post)
        {
            found.Meta = request.Headers.Where(h => h.Key.StartsWith("X-Object-Meta-", StringComparison.OrdinalIgnoreCase))
                .ToDictionary(h => h.Key, h => h.Value.First(), StringComparer.OrdinalIgnoreCase);
            return new HttpResponseMessage(HttpStatusCode.Accepted);
        }
        var data = Content(found);
        var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(method == HttpMethod.Head ? [] : data) };
        response.Content.Headers.ContentLength = data.Length;
        response.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(found.Type);
        response.Content.Headers.LastModified = found.Modified;
        foreach (var (key, value) in found.Meta)
        {
            response.Headers.TryAddWithoutValidation(key, value);
        }
        if (found.Manifest is not null)
        {
            response.Headers.TryAddWithoutValidation("X-Static-Large-Object", "True");
        }
        return response;
    }

    private byte[] Content(Obj obj) => obj.Manifest is null
        ? obj.Data
        : [.. obj.Manifest.SelectMany(s =>
        {
            var p = s.TrimStart('/').Split('/', 2);
            return Containers[p[0]][p[1]].Data;
        })];

    private HttpResponseMessage ContainerRequest(HttpMethod method, string container, System.Collections.Specialized.NameValueCollection query)
    {
        if (method == HttpMethod.Put)
        {
            var exists = Containers.ContainsKey(container);
            Containers.TryAdd(container, new(StringComparer.Ordinal));
            return new HttpResponseMessage(exists ? HttpStatusCode.Accepted : HttpStatusCode.Created);
        }
        if (!Containers.TryGetValue(container, out var objects))
        {
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }
        if (method == HttpMethod.Delete)
        {
            if (objects.Count > 0)
            {
                return new HttpResponseMessage(HttpStatusCode.Conflict);
            }
            Containers.Remove(container);
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        }
        if (method == HttpMethod.Head)
        {
            return new HttpResponseMessage(HttpStatusCode.NoContent) { Content = new ByteArrayContent([]) };
        }
        Listings++;
        var prefix = query["prefix"] ?? string.Empty;
        var delimiter = query["delimiter"];
        var items = new List<JsonObject>();
        var subdirs = new HashSet<string>();
        foreach (var (key, obj) in objects.Where(o => o.Key.StartsWith(prefix, StringComparison.Ordinal)))
        {
            var rest = key[prefix.Length..];
            var cut = delimiter is null ? -1 : rest.IndexOf(delimiter, StringComparison.Ordinal);
            if (cut >= 0)
            {
                // a deeper name, or "name/" itself: the subdir (Swift folds the marker object into it)
                var subdir = prefix + rest[..(cut + 1)];
                if (subdirs.Add(subdir))
                {
                    items.Add(new JsonObject { ["subdir"] = subdir });
                }
                continue;
            }
            items.Add(new JsonObject
            {
                ["name"] = key, ["bytes"] = Content(obj).Length, ["content_type"] = obj.Type,
                ["last_modified"] = obj.Modified.ToString("yyyy-MM-dd'T'HH:mm:ss.ffffff", CultureInfo.InvariantCulture),
            });
        }
        return JsonList(items, query);
    }

    private static HttpResponseMessage JsonList(IEnumerable<JsonObject> items, System.Collections.Specialized.NameValueCollection query)
    {
        var marker = query["marker"];
        var limit = int.TryParse(query["limit"], out var l) ? l : 10_000;
        var page = items.Where(i => marker is null || string.CompareOrdinal((i["name"] ?? i["subdir"])!.GetValue<string>(), marker) > 0).Take(limit);
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(new JsonArray([.. page]).ToJsonString(), Encoding.UTF8, "application/json"),
        };
    }

    private HttpResponseMessage Login(HttpRequestMessage request, string path, byte[] body)
    {
        bool ok;
        if (path == "/auth/v1.0")
        {
            ok = request.Headers.GetValues("X-Auth-User").First() == User && request.Headers.GetValues("X-Auth-Key").First() == Password;
        }
        else
        {
            var auth = JsonNode.Parse(body)!["auth"]!;
            ok = auth["identity"]?["application_credential"] is { } credential
                ? AppCredential is { } expected && credential["id"]!.GetValue<string>() == expected.Id && credential["secret"]!.GetValue<string>() == expected.Secret
                    && auth["scope"] is null
                : path.StartsWith("/v3/", StringComparison.Ordinal)
                ? auth["identity"]!["password"]!["user"]!["name"]!.GetValue<string>() == User
                    && auth["identity"]!["password"]!["user"]!["password"]!.GetValue<string>() == Password
                    && auth["scope"]!["project"]!["name"]!.GetValue<string>() == "demo"
                : auth["passwordCredentials"] is { } p
                    ? p["username"]!.GetValue<string>() == User && p["password"]!.GetValue<string>() == Password
                    : auth["RAX-KSKEY:apiKeyCredentials"]!["apiKey"]!.GetValue<string>() == ApiKey;
        }
        if (!ok)
        {
            return new HttpResponseMessage(HttpStatusCode.Unauthorized) { Content = new StringContent("{\"error\": {\"message\": \"The request you have made requires authentication.\"}}") };
        }
        Logins++;
        _token = "t" + Logins;
        if (path == "/auth/v1.0")
        {
            var v1 = new HttpResponseMessage(HttpStatusCode.OK);
            v1.Headers.TryAddWithoutValidation("X-Storage-Url", "http://gra/v1/AUTH_demo");
            v1.Headers.TryAddWithoutValidation("X-Auth-Token", _token);
            return v1;
        }
        if (path.StartsWith("/v3/", StringComparison.Ordinal))
        {
            var catalog = new JsonArray(
                new JsonObject { ["type"] = "identity", ["endpoints"] = new JsonArray(new JsonObject { ["interface"] = "public", ["url"] = "http://auth.test/v3", ["region_id"] = "GRA" }) },
                new JsonObject
                {
                    ["type"] = "object-store",
                    ["endpoints"] = new JsonArray(
                        new JsonObject { ["interface"] = "internal", ["url"] = "http://internal/v1/AUTH_demo", ["region_id"] = "GRA" },
                        new JsonObject { ["interface"] = "public", ["url"] = "http://gra/v1/AUTH_demo", ["region_id"] = "GRA" },
                        new JsonObject { ["interface"] = "public", ["url"] = "http://sbg/v1/AUTH_demo", ["region_id"] = "SBG" }),
                });
            var v3 = new HttpResponseMessage(HttpStatusCode.Created)
            {
                Content = new StringContent(new JsonObject { ["token"] = new JsonObject { ["catalog"] = catalog } }.ToJsonString(), Encoding.UTF8, "application/json"),
            };
            v3.Headers.TryAddWithoutValidation("X-Subject-Token", _token);
            return v3;
        }
        var access = new JsonObject
        {
            ["token"] = new JsonObject { ["id"] = _token },
            ["serviceCatalog"] = new JsonArray(new JsonObject
            {
                ["type"] = "object-store",
                ["endpoints"] = new JsonArray(new JsonObject { ["region"] = "GRA", ["publicURL"] = "http://gra/v1/AUTH_demo" }),
            }),
        };
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(new JsonObject { ["access"] = access }.ToJsonString(), Encoding.UTF8, "application/json"),
        };
    }
}
