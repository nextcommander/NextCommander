using System.Net;
using System.Text;
using System.Text.Json;
using NextCommander.Core.Ai;
using NextCommander.Core.Search;
using NextCommander.Core.Vfs;
using NextCommander.Vfs.Local;

namespace NextCommander.Core.Tests;

/// <summary>The search by meaning (user's request, 5 December 2026): the embedding clients against fake servers, the index.</summary>
public sealed class SemanticSearchTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("nc-semantic-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    /// <summary>A vector per text: how often each topic word occurs (a meaning that words alone tell).</summary>
    private sealed class FakeEmbeddings : IEmbeddingClient
    {
        private static readonly string[] s_topics = ["invoice", "cat", "recipe", "travel"];

        public string Description => "Fake · words";

        public bool IsLocal => true;

        public List<string> Embedded { get; } = [];

        public Task<float[][]> EmbedAsync(IReadOnlyList<string> texts, CancellationToken cancellationToken)
        {
            Embedded.AddRange(texts);
            return Task.FromResult(texts.Select(t => s_topics.Select(w => (float)Count(t, w) + 0.01f).ToArray()).ToArray());
        }

        private static int Count(string text, string word)
        {
            var count = 0;
            for (var i = text.IndexOf(word, StringComparison.OrdinalIgnoreCase); i >= 0; i = text.IndexOf(word, i + 1, StringComparison.OrdinalIgnoreCase))
            {
                count++;
            }
            return count;
        }
    }

    private sealed class FakeServer(HttpStatusCode status, string reply) : HttpMessageHandler
    {
        public List<(HttpRequestMessage Request, string Body)> Requests { get; } = [];

        public bool Unreachable { get; init; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add((request, request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken)));
            if (Unreachable)
            {
                throw new HttpRequestException("No connection could be made");
            }
            return new HttpResponseMessage(status) { Content = new StringContent(reply, Encoding.UTF8, "application/json") };
        }
    }

    private VfsEntry Entry(string name, string text, DateTime? time = null)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, text);
        File.SetLastWriteTimeUtc(path, time ?? new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc));
        var info = new FileInfo(path);
        return new VfsEntry { Name = Path.GetFileName(name), Path = VfsPath.Local(path), Size = info.Length, LastWriteTime = info.LastWriteTime };
    }

    private static Task<string?> Read(VfsEntry entry, CancellationToken token) => Task.FromResult<string?>(File.ReadAllText(entry.Path.ToDisplayString()));

    [Fact]
    public void Texts_are_cut_at_line_ends_without_blank_lines()
    {
        var line = new string('a', 500);
        var text = string.Join("\n", "first", "", line, line, line, "", "last");
        var parts = SemanticIndex.Split(text);
        Assert.Equal(2, parts.Count);
        Assert.Equal(1, parts[0].Line);
        Assert.StartsWith("first\n", parts[0].Text, StringComparison.Ordinal);
        Assert.Equal(7, parts[1].Line);
        Assert.Equal("last", parts[1].Text);
        Assert.Empty(SemanticIndex.Split("\n \n"));
        // one long file gives at most MaxChunksPerFile parts
        Assert.Equal(SemanticIndex.MaxChunksPerFile, SemanticIndex.Split(string.Join("\n", Enumerable.Repeat(new string('b', 1300), 40))).Count);
    }

    [Fact]
    public async Task The_closest_files_come_first_and_known_files_are_not_sent_again()
    {
        var files = new[]
        {
            Entry("bills.txt", "The invoice of November.\nPay the invoice by Friday."),
            Entry("pets.md", "My cat sleeps all day.\nThe cat food is in the kitchen."),
            Entry("soup.txt", "A recipe for lentil soup."),
        };
        var client = new FakeEmbeddings();
        var index = new SemanticIndex(client.Description);
        var progress = new List<(int, int)>();

        var hits = await index.SearchAsync(files, "cat", client, Read, new SyncProgress(progress), CancellationToken.None);
        Assert.Equal("pets.md", hits[0].Entry.Name);
        Assert.True(hits[0].Score > 0.9);
        Assert.Equal(1, hits[0].Line);
        Assert.Contains("cat sleeps", hits[0].Preview, StringComparison.Ordinal);
        Assert.Equal(3, hits.Count);
        Assert.Equal(4, client.Embedded.Count); // three files of one part each, the question
        Assert.Contains((3, 3), progress);

        client.Embedded.Clear();
        hits = await index.SearchAsync(files, "invoice", client, Read, null, CancellationToken.None);
        Assert.Equal("bills.txt", hits[0].Entry.Name);
        Assert.Equal(["invoice"], client.Embedded); // only the question: the files are known

        // a changed file is read again
        client.Embedded.Clear();
        files[2] = Entry("soup.txt", "A travel guide for Rome, travel light.", new DateTime(2026, 12, 2, 10, 0, 0, DateTimeKind.Utc));
        hits = await index.SearchAsync(files, "travel", client, Read, null, CancellationToken.None);
        Assert.Equal("soup.txt", hits[0].Entry.Name);
        Assert.Equal(2, client.Embedded.Count);
        Assert.Equal((3, 3), (index.FileCount, index.ChunkCount));
    }

    [Fact]
    public async Task Files_without_text_are_left_out()
    {
        var files = new[] { Entry("a.txt", "cat"), Entry("b.bin", "x") };
        var client = new FakeEmbeddings();
        var index = new SemanticIndex(client.Description);
        var hits = await index.SearchAsync(files, "cat", client, (e, t) => Task.FromResult<string?>(e.Name == "b.bin" ? null : "cat"), null, CancellationToken.None);
        Assert.Equal("a.txt", Assert.Single(hits).Entry.Name);
    }

    [Fact]
    public async Task The_index_is_kept_for_one_model_and_a_damaged_file_starts_again()
    {
        var files = new[] { Entry("pets.md", "My cat."), Entry("bills.txt", "An invoice.") };
        var client = new FakeEmbeddings();
        var index = new SemanticIndex(client.Description);
        await index.SearchAsync(files, "cat", client, Read, null, CancellationToken.None);
        var path = Path.Combine(_dir, "index", "fake.bin");
        index.Save(path);

        var loaded = SemanticIndex.Load(path, client.Description);
        Assert.Equal((2, 2), (loaded.FileCount, loaded.ChunkCount));
        client.Embedded.Clear();
        var hits = await loaded.SearchAsync(files, "invoice", client, Read, null, CancellationToken.None);
        Assert.Equal("bills.txt", hits[0].Entry.Name);
        Assert.Equal(["invoice"], client.Embedded);

        Assert.Equal(0, SemanticIndex.Load(path, "Other · model").FileCount);
        File.WriteAllBytes(path, [1, 2, 3, 4, 5, 6, 7]);
        Assert.Equal(0, SemanticIndex.Load(path, client.Description).FileCount);
        Assert.Equal(0, SemanticIndex.Load(Path.Combine(_dir, "missing.bin"), client.Description).FileCount);
    }

    [Fact]
    public async Task Text_files_and_documents_are_read_others_are_not()
    {
        Assert.True(SemanticIndex.CanRead("notes.md"));
        Assert.True(SemanticIndex.CanRead("report.pdf"));
        Assert.True(SemanticIndex.CanRead("README"));
        Assert.False(SemanticIndex.CanRead("photo.jpg"));
        var provider = new LocalFileSystemProvider();
        Assert.Equal("Hello cat", await SemanticIndex.ReadTextAsync(provider, Entry("a.txt", "Hello cat"), CancellationToken.None));
        Assert.Null(await SemanticIndex.ReadTextAsync(provider, Entry("b.jpg", "not a picture"), CancellationToken.None));
        Assert.Null(await SemanticIndex.ReadTextAsync(provider, Entry("c.txt", "a\0b"), CancellationToken.None));
    }

    [Fact]
    public async Task The_background_folders_are_listed_newest_first_without_hidden_and_build_folders()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "notes"));
        Directory.CreateDirectory(Path.Combine(_dir, "node_modules", "pkg"));
        Directory.CreateDirectory(Path.Combine(_dir, ".git"));
        var old = Entry(Path.Combine("notes", "old.txt"), "cat", new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var recent = Entry("recent.md", "invoice", new DateTime(2026, 12, 4, 0, 0, 0, DateTimeKind.Utc));
        Entry(Path.Combine("node_modules", "pkg", "readme.md"), "package");
        Entry(Path.Combine(".git", "config.txt"), "git");
        Entry("photo.jpg", "jpg");
        Entry("README", "no extension");
        Entry("empty.txt", "");

        var files = SemanticIndexer.ListFiles([_dir], null, CancellationToken.None);
        Assert.Equal(["recent.md", "old.txt"], files.Select(f => f.Name));
        Assert.True(SemanticIndexer.IsUnder(old.Path.Path, [_dir]));
        Assert.True(SemanticIndexer.IsUnder(_dir, [_dir + Path.DirectorySeparatorChar]));
        Assert.False(SemanticIndexer.IsUnder(_dir + "-other" + Path.DirectorySeparatorChar + "a.txt", [_dir]));
        Assert.Equal(SemanticIndexer.DefaultRoots(), SemanticIndexer.Roots(" "));
        Assert.Equal([Path.GetFullPath(_dir)], SemanticIndexer.Roots(_dir + " ; "));

        // the index answers by path without reading, and forgets what is gone
        var client = new FakeEmbeddings();
        var index = new SemanticIndex(client.Description);
        Assert.Equal(2, await index.AddAsync(files, client, Read, null, CancellationToken.None));
        Assert.False(index.NeedsReading(recent));
        Assert.True(index.NeedsReading(recent with { Size = 99 }));
        client.Embedded.Clear();
        var hits = await index.SearchIndexedAsync("cat", client, _ => true, 10, CancellationToken.None);
        Assert.Equal(["old.txt", "recent.md"], hits.Select(h => h.Entry.Name));
        Assert.Equal(old.Path, hits[0].Entry.Path);
        Assert.Equal(old.Size, hits[0].Entry.Size);
        Assert.Equal(["cat"], client.Embedded);
        Assert.Single(await index.SearchIndexedAsync("cat", client, e => e.Name == "recent.md", 10, CancellationToken.None));
        Assert.Single(await index.SearchIndexedAsync("cat", client, _ => true, 1, CancellationToken.None));
        Assert.Equal(1, index.Forget(p => p.Name == "old.txt"));
        Assert.Equal(1, index.FileCount);
    }

    [Fact]
    public void The_form_criteria_choose_the_files_of_the_index_without_reading()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "a", "b"));
        Directory.CreateDirectory(Path.Combine(_dir, "obj"));
        var top = Entry("top.txt", new string('x', 100), new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc));
        var deep = Entry(Path.Combine("a", "b", "deep.txt"), "x", new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc));
        var old = Entry("old.md", "x", new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var built = Entry(Path.Combine("obj", "out.txt"), "x");
        var registry = new ProviderRegistry([new LocalFileSystemProvider()]);
        bool Matches(SearchOptions o, VfsEntry e) => new FileSearcher(registry, o).MatchesWithoutReading(e);
        SearchOptions Options() => new() { SearchIn = _dir };

        Assert.True(Matches(Options(), deep));
        Assert.False(Matches(Options(), deep with { Path = VfsPath.Local(Path.GetTempPath() + "elsewhere.txt") }));
        var shallow = Options();
        shallow.MaxDepth = 1;
        Assert.True(Matches(shallow, top));
        Assert.False(Matches(shallow, deep));
        var big = Options();
        big.MinSize = 50;
        Assert.True(Matches(big, top));
        Assert.False(Matches(big, deep));
        var recent = Options();
        recent.ModifiedAfter = new DateTime(2026, 1, 1);
        Assert.False(Matches(recent, old));
        Assert.True(Matches(recent, top));
        var mask = Options();
        mask.NameMask = "*.txt | obj\\";
        Assert.True(Matches(mask, top));
        Assert.False(Matches(mask, old));
        Assert.False(Matches(mask, built));
        var regex = Options();
        regex.NameMask = "^d.*";
        regex.NameIsRegex = true;
        Assert.True(Matches(regex, deep));
        Assert.False(Matches(regex, top));
        var text = Options();
        text.ContainingText = "x";
        Assert.False(Matches(text, top)); // contents need the files
    }

    [Fact]
    public async Task Ollama_gets_its_embed_request_and_its_vectors_are_read()
    {
        var server = new FakeServer(HttpStatusCode.OK, """{ "model": "nomic-embed-text", "embeddings": [[0.1, 0.2], [0.3, 0.4]] }""");
        var client = new EmbeddingClient(AiEmbeddingService.Ollama, "http://localhost:11434/", null, "nomic-embed-text", new HttpClient(server));
        Assert.True(client.IsLocal);
        Assert.Equal("Ollama · nomic-embed-text", client.Description);
        var vectors = await client.EmbedAsync(["a", "b"], CancellationToken.None);
        Assert.Equal([0.3f, 0.4f], vectors[1]);
        var (request, body) = Assert.Single(server.Requests);
        Assert.Equal("http://localhost:11434/api/embed", request.RequestUri!.ToString());
        using var json = JsonDocument.Parse(body);
        Assert.Equal("nomic-embed-text", json.RootElement.GetProperty("model").GetString());
        Assert.Equal(2, json.RootElement.GetProperty("input").GetArrayLength());
    }

    [Fact]
    public async Task OpenAI_compatible_vectors_are_put_in_order_with_the_key()
    {
        var server = new FakeServer(HttpStatusCode.OK, """{ "data": [ { "index": 1, "embedding": [2.0] }, { "index": 0, "embedding": [1.0] } ] }""");
        var client = new EmbeddingClient(AiEmbeddingService.OpenAI, "https://api.openai.com/v1", "sk-test", "text-embedding-3-small", new HttpClient(server));
        Assert.False(client.IsLocal);
        var vectors = await client.EmbedAsync(["a", "b"], CancellationToken.None);
        Assert.Equal([1.0f], vectors[0]);
        Assert.Equal([2.0f], vectors[1]);
        var (request, _) = Assert.Single(server.Requests);
        Assert.Equal("https://api.openai.com/v1/embeddings", request.RequestUri!.ToString());
        Assert.Equal("Bearer sk-test", request.Headers.Authorization!.ToString());
        Assert.True(new EmbeddingClient(AiEmbeddingService.Custom, "http://127.0.0.1:9000/v1", null, "m", new HttpClient(server)).IsLocal);
    }

    [Fact]
    public async Task Errors_say_what_to_do()
    {
        var down = new EmbeddingClient(AiEmbeddingService.LmStudio, "http://localhost:1234/v1", null, "nomic", new HttpClient(new FakeServer(HttpStatusCode.OK, "") { Unreachable = true }));
        Assert.Contains("start it", (await Assert.ThrowsAsync<AiException>(() => down.EmbedAsync(["a"], CancellationToken.None))).Message, StringComparison.Ordinal);
        var missing = new EmbeddingClient(AiEmbeddingService.Ollama, "http://localhost:11434", null, "nomic-embed-text", new HttpClient(new FakeServer(HttpStatusCode.NotFound, "{}")));
        Assert.Contains("ollama pull nomic-embed-text", (await Assert.ThrowsAsync<AiException>(() => missing.EmbedAsync(["a"], CancellationToken.None))).Message, StringComparison.Ordinal);
        var refused = new EmbeddingClient(AiEmbeddingService.OpenAI, "https://api.openai.com/v1", "bad", "m", new HttpClient(new FakeServer(HttpStatusCode.Unauthorized, "{}")));
        Assert.Contains("key was refused", (await Assert.ThrowsAsync<AiException>(() => refused.EmbedAsync(["a"], CancellationToken.None))).Message, StringComparison.Ordinal);
        var short_ = new EmbeddingClient(AiEmbeddingService.Ollama, "http://localhost:11434", null, "m", new HttpClient(new FakeServer(HttpStatusCode.OK, """{ "embeddings": [[1.0]] }""")));
        await Assert.ThrowsAsync<AiException>(() => short_.EmbedAsync(["a", "b"], CancellationToken.None));
        var garbage = new EmbeddingClient(AiEmbeddingService.Ollama, "http://localhost:11434", null, "m", new HttpClient(new FakeServer(HttpStatusCode.OK, "not json")));
        await Assert.ThrowsAsync<AiException>(() => garbage.EmbedAsync(["a"], CancellationToken.None));
    }

    /// <summary>Progress reported at once (Progress&lt;T&gt; posts to the thread pool).</summary>
    private sealed class SyncProgress(List<(int, int)> list) : IProgress<(int Done, int Total)>
    {
        public void Report((int Done, int Total) value) => list.Add(value);
    }
}
