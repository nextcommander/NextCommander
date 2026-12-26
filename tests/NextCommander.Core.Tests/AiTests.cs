using NextCommander.Core.Help;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using NextCommander.Core.Ai;
using NextCommander.Core.Rename;
using NextCommander.Core.Vfs;

namespace NextCommander.Core.Tests;

/// <summary>The AI features' core (user's request, 28 November 2026): the Claude and Ollama clients against fake servers, the two tasks.</summary>
public sealed class AiTests
{
    /// <summary>Answers every request with one reply and keeps the requests (with their bodies).</summary>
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

    private static readonly JsonElement s_schema = JsonElement.Parse("""{ "type": "object", "properties": { "a": { "type": "string" } }, "required": ["a"], "additionalProperties": false }""");

    private const string ClaudeReply = """
        { "id": "msg_1", "type": "message", "role": "assistant", "model": "claude-opus-5-5",
          "content": [ { "type": "text", "text": "{\"a\":\"b\"}" } ],
          "stop_reason": "end_turn", "stop_sequence": null,
          "usage": { "input_tokens": 1000, "output_tokens": 200 } }
        """;

    [Fact]
    public async Task Claude_gets_the_model_the_key_low_effort_and_the_schema()
    {
        var server = new FakeServer(HttpStatusCode.OK, ClaudeReply);
        var client = new ClaudeAiClient("sk-ant-test", "claude-opus-5-5", new HttpClient(server));
        Assert.Equal("Claude (Claude Opus 5.5)", client.Description);

        var answer = await client.AskAsync(new AiRequest("instructions", "the user's text", s_schema, 500), CancellationToken.None);
        Assert.Equal("""{"a":"b"}""", answer.Text);
        Assert.Equal((1000L, 200L), (answer.InputTokens, answer.OutputTokens));
        Assert.Equal((4m * 1000 + 20m * 200) / 1_000_000m, answer.CostUsd);

        var (request, body) = Assert.Single(server.Requests);
        Assert.EndsWith("/v1/messages", request.RequestUri!.AbsolutePath, StringComparison.Ordinal);
        Assert.Contains(request.Headers, h => h.Value.Contains("sk-ant-test") || h.Value.Contains("Bearer sk-ant-test"));
        using var json = JsonDocument.Parse(body);
        var root = json.RootElement;
        Assert.Equal("claude-opus-5-5", root.GetProperty("model").GetString());
        Assert.Equal(500, root.GetProperty("max_tokens").GetInt32());
        Assert.Equal("instructions", root.GetProperty("system").GetString());
        Assert.Equal("the user's text", root.GetProperty("messages")[0].GetProperty("content").GetString());
        Assert.Equal("low", root.GetProperty("output_config").GetProperty("effort").GetString());
        Assert.Equal("json_schema", root.GetProperty("output_config").GetProperty("format").GetProperty("type").GetString());
        Assert.Equal("object", root.GetProperty("output_config").GetProperty("format").GetProperty("schema").GetProperty("type").GetString());
    }

    [Fact]
    public async Task Claude_failures_and_refusals_are_messages()
    {
        var refused = ClaudeReply.Replace("\"end_turn\"", "\"refusal\"", StringComparison.Ordinal);
        var client = new ClaudeAiClient("k", "claude-haiku-5-5", new HttpClient(new FakeServer(HttpStatusCode.OK, refused)));
        await Assert.ThrowsAsync<AiException>(() => client.AskAsync(new AiRequest("s", "u"), CancellationToken.None));

        var unauthorized = new FakeServer(HttpStatusCode.Unauthorized, """{ "type": "error", "error": { "type": "authentication_error", "message": "invalid x-api-key" } }""");
        var error = await Assert.ThrowsAsync<AiException>(() => new ClaudeAiClient("bad", "claude-opus-5-5", new HttpClient(unauthorized)).AskAsync(new AiRequest("s", "u"), CancellationToken.None));
        Assert.StartsWith("Claude", error.Message, StringComparison.Ordinal);
    }

    /// <summary>Answers the requests in turn with the given replies (the last one again when they run out).</summary>
    private sealed class SequenceServer(params (HttpStatusCode Status, string Reply)[] replies) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            var (status, reply) = replies[Math.Min(Requests.Count, replies.Length) - 1];
            var response = new HttpResponseMessage(status) { Content = new StringContent(reply, Encoding.UTF8, "application/json") };
            response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromMilliseconds(1));
            return Task.FromResult(response);
        }
    }

    [Fact]
    public async Task Claude_is_asked_again_when_busy_and_sends_the_key_and_version()
    {
        var overloaded = """{ "type": "error", "error": { "type": "overloaded_error", "message": "Overloaded" } }""";
        var server = new SequenceServer(((HttpStatusCode)529, overloaded), (HttpStatusCode.TooManyRequests, overloaded), (HttpStatusCode.OK, ClaudeReply));
        var answer = await new ClaudeAiClient("sk-ant-test", "claude-opus-5-5", new HttpClient(server)).AskAsync(new AiRequest("s", "u"), CancellationToken.None);
        Assert.Equal("""{"a":"b"}""", answer.Text);
        Assert.Equal(3, server.Requests.Count);
        Assert.All(server.Requests, r => Assert.Equal(("sk-ant-test", "2026-10-21"), (r.Headers.GetValues("x-api-key").Single(), r.Headers.GetValues("anthropic-version").Single())));

        var busy = new SequenceServer(((HttpStatusCode)529, overloaded));
        var error = await Assert.ThrowsAsync<AiException>(() => new ClaudeAiClient("k", "claude-opus-5-5", new HttpClient(busy)).AskAsync(new AiRequest("s", "u"), CancellationToken.None));
        Assert.Equal("Claude: 529 Overloaded", error.Message);
        Assert.Equal(3, busy.Requests.Count); // tried twice more, then given up

        var bad = new SequenceServer((HttpStatusCode.BadRequest, """{ "type": "error", "error": { "type": "invalid_request_error", "message": "max_tokens: too large" } }"""));
        error = await Assert.ThrowsAsync<AiException>(() => new ClaudeAiClient("k", "claude-opus-5-5", new HttpClient(bad)).AskAsync(new AiRequest("s", "u"), CancellationToken.None));
        Assert.Equal("Claude: 400 max_tokens: too large", error.Message);
        Assert.Single(bad.Requests); // not tried again
    }

    [Fact]
    public async Task Claudes_models_are_read_page_by_page()
    {
        var server = new SequenceServer(
            (HttpStatusCode.OK, """{ "data": [ { "id": "claude-sonnet-5-5" } ], "has_more": true, "first_id": "claude-sonnet-5-5", "last_id": "claude-sonnet-5-5" }"""),
            (HttpStatusCode.OK, """{ "data": [ { "id": "claude-haiku-5-5" } ], "has_more": false, "first_id": "claude-haiku-5-5", "last_id": "claude-haiku-5-5" }"""));
        Assert.Equal(["claude-haiku-5-5", "claude-sonnet-5-5"], await new ClaudeAiClient("k", "m", new HttpClient(server)).ListModelsAsync(CancellationToken.None));
        Assert.Equal(["?limit=1000", "?limit=1000&after_id=claude-sonnet-5-5"], server.Requests.Select(r => r.RequestUri!.Query));
    }

    [Fact]
    public async Task Ollama_gets_the_chat_with_the_schema_as_its_format()
    {
        var server = new FakeServer(HttpStatusCode.OK, """{ "model": "llama3.2", "message": { "role": "assistant", "content": "hello" }, "done": true, "prompt_eval_count": 42, "eval_count": 7 }""");
        var client = new OllamaAiClient("http://localhost:11434/", "llama3.2", new HttpClient(server));
        var answer = await client.AskAsync(new AiRequest("sys", "usr", s_schema, 300), CancellationToken.None);
        Assert.Equal(("hello", 42L, 7L, (decimal?)null), (answer.Text, answer.InputTokens, answer.OutputTokens, answer.CostUsd));

        var (request, body) = Assert.Single(server.Requests);
        Assert.Equal("http://localhost:11434/api/chat", request.RequestUri!.ToString());
        using var json = JsonDocument.Parse(body);
        var root = json.RootElement;
        Assert.Equal(("llama3.2", false), (root.GetProperty("model").GetString(), root.GetProperty("stream").GetBoolean()));
        Assert.Equal(("system", "sys"), (root.GetProperty("messages")[0].GetProperty("role").GetString(), root.GetProperty("messages")[0].GetProperty("content").GetString()));
        Assert.Equal("usr", root.GetProperty("messages")[1].GetProperty("content").GetString());
        Assert.Equal("object", root.GetProperty("format").GetProperty("type").GetString());
        Assert.Equal(300, root.GetProperty("options").GetProperty("num_predict").GetInt32());
    }

    [Fact]
    public async Task A_picture_goes_before_the_text_to_Claude_and_as_images_to_Ollama()
    {
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 1, 2, 3];
        var request = AiTasks.DescribePicture("scan.png", 800, 600, png, "image/png", null, "Turkish");
        Assert.Same(png, request.Image);
        Assert.Contains("Picture: scan.png (800 × 600", request.User, StringComparison.Ordinal);
        Assert.Contains("Text:", request.System, StringComparison.Ordinal);
        Assert.Contains("question", AiTasks.DescribePicture("a.png", 1, 1, png, "image/png", "How many people?", "English").System, StringComparison.Ordinal);

        var claude = new FakeServer(HttpStatusCode.OK, ClaudeReply);
        await new ClaudeAiClient("k", "claude-opus-5-5", new HttpClient(claude)).AskAsync(request, CancellationToken.None);
        using (var json = JsonDocument.Parse(claude.Requests.Single().Body))
        {
            var content = json.RootElement.GetProperty("messages")[0].GetProperty("content");
            Assert.Equal(("image", "base64", "image/png", Convert.ToBase64String(png)),
                (content[0].GetProperty("type").GetString(), content[0].GetProperty("source").GetProperty("type").GetString(),
                 content[0].GetProperty("source").GetProperty("media_type").GetString(), content[0].GetProperty("source").GetProperty("data").GetString()));
            Assert.Equal(("text", request.User), (content[1].GetProperty("type").GetString(), content[1].GetProperty("text").GetString()));
        }

        var ollama = new FakeServer(HttpStatusCode.OK, """{ "message": { "content": "a scan" } }""");
        await new OllamaAiClient("http://h", "llava", new HttpClient(ollama)).AskAsync(request, CancellationToken.None);
        using (var json = JsonDocument.Parse(ollama.Requests.Single().Body))
        {
            Assert.Equal(Convert.ToBase64String(png), json.RootElement.GetProperty("messages")[1].GetProperty("images")[0].GetString());
        }
    }

    [Fact]
    public void A_files_text_is_cut_at_a_whole_line_and_says_so()
    {
        var text = string.Join('\n', Enumerable.Range(1, 9000).Select(i => $"line {i} of the contract"));
        var summary = AiTasks.Summarize("contract.pdf", text, "Turkish");
        Assert.StartsWith("File: contract.pdf\n(only the first ", summary.User, StringComparison.Ordinal);
        Assert.True(summary.User.Length < AiTasks.FileTextChars + 200);
        Assert.EndsWith("of the contract", summary.User, StringComparison.Ordinal);
        Assert.Contains("Turkish", summary.System, StringComparison.Ordinal);
        Assert.True(AiTasks.Translate("a.txt", text, "German").User.Length < AiTasks.TranslateChars + 200);
        var ask = AiTasks.AskAboutFile("notes.txt", "The meeting is on Friday.", " When is the meeting? ", "English");
        Assert.Equal("Question: When is the meeting?\n\nFile: notes.txt\n\nThe meeting is on Friday.", ask.User);
        Assert.Null(ask.Image);
    }

    [Fact]
    public async Task Ollama_failures_say_what_to_do()
    {
        var down = await Assert.ThrowsAsync<AiException>(() => new OllamaAiClient("http://localhost:11434", "m", new HttpClient(new FakeServer(HttpStatusCode.OK, "") { Unreachable = true }))
            .AskAsync(new AiRequest("s", "u"), CancellationToken.None));
        Assert.Contains("ollama serve", down.Message, StringComparison.Ordinal);
        var missing = await Assert.ThrowsAsync<AiException>(() => new OllamaAiClient("http://h", "nope", new HttpClient(new FakeServer(HttpStatusCode.NotFound, """{ "error": "model 'nope' not found" }""")))
            .AskAsync(new AiRequest("s", "u"), CancellationToken.None));
        Assert.Contains("model 'nope' not found", missing.Message, StringComparison.Ordinal);
        await Assert.ThrowsAsync<AiException>(() => new OllamaAiClient("http://h", " ", new HttpClient(new FakeServer(HttpStatusCode.OK, "{}"))).AskAsync(new AiRequest("s", "u"), CancellationToken.None));
    }

    [Fact]
    public void Prices_and_the_usage_line()
    {
        Assert.Equal(0.0005m, AiModels.Cost("claude-haiku-5-5", 1000, 800));
        Assert.Null(AiModels.Cost("llama3.2", 1000, 800));
        Assert.Contains("Claude Opus 5.5", new AiAnswer("x", "Claude Opus 5.5", 1234, 310, 0.011m).UsageText, StringComparison.Ordinal);
        Assert.Contains("$0.011", new AiAnswer("x", "m", 1, 1, 0.011m).UsageText, StringComparison.Ordinal);
        Assert.Equal(("Turkish", "English", "German"), (AiTasks.LanguageName("tr"), AiTasks.LanguageName("en"), AiTasks.LanguageName("de")));
    }

    private static VfsEntry File(string name) => new() { Name = name, Path = VfsPath.Local(Path.Combine(Path.GetTempPath(), name)), LastWriteTime = new DateTime(2026, 11, 28, 15, 30, 12) };

    [Fact]
    public void A_rename_rule_sends_the_description_and_the_first_names()
    {
        var entries = Enumerable.Range(1, 30).Select(i => File($"photo {i}.JPG")).ToList();
        var request = AiTasks.RenameRule(" date first, spaces to underscores ", entries);
        Assert.StartsWith("Rule: date first, spaces to underscores", request.User, StringComparison.Ordinal);
        Assert.Contains("photo 20.JPG | 2026-11-28 15:30:12", request.User, StringComparison.Ordinal);
        Assert.DoesNotContain("photo 21.JPG", request.User, StringComparison.Ordinal);
        Assert.Contains("(20 of 30", request.User, StringComparison.Ordinal);
        Assert.NotNull(request.Schema);
        Assert.Contains("[YMD]", request.System, StringComparison.Ordinal);
    }

    [Fact]
    public void A_rename_answer_becomes_the_options()
    {
        var options = AiTasks.ReadRenameOptions("""
            { "nameMask": "[YMD]_[N]_[C]", "extensionMask": "[E]", "search": " ", "replace": "_", "searchIsRegex": false,
              "searchCaseSensitive": false, "replaceFirstOnly": false, "searchIncludesExtension": false, "case": "Lower",
              "counterStart": 1, "counterStep": 1, "counterDigits": 1 }
            """);
        Assert.Equal(("[YMD]_[N]_[C]", " ", "_", CaseMode.Lower, 1), (options.NameMask, options.Search, options.Replace, options.Case, options.CounterDigits));
        Assert.Equal("20261128_photo_1_1.jpg", MultiRename.NewName(File("photo 1.JPG"), options, 1, null));

        Assert.Throws<AiException>(() => AiTasks.ReadRenameOptions("not json"));
        Assert.Throws<AiException>(() => AiTasks.ReadRenameOptions("""{ "nameMask": "[N]", "search": "(", "searchIsRegex": true }"""));
        var empty = AiTasks.ReadRenameOptions("""{ "nameMask": "", "search": "", "counterStep": 0, "counterDigits": 99 }""");
        Assert.Equal(("[N]", (string?)null, 1L, 12), (empty.NameMask, empty.Search, empty.CounterStep, empty.CounterDigits));
    }

    [Fact]
    public void An_explanation_sends_the_causes_and_the_end_of_the_log()
    {
        var log = string.Join('\n', Enumerable.Range(1, 2000).Select(i => $"2026-11-28 10:00:00 INFO line {i}"));
        var request = AiTasks.ExplainConnectionError("Sftp", "deploy@web.example.com:22", "Login failed\n← Permission denied (publickey)", log, "Turkish");
        Assert.Contains("Connection type: Sftp", request.User, StringComparison.Ordinal);
        Assert.Contains("deploy@web.example.com:22", request.User, StringComparison.Ordinal);
        Assert.Contains("Permission denied (publickey)", request.User, StringComparison.Ordinal);
        Assert.Contains("line 2000", request.User, StringComparison.Ordinal);
        Assert.DoesNotContain("INFO line 1\n", request.User, StringComparison.Ordinal);
        var logPart = request.User[(request.User.IndexOf("log:", StringComparison.Ordinal) + 4)..].TrimStart();
        Assert.StartsWith("2026-11-28", logPart, StringComparison.Ordinal); // from a whole line on
        Assert.True(logPart.Length <= AiTasks.ExplainLogChars);
        Assert.Contains("Answer in Turkish", request.System, StringComparison.Ordinal);
        Assert.Null(request.Schema);
    }

    [Fact]
    public void A_search_in_words_sends_only_the_description_and_today()
    {
        var request = AiTasks.SearchRule(" PDFs over 100 MB changed in the last 7 days ", new DateTime(2026, 11, 29, 10, 0, 0));
        Assert.Equal("Search: PDFs over 100 MB changed in the last 7 days\nToday: 2026-11-29 (Sunday)", request.User);
        Assert.NotNull(request.Schema);
    }

    [Fact]
    public void A_search_answer_fills_the_criteria_and_keeps_the_rest()
    {
        var current = new Search.SearchOptions { SearchIn = @"C:\Work", UseIndex = true, ContainingText = "old", MinSize = 5 };
        var options = AiTasks.ReadSearchOptions("""
            { "nameMask": "*.pdf", "nameIsRegex": false, "kind": "Files", "containingText": "", "caseSensitive": false,
              "wholeWords": false, "contentIsRegex": false, "notContaining": true, "minSizeBytes": 104857600, "maxSizeBytes": 0,
              "modifiedAfter": "2026-11-22", "modifiedBefore": "", "maxDepth": -1, "hidden": "No", "readOnly": "Any", "duplicates": "None" }
            """, current);
        Assert.Equal(("*.pdf", Search.SearchItemKind.Files, (string?)null, false), (options.NameMask, options.Kind, options.ContainingText, options.NotContaining));
        Assert.Equal((104857600L, (long?)null, new DateTime(2026, 11, 22), (DateTime?)null), (options.MinSize, options.MaxSize, options.ModifiedAfter, options.ModifiedBefore));
        Assert.Equal((Search.TriState.No, -1), (options.Hidden, options.MaxDepth));
        Assert.Equal((@"C:\Work", true), (options.SearchIn, options.UseIndex)); // what the description does not touch stays
        Assert.Equal("old", current.ContainingText); // the current options are not changed

        Assert.Throws<AiException>(() => AiTasks.ReadSearchOptions("""{ "nameMask": "(", "nameIsRegex": true }""", current));
        Assert.Throws<AiException>(() => AiTasks.ReadSearchOptions("""{ "modifiedAfter": "last week" }""", current));
        Assert.Throws<AiException>(() => AiTasks.ReadSearchOptions("[]", current));
    }

    [Fact]
    public void Translations_are_asked_with_examples_and_kept_only_when_they_keep_the_holes()
    {
        (string, string)[] texts = [("Common.Copied", "Copied {0} files"), ("Menu.Files", "_Files"), ("Common.Close", "Close"), ("Common.Size", "Size: {0:N0}")];
        var request = AiTasks.SuggestTranslations("Italian (Italiano)", "it", texts, [("Copy", "Copia")]);
        Assert.Contains("Copy → Copia", request.User, StringComparison.Ordinal);
        Assert.Contains("\"key\": \"Menu.Files\"", request.User, StringComparison.Ordinal);
        Assert.Contains("Italian (Italiano)", request.System, StringComparison.Ordinal);
        Assert.Contains("{0}", request.System, StringComparison.Ordinal);

        var read = AiTasks.ReadTranslations("""
            { "translations": [
              { "key": "Common.Copied", "text": "Copiati {0} file" },
              { "key": "Menu.Files", "text": "File" },
              { "key": "Common.Close", "text": "Chiudi" },
              { "key": "Common.Size", "text": "Dimensione" },
              { "key": "Common.NotAsked", "text": "x" } ] }
            """, texts);
        Assert.Equal(new Dictionary<string, string> { ["Common.Copied"] = "Copiati {0} file", ["Common.Close"] = "Chiudi" }, read);
    }

    [Fact]
    public void Differences_are_sent_as_a_patch_cut_at_a_whole_line()
    {
        var patch = "--- a/x.txt\n+++ b/x.txt\n" + string.Join('\n', Enumerable.Range(1, 3000).Select(i => $"+line {i}")) + "\n";
        var request = AiTasks.ExplainDifferences("/l/x.txt", "/r/x.txt", patch, "German");
        Assert.Contains("Left (old): /l/x.txt", request.User, StringComparison.Ordinal);
        Assert.Contains("the rest of the differences is left out", request.User, StringComparison.Ordinal);
        Assert.True(request.User.Length < AiTasks.ExplainDiffChars + 400);
        Assert.Contains("Answer in German", request.System, StringComparison.Ordinal);
        Assert.DoesNotContain("the rest", AiTasks.ExplainDifferences("a", "b", "--- a\n+++ b\n+x\n", "English").User, StringComparison.Ordinal);
    }

    [Fact]
    public void Cleanup_folders_are_asked_with_sizes_and_only_the_outer_asked_ones_kept()
    {
        CleanupFolder[] folders =
        [
            new("app/node_modules", 900L << 20, 41_000, new DateTime(2026, 11, 1)),
            new("app/node_modules/react", 2L << 20, 120, new DateTime(2026, 11, 1)),
            new("app/bin", 80L << 20, 300, new DateTime(2026, 11, 20)),
            new("Photos", 4L << 30, 9_000, new DateTime(2026, 10, 1)),
        ];
        var request = AiTasks.FindCleanupFolders(folders, "Turkish");
        Assert.Contains("app/node_modules | 900.0 MB | 41,000 | 2026-11-01", request.User, StringComparison.Ordinal);
        Assert.Contains("Photos | 4.0 GB", request.User, StringComparison.Ordinal);
        Assert.Contains("in Turkish", request.System, StringComparison.Ordinal);
        Assert.NotNull(request.Schema);

        var found = AiTasks.ReadCleanupFindings("""
            { "findings": [
              { "path": "app/node_modules", "kind": "Packages", "reason": "npm paketleri" },
              { "path": "app/node_modules/react", "kind": "Packages", "reason": "inside" },
              { "path": "app/bin", "kind": "Build", "reason": "derleme çıktısı" },
              { "path": "app/bin", "kind": "Build", "reason": "twice" },
              { "path": "C:/Windows", "kind": "Temp", "reason": "not asked" },
              { "path": "Photos", "kind": "Precious", "reason": "unknown kind" } ] }
            """, folders);
        Assert.Equal([("app/node_modules", "Packages"), ("app/bin", "Build")], found.Select(f => (f.Path, f.Kind)));
        Assert.Equal("derleme çıktısı", found[1].Reason);
        Assert.Throws<AiException>(() => AiTasks.ReadCleanupFindings("""{ "other": 1 }""", folders));
    }

    private static Compare.SyncItem Item(string path, Compare.SyncAction action, Compare.SyncStatus status, (long Size, int Day)? left, (long Size, int Day)? right)
    {
        VfsEntry? Entry((long Size, int Day)? side) => side is { } s
            ? new VfsEntry { Name = Path.GetFileName(path), Path = VfsPath.Local(Path.Combine(Path.GetTempPath(), path)), Size = s.Size, LastWriteTime = new DateTime(2026, 11, s.Day, 12, 0, 0) }
            : null;
        return new Compare.SyncItem { RelativePath = path, Left = Entry(left), Right = Entry(right), Status = status, Action = action };
    }

    [Fact]
    public void The_risks_of_a_sync_plan_are_counted_here_and_sent_with_examples()
    {
        Compare.SyncItem[] work =
        [
            Item("old/a.txt", Compare.SyncAction.DeleteRight, Compare.SyncStatus.RightOnly, null, (1000, 3)),
            Item("old/b.txt", Compare.SyncAction.DeleteRight, Compare.SyncStatus.RightOnly, null, (2000, 3)),
            Item("report.docx", Compare.SyncAction.CopyToRight, Compare.SyncStatus.RightNewer, (5000, 1), (6000, 20)), // an older one replaces a newer one
            Item("data.db", Compare.SyncAction.CopyToRight, Compare.SyncStatus.LeftNewer, (100, 25), (90_000, 20)), // much smaller
            Item("new.txt", Compare.SyncAction.CopyToRight, Compare.SyncStatus.LeftOnly, (10, 25), null), // no risk
        ];
        var request = AiTasks.SyncRisks(work, toTrash: false, "Turkish")!;
        Assert.Contains("Operations in the plan: 5 (copies to the right: 3, copies to the left: 0, deletions: 2)", request.User, StringComparison.Ordinal);
        Assert.Contains("Files deleted for good (not to the Recycle Bin): 2 (2.9 KB)", request.User, StringComparison.Ordinal);
        Assert.Contains("- right: old/a.txt (1000 B, 2026-11-03 12:00)", request.User, StringComparison.Ordinal);
        Assert.Contains("Files replaced by an older one: 1", request.User, StringComparison.Ordinal);
        Assert.Contains("report.docx (copied: 4.9 KB, 2026-11-01 12:00; replaced: 5.9 KB, 2026-11-20 12:00)", request.User, StringComparison.Ordinal);
        Assert.Contains("Files replaced by one less than half their size: 1", request.User, StringComparison.Ordinal);
        Assert.DoesNotContain("new.txt", request.User, StringComparison.Ordinal);
        Assert.DoesNotContain(Path.GetTempPath(), request.User, StringComparison.OrdinalIgnoreCase); // relative paths only
        Assert.Contains("in Turkish", request.System, StringComparison.Ordinal);

        Assert.Contains("(to the Recycle Bin / trash)", AiTasks.SyncRisks(work, toTrash: true, "English")!.User, StringComparison.Ordinal);
        Assert.Null(AiTasks.SyncRisks([work[4]], toTrash: false, "English")); // nothing can lose data
    }

    [Fact]
    public void A_command_is_asked_with_the_shell_the_system_and_for_the_command_line_the_programs_commands()
    {
        var line = AiTasks.SuggestCommand(" list the largest files ", CommandTarget.CommandLine, "cmd.exe", "Windows 11",
            [("nc_SortBySize", "Sort by size"), ("nc_Copy", "Copy files")], "Turkish");
        Assert.StartsWith("Wanted: list the largest files", line.User, StringComparison.Ordinal);
        Assert.Contains("nc_Copy: Copy files", line.User, StringComparison.Ordinal);
        Assert.Contains("cmd.exe", line.System, StringComparison.Ordinal);
        Assert.Contains("Windows 11", line.System, StringComparison.Ordinal);
        Assert.Contains("in Turkish", line.System, StringComparison.Ordinal);
        Assert.NotNull(line.Schema);

        var terminal = AiTasks.SuggestCommand("disk usage", CommandTarget.Terminal, "bash", "Linux", [("nc_Copy", "Copy files")], "English");
        Assert.DoesNotContain("nc_Copy", terminal.User, StringComparison.Ordinal); // a terminal gets only shell commands
        Assert.Contains("running bash", terminal.System, StringComparison.Ordinal);
        Assert.Contains(OperatingSystem.IsWindows() ? "Windows" : OperatingSystem.IsMacOS() ? "macOS" : "Linux", AiTasks.OperatingSystemName(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_suggested_command_is_checked_before_it_is_offered()
    {
        static bool Known(string name) => name is "nc_SelectAll" or "nc_Copy";
        var chain = AiTasks.ReadCommandSuggestion("""{ "kind": "commands", "command": "nc_SelectAll, nc_Copy", "explanation": "selects and copies" }""",
            CommandTarget.CommandLine, Known, " & ");
        Assert.Equal((true, "nc_SelectAll, nc_Copy", "selects and copies"), (chain.IsProgramCommands, chain.Command, chain.Explanation));
        var error = Assert.Throws<AiException>(() => AiTasks.ReadCommandSuggestion("""{ "kind": "commands", "command": "nc_SelectAll, nc_Teleport", "explanation": "" }""",
            CommandTarget.CommandLine, Known, " & "));
        Assert.Contains("nc_Teleport", error.Message, StringComparison.Ordinal);
        Assert.Throws<AiException>(() => AiTasks.ReadCommandSuggestion("""{ "kind": "shell", "command": " ", "explanation": "" }""", CommandTarget.CommandLine, Known, " & "));

        var lines = """{ "kind": "shell", "command": "cd build\ndir /s", "explanation": "x" }""";
        Assert.Equal("cd build & dir /s", AiTasks.ReadCommandSuggestion(lines, CommandTarget.CommandLine, Known, " & ").Command); // one line
        Assert.Equal("cd build\ndir /s", AiTasks.ReadCommandSuggestion(lines, CommandTarget.Terminal, Known, "\n").Command);
        var notInTerminal = AiTasks.ReadCommandSuggestion("""{ "kind": "commands", "command": "nc_Copy", "explanation": "" }""", CommandTarget.Terminal, Known, "\n");
        Assert.False(notInTerminal.IsProgramCommands);
    }

    [Fact]
    public void A_terminals_output_is_sent_from_a_whole_line()
    {
        var output = string.Join('\n', Enumerable.Range(1, 1000).Select(i => $"output line {i}")) + "\nbash: foo: command not found\n";
        var request = AiTasks.ExplainTerminalOutput("bash", "Linux", output, "German");
        var tail = request.User["The end of the terminal's output:\n".Length..];
        Assert.StartsWith("output line", tail, StringComparison.Ordinal);
        Assert.EndsWith("bash: foo: command not found", tail, StringComparison.Ordinal);
        Assert.True(tail.Length <= AiTasks.ExplainOutputChars);
        Assert.Contains("Answer in German", request.System, StringComparison.Ordinal);
    }

    private static VfsEntry Entry(string name, long size, DateTime time, bool folder = false) =>
        new() { Name = name, Path = VfsPath.Local(Path.Combine(Path.GetTempPath(), name)), Size = size, LastWriteTime = time, IsDirectory = folder };

    [Fact]
    public void The_assistant_gets_the_panels_and_the_names_but_no_contents()
    {
        var now = new DateTime(2026, 11, 29, 12, 0, 0);
        var entries = Enumerable.Range(1, 320).Select(i => Entry($"file{i}.txt", i * 1000, now.AddDays(-i))).Prepend(Entry("src", 0, now, folder: true)).ToList();
        var request = AiTasks.Assistant(" select old installers ", new AssistantContext(@"D:\Programs", @"C:\Temp", "right", 2, entries, now), "Turkish");
        Assert.StartsWith("Request: select old installers\nToday: 2026-11-29\nActive panel (right): D:\\Programs, 2 selected\nOther panel: C:\\Temp", request.User.ReplaceLineEndings("\n"), StringComparison.Ordinal);
        Assert.Contains("the first 300 of 321", request.User, StringComparison.Ordinal);
        Assert.Contains("src/ | folder | 2026-11-29", request.User, StringComparison.Ordinal);
        Assert.Contains("file1.txt | 1000 B | 2026-11-28", request.User, StringComparison.Ordinal);
        Assert.DoesNotContain("file300.txt", request.User, StringComparison.Ordinal);
        Assert.Contains("Turkish", request.System, StringComparison.Ordinal);
        Assert.NotNull(request.Schema);
    }

    [Fact]
    public void An_assistant_answer_becomes_a_plan()
    {
        var plan = AiTasks.ReadAssistantPlan("""
            { "intent": "move", "reply": "Moving the old installers.", "useSelection": false, "source": "", "destination": "D:\\Archive",
              "extensions": [".EXE", "msi", "exe"], "kindName": "Installers", "nameContains": "", "minSizeBytes": 0, "maxSizeBytes": 0,
              "olderThanDays": 365, "newerThanDays": 0, "beforeYear": 0, "inYear": 0, "sortBy": "none", "view": "none", "name": "",
              "renameKind": "none", "renameFind": "", "renameReplace": "" }
            """);
        Assert.Equal((AssistantIntent.Move, "Moving the old installers.", (string?)null, "D:\\Archive"), (plan.Intent, plan.Reply, plan.Source, plan.Destination));
        Assert.Equal(["exe", "msi"], plan.Criteria.Groups[0].Extensions);
        Assert.Equal(("Installers", 365), (plan.Criteria.Groups[0].KindName, plan.Criteria.Groups[0].OlderThanDays));
        Assert.Null(plan.Criteria.Groups[0].MinSize);
        Assert.True(plan.ChangesFiles && plan.IsRisky);
        Assert.Equal(AssistantIntent.Unknown, AiTasks.ReadAssistantPlan("""{ "intent": "teleport" }""").Intent);
        Assert.Throws<AiException>(() => AiTasks.ReadAssistantPlan("no plan"));
        var rename = AiTasks.ReadAssistantPlan("""{ "intent": "rename", "useSelection": true, "renameKind": "replace", "renameFind": " ", "renameReplace": "-" }""");
        Assert.Equal((AssistantRename.Replace, " ", "-", true), (rename.Rename, rename.RenameFind, rename.RenameReplace, rename.UseSelection));
        Assert.False(rename.IsRisky);
    }

    [Fact]
    public void File_criteria_match_describe_and_drop_conditions()
    {
        var now = new DateTime(2026, 11, 29);
        var criteria = new FileCriteria { Extensions = ["exe", "msi"], KindName = "Installers", MinSize = 1 << 20, OlderThanDays = 365 };
        Assert.True(criteria.Matches(Entry("setup.EXE", 5 << 20, now.AddDays(-400)), now));
        Assert.False(criteria.Matches(Entry("setup.exe", 5 << 20, now.AddDays(-100)), now)); // too new
        Assert.False(criteria.Matches(Entry("setup.exe", 1000, now.AddDays(-400)), now)); // too small
        Assert.False(criteria.Matches(Entry("photo.jpg", 5 << 20, now.AddDays(-400)), now));
        Assert.False(criteria.Matches(Entry("tools", 0, now.AddDays(-400), folder: true), now)); // folders only by name
        Assert.True(new FileCriteria { NameContains = "VMware" }.Matches(Entry("vmware tools", 0, now, folder: true), now));
        Assert.Equal(["Type: Installers", "Larger than 1 MB", "Older than 1 year"], criteria.Describe(b => b == 1 << 20 ? "1 MB" : b.ToString(CultureInfo.InvariantCulture)).Select(d => d.Text));
        var wider = criteria.Without("older");
        Assert.True(wider.Matches(Entry("setup.exe", 5 << 20, now.AddDays(-100)), now));
        Assert.True(new FileCriteria().IsEmpty);
        Assert.Equal("Older than 2 months", new FileCriteria { OlderThanDays = 60 }.Describe(b => "").Single().Text);
    }

    /// <summary>"The biggest file" and "that file" (5 December 2026): a pick and exact names; the selection is not meant then.</summary>
    [Fact]
    public void The_largest_newest_and_named_files_are_picked()
    {
        var now = new DateTime(2026, 12, 5);
        VfsEntry[] entries =
        [
            Entry("app.dmg", 346 << 20, now.AddDays(-2)),
            Entry("windows.iso", 1L << 33, now.AddDays(-20)),
            Entry("notes.txt", 10, now.AddDays(-1)),
            Entry("huge folder", 0, now, folder: true),
        ];
        Assert.Equal(["windows.iso"], new FileCriteria { Pick = FilePick.Largest }.Apply(entries, now).Select(e => e.Name));
        Assert.Equal(["windows.iso", "app.dmg"], new FileCriteria { Pick = FilePick.Largest, PickCount = 2 }.Apply(entries, now).Select(e => e.Name));
        Assert.Equal(["notes.txt"], new FileCriteria { Pick = FilePick.Newest }.Apply(entries, now).Select(e => e.Name));
        Assert.Equal(["app.dmg"], new FileCriteria { Pick = FilePick.Largest, Extensions = ["dmg"] }.Apply(entries, now).Select(e => e.Name));
        Assert.Equal(["windows.iso"], new FileCriteria { Names = ["WINDOWS.iso"] }.Apply(entries, now).Select(e => e.Name));
        Assert.Equal(["huge folder"], new FileCriteria { Names = ["huge folder"] }.Apply(entries, now).Select(e => e.Name));
        Assert.False(new FileCriteria { Pick = FilePick.Oldest }.IsEmpty);
        Assert.Equal("The 2 largest", new FileCriteria { Pick = FilePick.Largest, PickCount = 2 }.Describe(b => "").Single().Text);
        Assert.True(new FileCriteria { Names = ["a"] }.Without("names").IsEmpty);

        var plan = AiTasks.ReadAssistantPlan("""
            { "intent": "copy", "reply": "ok", "useSelection": true, "names": [], "pick": "largest", "pickCount": 0, "destination": "other" }
            """);
        Assert.Equal((FilePick.Largest, 1, false), (plan.Criteria.Groups[0].Pick, plan.Criteria.Groups[0].PickCount, plan.UseSelection));
        var named = AiTasks.ReadAssistantPlan("""{ "intent": "copy", "names": [" windows.iso ", ""], "pick": "none", "destination": "same" }""");
        Assert.Equal(["windows.iso"], named.Criteria.Groups[0].Names);
        Assert.Equal((FilePick.None, "same"), (named.Criteria.Groups[0].Pick, named.Destination));

        var request = AiTasks.Assistant("copy it", new AssistantContext("/d", "/e", "left", 0, entries, now,
            ["User: which is the biggest?", "Assistant: windows.iso at 8 GB."]), "Turkish");
        Assert.Contains("Earlier in this conversation:\nUser: which is the biggest?\nAssistant: windows.iso at 8 GB.\n\nRequest: copy it", request.User.ReplaceLineEndings("\n"), StringComparison.Ordinal);
    }

    /// <summary>
    /// "The pdf files created in the last 3 days and the dmg files over 15 MB" (5 December 2026): two groups, either of
    /// which a file meets; the age by the creation time where the request says created.
    /// </summary>
    [Fact]
    public void Groups_of_conditions_take_the_files_of_any_group()
    {
        var now = new DateTime(2026, 12, 5);
        VfsEntry Made(string name, long size, int createdDaysAgo, int changedDaysAgo) =>
            Entry(name, size, now.AddDays(-changedDaysAgo)) with { CreationTime = now.AddDays(-createdDaysAgo) };
        VfsEntry[] entries =
        [
            Made("new.pdf", 100, createdDaysAgo: 1, changedDaysAgo: 1),
            Made("copied.pdf", 100, createdDaysAgo: 1, changedDaysAgo: 40), // copied here yesterday, written long ago
            Made("old.pdf", 100, createdDaysAgo: 30, changedDaysAgo: 2), // made long ago, changed lately
            Made("big.dmg", 20 << 20, createdDaysAgo: 90, changedDaysAgo: 90),
            Made("small.dmg", 1 << 20, createdDaysAgo: 1, changedDaysAgo: 1),
            Made("notes.txt", 100, createdDaysAgo: 1, changedDaysAgo: 1),
        ];
        var plan = AiTasks.ReadAssistantPlan("""
            { "intent": "select", "reply": "ok", "useSelection": false, "source": "", "destination": "",
              "groups": [
                { "names": [], "pick": "none", "pickCount": 0, "dateField": "created", "extensions": ["pdf"], "kindName": "", "nameContains": "",
                  "minSizeBytes": 0, "maxSizeBytes": 0, "olderThanDays": 0, "newerThanDays": 3, "beforeYear": 0, "inYear": 0 },
                { "names": [], "pick": "none", "pickCount": 0, "dateField": "modified", "extensions": ["dmg"], "kindName": "", "nameContains": "",
                  "minSizeBytes": 15728640, "maxSizeBytes": 0, "olderThanDays": 0, "newerThanDays": 0, "beforeYear": 0, "inYear": 0 } ],
              "sortBy": "none", "view": "none", "name": "", "renameKind": "none", "renameFind": "", "renameReplace": "" }
            """);
        Assert.Equal(2, plan.Criteria.Groups.Count);
        Assert.Equal(["new.pdf", "copied.pdf", "big.dmg"], plan.Criteria.Apply(entries, now).Select(e => e.Name));
        Assert.True(plan.Criteria.UsesCreationTime);

        // the chips: one list per group; a × takes a condition of its own group only
        var described = plan.Criteria.Describe(b => b == 15 << 20 ? "15 MB" : "?");
        Assert.Equal(["Type: pdf", "Last 3 days", "By creation date"], described[0].Select(d => d.Text));
        Assert.Equal(["Type: dmg", "Larger than 15 MB"], described[1].Select(d => d.Text));
        var byChange = plan.Criteria.Without(described[0].Single(d => d.Text == "By creation date").Key);
        Assert.Equal(["new.pdf", "old.pdf", "big.dmg"], byChange.Apply(entries, now).Select(e => e.Name));
        var anySize = plan.Criteria.Without("1:min");
        Assert.Equal(["new.pdf", "copied.pdf", "big.dmg", "small.dmg"], anySize.Apply(entries, now).Select(e => e.Name));
        Assert.Single(plan.Criteria.Without("1:ext").Without("1:min").Groups); // a group without conditions goes

        // no creation time (a server): the last change counts
        var noBirth = Entry("server.pdf", 100, now.AddDays(-1)) with { CreationTime = null };
        Assert.True(plan.Criteria.Matches(noBirth, now));

        // the earlier form, one group's fields at the top, still reads
        var flat = AiTasks.ReadAssistantPlan("""{ "intent": "select", "extensions": ["exe"], "olderThanDays": 365 }""");
        Assert.Equal(["exe"], flat.Criteria.Groups.Single().Extensions);
        Assert.Equal(365, flat.Criteria.Groups[0].OlderThanDays);
        Assert.True(AiTasks.ReadAssistantPlan("""{ "intent": "copy", "useSelection": true, "groups": [] }""").Criteria.IsEmpty);
    }

    private const string SampleGuide = """
        # Tools

        [Back to the README](../../README.md)

        - [Find files (Alt+F7)](#find-files-altf7)

        ## Find files (Alt+F7)

        Searches by name and content. Press Alt+F7.

        ![Find files](../screenshots/find.png)

        ### Saved searches

        Keep a search under a name.

        ```sh
        ## not a heading
        ```

        ## Synchronize directories

        *Tools > Synchronize directories...* compares two folders and makes them equal.
        """;

    /// <summary>The user guides cut into sections and searched by words (5 December 2026).</summary>
    [Fact]
    public void Guide_sections_are_found_by_their_words()
    {
        var sections = GuideIndex.Parse("tools", SampleGuide);
        Assert.Equal(["Find files (Alt+F7)", "Saved searches", "Synchronize directories"], sections.Select(s => s.Title));
        Assert.Equal("find-files-altf7", sections[0].Anchor);
        Assert.DoesNotContain("screenshots", sections[0].Text, StringComparison.Ordinal);
        Assert.Contains("## not a heading", sections[1].Text, StringComparison.Ordinal); // inside code
        Assert.Equal("Tools › Find files (Alt+F7) › Saved searches", sections[1].Place);
        Assert.Equal([0, 1, 2], sections.Select(s => s.Index));

        var index = new GuideIndex();
        index.Add("tools", SampleGuide);
        Assert.Equal("Synchronize directories", index.Search("how do I sync two folders")[0].Title); // "sync" starts "synchronize"
        Assert.Equal("Find files (Alt+F7)", index.Search("by content")[0].Title);
        Assert.Empty(index.Search("the and how"));
        Assert.Single(index.Search("folders", count: 1));
    }

    /// <summary>The repository's folder, by this source file (the build output may be anywhere: --artifacts-path).</summary>
    private static string RepositoryRoot([System.Runtime.CompilerServices.CallerFilePath] string source = "")
    {
        var root = Path.GetDirectoryName(source)!;
        while (!System.IO.File.Exists(Path.Combine(root, "Directory.Packages.props")))
        {
            root = Path.GetDirectoryName(root)!;
        }
        return root;
    }

    /// <summary>The real user guides: the topics the assistant gives find their sections.</summary>
    [Theory]
    [InlineData("synchronize directories compare two folders", "tools", "Synchronize directories")]
    [InlineData("find files search content", "tools", "Find files (Alt+F7)")]
    [InlineData("rename many files at once multi-rename", "tools", "Multi-Rename Tool (Ctrl+M)")]
    [InlineData("duplicate files find same", "tools", "Duplicate files")]
    [InlineData("folder sizes disk usage", "tools", "Folder sizes")]
    public void The_user_guides_answer_common_topics(string topic, string guide, string title)
    {
        var root = RepositoryRoot();
        var index = new GuideIndex();
        foreach (var file in Directory.GetFiles(Path.Combine(root, "docs", "guide"), "*.md"))
        {
            index.Add(Path.GetFileNameWithoutExtension(file), System.IO.File.ReadAllText(file));
        }
        var found = index.Search(topic);
        Assert.Contains(found.Take(3), s => s.Guide == guide && s.Title == title);
    }

    /// <summary>A how-to question goes with the sections and the commands they mention; the answer is checked.</summary>
    [Fact]
    public void How_to_questions_go_with_the_guide_and_its_commands()
    {
        var sections = GuideIndex.Parse("tools", SampleGuide);
        GuideCommand[] commands =
        [
            new("nc_SearchFor", "Find files...", "Alt+F7"),
            new("nc_SyncDirs", "Synchronize directories", null),
            new("nc_Copy", "Copy", "F5"),
            new("nc_SearchAlt", "Search", "Alt+F"), // "Alt+F" is not "Alt+F7"
            new("uc_Mine", "Synchronize directories", null),
        ];
        var offered = AiTasks.CommandsIn(sections, commands);
        Assert.Equal(["nc_SearchFor", "nc_SyncDirs"], offered.Select(c => c.Name));

        var request = AiTasks.HowTo("iki klasörü nasıl karşılaştırırım?", sections, offered, "Turkish");
        var user = request.User.ReplaceLineEndings("\n");
        Assert.StartsWith("Question: iki klasörü nasıl karşılaştırırım?\n", user, StringComparison.Ordinal);
        Assert.Contains("[3] Tools › Synchronize directories\n", user, StringComparison.Ordinal);
        Assert.Contains("nc_SearchFor: Find files... (Alt+F7)", user, StringComparison.Ordinal);
        Assert.Contains("Turkish", request.System, StringComparison.Ordinal);

        var answer = AiTasks.ReadHowTo("""{ "answer": " Use Tools > Synchronize directories. ", "sections": [3, 3, 7, 1], "command": "NC_SYNCDIRS" }""", sections.Count, ["nc_SearchFor", "nc_SyncDirs"]);
        Assert.Equal("Use Tools > Synchronize directories.", answer.Answer);
        Assert.Equal([2, 0], answer.Sections);
        Assert.Equal("nc_SyncDirs", answer.Command);
        Assert.Null(AiTasks.ReadHowTo("""{ "answer": "x", "sections": [], "command": "nc_Format" }""", 3, ["nc_SyncDirs"]).Command); // not offered

        // the assistant's plan carries the topic
        var plan = AiTasks.ReadAssistantPlan("""{ "intent": "howTo", "topic": "synchronize directories", "reply": "" }""");
        Assert.Equal(AssistantIntent.HowTo, plan.Intent);
        Assert.Equal("synchronize directories", plan.Topic);
    }

    /// <summary>whisper-cli and mlx_whisper on a temporary WAV (5 December 2026): their arguments, the text read back, the folder removed.</summary>
    [Fact]
    public async Task A_local_whisper_runs_the_program_and_reads_its_text()
    {
        var model = Path.Combine(Path.GetTempPath(), $"ggml-test-{Guid.NewGuid():N}.bin");
        await System.IO.File.WriteAllTextAsync(model, "m");
        try
        {
            string? folder = null;
            var cli = new LocalWhisper(AiSpeechEngine.WhisperCli, "/x/whisper-cli", model, (program, args, _) =>
            {
                Assert.Equal("/x/whisper-cli", program);
                var input = args[args.ToList().IndexOf("-f") + 1];
                Assert.Equal([1, 2], System.IO.File.ReadAllBytes(input));
                folder = Path.GetDirectoryName(input);
                Assert.Contains("-otxt", args);
                Assert.Equal(["-l", "auto"], args.TakeLast(2));
                System.IO.File.WriteAllText(args[args.ToList().IndexOf("-of") + 1] + ".txt", "\n Hello\n world \n");
                return Task.FromResult((0, string.Empty));
            });
            Assert.True(cli.CanTranscribe);
            Assert.Equal("Hello world", await cli.TranscribeAsync([1, 2], null, CancellationToken.None));
            Assert.False(Directory.Exists(folder)); // cleaned up

            var mlx = new LocalWhisper(AiSpeechEngine.MlxWhisper, "/x/mlx_whisper", null, (_, args, _) =>
            {
                Assert.Equal(["--model", LocalWhisper.DefaultMlxModel], args.Skip(1).Take(2));
                Assert.Equal(["--language", "tr"], args.TakeLast(2));
                System.IO.File.WriteAllText(Path.Combine(args[args.ToList().IndexOf("--output-dir") + 1], "speech.txt"), "Merhaba");
                return Task.FromResult((0, string.Empty));
            });
            Assert.Equal("Merhaba", await mlx.TranscribeAsync([1], "tr", CancellationToken.None));

            // nothing written: the program's own words in the error
            var silent = new LocalWhisper(AiSpeechEngine.MlxWhisper, "/x/mlx_whisper", null, (_, _, _) => Task.FromResult((1, "ffmpeg not found")));
            var error = await Assert.ThrowsAsync<AiException>(() => silent.TranscribeAsync([1], null, CancellationToken.None));
            Assert.Contains("exit code 1", error.Message, StringComparison.Ordinal);
            Assert.Contains("ffmpeg not found", error.Message, StringComparison.Ordinal);
            await Assert.ThrowsAsync<AiException>(() => new LocalWhisper(AiSpeechEngine.WhisperCli, "/x/whisper-cli", "/no/such/model.bin").TranscribeAsync([1], null, CancellationToken.None));
            Assert.False(new LocalWhisper(AiSpeechEngine.Service, null, null).CanTranscribe);
        }
        finally
        {
            System.IO.File.Delete(model);
        }
    }

    /// <summary>A theme from a description (5 December 2026): the keys go; unknown keys and bad colors are dropped.</summary>
    [Fact]
    public void A_theme_is_made_from_a_description()
    {
        (string, string)[] keys = [("Accent", "Accent color"), ("Window.Background", "Window background"), ("FileList.Text", "File names")];
        var request = AiTasks.DescribeTheme(" navy, high-contrast dark theme ", keys, "Turkish");
        var user = request.User.ReplaceLineEndings("\n");
        Assert.StartsWith("Description: navy, high-contrast dark theme\nKeys (key: what it colors):\nAccent: Accent color\n", user, StringComparison.Ordinal);
        Assert.Contains("Turkish", request.System, StringComparison.Ordinal);

        var theme = AiTasks.ReadTheme("""
            { "name": " Gece ", "dark": true, "reply": "Navy.",
              "colors": [ { "key": "accent", "color": "#4da3ff" }, { "key": "Window.Background", "color": "navy" },
                          { "key": "Nope", "color": "#000000" }, { "key": "FileList.Text", "color": "#CCE8EEF8" } ] }
            """, [.. keys.Select(k => k.Item1)]);
        Assert.Equal("Gece", theme.Name);
        Assert.True(theme.Dark);
        Assert.Equal("Navy.", theme.Reply);
        Assert.Equal(2, theme.Colors.Count);
        Assert.Equal("#4DA3FF", theme.Colors["Accent"]); // the key's own spelling
        Assert.Equal("#CCE8EEF8", theme.Colors["FileList.Text"]);
        Assert.Throws<AiException>(() => AiTasks.ReadTheme("""{ "name": "x", "dark": false, "colors": [ { "key": "Nope", "color": "#000000" } ] }""", ["Accent"]));
    }

    /// <summary>Organizing a folder (5 December 2026): the files go with their kinds; the folders of the answer are checked.</summary>
    [Fact]
    public void A_folder_is_organized_into_checked_subfolders()
    {
        VfsEntryInfo[] files =
        [
            new("7z2602-x64.exe", 1_600_000, new DateTime(2026, 2, 1)),
            new("IMG_0001.HEIC", 2_000_000, new DateTime(2026, 7, 1)),
            new("invoice-10.pdf", 80_000, new DateTime(2026, 10, 3)),
            new("notes", 10, new DateTime(2026, 10, 3)),
        ];
        Assert.Equal(["installer", "picture", "document", "other"], files.Select(f => AiTasks.KindOf(f.Name)));
        var request = AiTasks.OrganizeFolder("organize my downloads, pictures by year", "/Users/me/Downloads", files, ["Installers"], "Turkish");
        var user = request.User.ReplaceLineEndings("\n");
        Assert.Contains("Request: organize my downloads, pictures by year\n", user, StringComparison.Ordinal);
        Assert.Contains("Subfolders already there: Installers\n", user, StringComparison.Ordinal);
        Assert.Contains("2. IMG_0001.HEIC | picture | 1.9 MB | 2026-07-01", user, StringComparison.Ordinal);
        Assert.Contains("Turkish", request.System, StringComparison.Ordinal);

        var plan = AiTasks.ReadOrganizePlan("""
            { "folders": [
                { "name": "installers", "files": [1] },
                { "name": "Photos 2026", "files": [2, 2, 9] },
                { "name": "../Escape", "files": [3] },
                { "name": "Empty", "files": [] },
                { "name": "photos 2026", "files": [3, 1] },
                { "name": "Docs.", "files": [4] } ],
              "reply": " By kind. " }
            """, files.Length, ["Installers"]);
        Assert.Equal(["Installers", "Photos 2026", "Docs"], plan.Groups.Select(g => g.Folder)); // the folder's own spelling; a path refused; the same name once
        Assert.Equal([0], plan.Groups[0].Files);
        Assert.Equal([1, 2], plan.Groups[1].Files); // a file in one folder only, numbers outside dropped
        Assert.Equal([3], plan.Groups[2].Files);
        Assert.Equal("By kind.", plan.Reply);
        Assert.Throws<AiException>(() => AiTasks.ReadOrganizePlan("""{ "reply": "x" }""", 3, []));
        Assert.Equal(AssistantIntent.Organize, AiTasks.ReadAssistantPlan("""{ "intent": "organize", "reply": "" }""").Intent);
        Assert.True(AiTasks.ReadAssistantPlan("""{ "intent": "organize", "reply": "" }""").IsRisky); // always asked
    }

    /// <summary>Comments for files (5 December 2026): names, sizes, the comment now and the start of a text go; the answer is checked.</summary>
    [Fact]
    public void Comments_are_suggested_from_names_and_the_start_of_texts()
    {
        CommentFile[] files =
        [
            new("invoice-2026-10.txt", 2048, new DateTime(2026, 11, 2), false, null, "ACME Ltd\nInvoice no. 4711\n\nTotal: 1,200 EUR"),
            new("7z2602-x64.exe", 1_600_000, new DateTime(2026, 2, 1), false, "7-Zip", null),
            new("Photos", 0, new DateTime(2026, 1, 1), true, null, null),
        ];
        var request = AiTasks.SuggestComments(files, "Turkish");
        var user = request.User.ReplaceLineEndings("\n");
        Assert.Contains("1. invoice-2026-10.txt | 2.0 KB | 2026-11-02\n   text begins:\n   | ACME Ltd\n   | Invoice no. 4711\n   | Total: 1,200 EUR\n", user, StringComparison.Ordinal);
        Assert.Contains("2. 7z2602-x64.exe | ", user, StringComparison.Ordinal);
        Assert.Contains("   comment now: 7-Zip", user, StringComparison.Ordinal);
        Assert.Contains("3. Photos/ | folder | 2026-01-01", user, StringComparison.Ordinal);
        Assert.Contains("Turkish", request.System, StringComparison.Ordinal);
        Assert.Null(request.Image);
        var withPicture = AiTasks.SuggestComments([files[0]], "English", [1, 2, 3]);
        Assert.Equal([1, 2, 3], withPicture.Image);
        Assert.Contains("The picture is the file's contents.", withPicture.User, StringComparison.Ordinal);

        var comments = AiTasks.ReadComments("""
            { "comments": [ { "id": 1, "comment": " “ACME invoice for October.” " }, { "id": 1, "comment": "again" },
              { "id": 2, "comment": "" }, { "id": 9, "comment": "no such file" }, { "id": 3, "comment": "Holiday\nphotos" } ] }
            """, files.Length);
        Assert.Equal("ACME invoice for October", comments[0]);
        Assert.False(comments.ContainsKey(1));
        Assert.Equal("Holiday photos", comments[2]);
        Assert.Equal(2, comments.Count);
        Assert.Throws<AiException>(() => AiTasks.ReadComments("""{ "ids": [] }""", 3));
    }

    /// <summary>The settings search in plain words (5 December 2026): the list numbered, the answer's numbers checked.</summary>
    [Fact]
    public void Settings_are_found_by_what_they_do()
    {
        SettingEntry[] settings =
        [
            new("Layout", "Screen", "Show hidden files", "Files and folders marked hidden are listed."),
            new("Operation/Copy and delete", "Deleting", "Delete to Recycle Bin", "F8 / Del moves to the Recycle Bin.\nShift+Del deletes permanently."),
            new("Display", "Fonts", "Panel font", null),
        ];
        var request = AiTasks.FindSettings(" silinen dosyalar çöpe gitmesin ", settings, "Turkish");
        Assert.Contains("Request: silinen dosyalar çöpe gitmesin\n", request.User.ReplaceLineEndings("\n"), StringComparison.Ordinal);
        Assert.Contains("2. Operation › Copy and delete › Deleting › Delete to Recycle Bin: F8 / Del moves to the Recycle Bin. Shift+Del deletes permanently.", request.User, StringComparison.Ordinal);
        Assert.Contains("3. Display › Fonts › Panel font\n", request.User.ReplaceLineEndings("\n") + "\n", StringComparison.Ordinal);
        Assert.Contains("Turkish", request.System, StringComparison.Ordinal);
        Assert.NotNull(request.Schema);

        var matches = AiTasks.ReadSettingMatches("""{ "ids": [2, 2, 9, 0, 1, 3], "reply": " Turn off Delete to Recycle Bin. " }""", settings.Length);
        Assert.Equal([1, 0, 2], matches.Indexes); // repeats and numbers outside the list dropped, at most three
        Assert.Equal("Turn off Delete to Recycle Bin.", matches.Reply);
        Assert.Empty(AiTasks.ReadSettingMatches("""{ "ids": [], "reply": "There is no such setting." }""", 3).Indexes);
        Assert.Throws<AiException>(() => AiTasks.ReadSettingMatches("not json", 3));
    }

    /// <summary>The same two requests to the real LM Studio (FM_TEST_LMSTUDIO=1, FM_TEST_LMSTUDIO_MODEL).</summary>
    [Fact]
    public async Task A_local_model_picks_the_biggest_file_and_duplicates_the_named_one()
    {
        if (Environment.GetEnvironmentVariable("FM_TEST_LMSTUDIO") != "1" || Environment.GetEnvironmentVariable("FM_TEST_LMSTUDIO_MODEL") is not { } model)
        {
            return;
        }
        var now = new DateTime(2026, 12, 5);
        VfsEntry[] entries =
        [
            Entry("OpenWhispr-1.12.2-arm64.dmg", 346 << 20, now.AddDays(-2)),
            Entry("en-us_windows_11_x64_dvd.iso", 9_300_000_000, now.AddDays(-20)),
            Entry("notes.txt", 10, now.AddDays(-1)),
        ];
        var lmStudio = AiProviders.Of(AiProvider.LmStudio);
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        var client = new OpenAiCompatibleClient(lmStudio, lmStudio.BaseUrl, null, model, http);
        var first = AiTasks.ReadAssistantPlan((await client.AskAsync(AiTasks.Assistant("Downloads dizinindeki en büyük dosyayı diğer panele kopyala",
            new AssistantContext("/Users/me/Downloads", "/Users/me/Projects", "left", 0, entries, now), "Turkish"), CancellationToken.None)).Text);
        Assert.Equal(AssistantIntent.Copy, first.Intent);
        Assert.Equal(["en-us_windows_11_x64_dvd.iso"], first.Criteria.Apply(entries, now).Select(e => e.Name));

        var second = AiTasks.ReadAssistantPlan((await client.AskAsync(AiTasks.Assistant("Dosyanın aynı dizinde kopyasını oluştur",
            new AssistantContext("/Users/me/Downloads", "/Users/me/Projects", "left", 0, entries, now,
                ["User: Downloads dizinindeki en büyük dosya hangisi?", "Assistant: The largest file in Downloads is en-us_windows_11_x64_dvd.iso at 8.7 GB."]),
            "Turkish"), CancellationToken.None)).Text);
        Assert.Equal((AssistantIntent.Copy, "same"), (second.Intent, second.Destination));
        Assert.Equal(["en-us_windows_11_x64_dvd.iso"], second.Criteria.Apply(entries, now).Select(e => e.Name));

        // two groups and the creation date
        VfsEntry Made(string name, long size, int createdDaysAgo, int changedDaysAgo) =>
            Entry(name, size, now.AddDays(-changedDaysAgo)) with { CreationTime = now.AddDays(-createdDaysAgo) };
        VfsEntry[] mixed =
        [
            Made("new.pdf", 100_000, 1, 1), Made("copied.pdf", 100_000, 1, 40), Made("old.pdf", 100_000, 30, 2),
            Made("big.dmg", 20 << 20, 90, 90), Made("small.dmg", 1 << 20, 1, 1), Made("notes.txt", 100, 1, 1),
        ];
        var third = AiTasks.ReadAssistantPlan((await client.AskAsync(AiTasks.Assistant(
            "dizinde son 3 gün içerisinde oluşturulan pdf dosyalarını ve 15 mb üzerindeki dmg dosyalarını seç",
            new AssistantContext("/Users/me/Downloads", "/Users/me/Projects", "left", 0, mixed, now), "Turkish"), CancellationToken.None)).Text);
        Assert.Equal(AssistantIntent.Select, third.Intent);
        Assert.Equal(["new.pdf", "copied.pdf", "big.dmg"], third.Criteria.Apply(mixed, now).Select(e => e.Name));
    }

    /// <summary>A how-to question to the real LM Studio: the intent, the topic, the answer from the guide (FM_TEST_LMSTUDIO=1).</summary>
    [Fact]
    public async Task A_local_model_answers_how_to_questions_from_the_guide()
    {
        if (Environment.GetEnvironmentVariable("FM_TEST_LMSTUDIO") != "1" || Environment.GetEnvironmentVariable("FM_TEST_LMSTUDIO_MODEL") is not { } model)
        {
            return;
        }
        var root = RepositoryRoot();
        var index = new GuideIndex();
        foreach (var file in Directory.GetFiles(Path.Combine(root, "docs", "guide"), "*.md"))
        {
            index.Add(Path.GetFileNameWithoutExtension(file), System.IO.File.ReadAllText(file));
        }
        var lmStudio = AiProviders.Of(AiProvider.LmStudio);
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        var client = new OpenAiCompatibleClient(lmStudio, lmStudio.BaseUrl, null, model, http);
        const string question = "iki klasörün içeriğini nasıl karşılaştırıp eşitlerim?";
        var plan = AiTasks.ReadAssistantPlan((await client.AskAsync(AiTasks.Assistant(question,
            new AssistantContext("/Users/me/Downloads", "/Users/me/Projects", "left", 0, [], new DateTime(2026, 12, 5)), "Turkish"), CancellationToken.None)).Text);
        Assert.Equal(AssistantIntent.HowTo, plan.Intent);
        var sections = index.Search($"{plan.Topic} {question}");
        Assert.Contains(sections, s => s.Title == "Synchronize directories");
        GuideCommand[] commands = [new("nc_SyncDirs", "Synchronize directories", null), new("nc_CompareDirs", "Compare folders (Shift+F2)", "Shift+F2")];
        var answer = AiTasks.ReadHowTo((await client.AskAsync(AiTasks.HowTo(question, sections, commands, "Turkish"), CancellationToken.None)).Text,
            sections.Count, [.. commands.Select(c => c.Name)]);
        Assert.NotEmpty(answer.Answer);
        Assert.Equal("nc_SyncDirs", answer.Command);
        Assert.Contains(answer.Sections, i => sections[i].Title == "Synchronize directories");
    }

    /// <summary>Organizing Downloads with the real LM Studio (FM_TEST_LMSTUDIO=1): the intent, then folders for every kind.</summary>
    [Fact]
    public async Task A_local_model_organizes_the_downloads_folder()
    {
        if (Environment.GetEnvironmentVariable("FM_TEST_LMSTUDIO") != "1" || Environment.GetEnvironmentVariable("FM_TEST_LMSTUDIO_MODEL") is not { } model)
        {
            return;
        }
        var lmStudio = AiProviders.Of(AiProvider.LmStudio);
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        var client = new OpenAiCompatibleClient(lmStudio, lmStudio.BaseUrl, null, model, http);
        const string request = "İndirilenler klasörünü düzenle";
        var plan = AiTasks.ReadAssistantPlan((await client.AskAsync(AiTasks.Assistant(request,
            new AssistantContext("/Users/me/Downloads", "/Users/me/Projects", "left", 0, [], new DateTime(2026, 12, 5)), "Turkish"), CancellationToken.None)).Text);
        Assert.Equal(AssistantIntent.Organize, plan.Intent);
        VfsEntryInfo[] files =
        [
            new("7z2602-x64.exe", 1_600_000, new DateTime(2026, 2, 1)), new("VSCode-darwin-arm64.zip", 150_000_000, new DateTime(2026, 11, 1)),
            new("IMG_0001.jpg", 2_000_000, new DateTime(2026, 7, 1)), new("IMG_0002.jpg", 2_100_000, new DateTime(2026, 7, 1)),
            new("Fatura-Ekim-2026.pdf", 80_000, new DateTime(2026, 10, 3)), new("Fatura-Kasim-2026.pdf", 81_000, new DateTime(2026, 11, 3)),
            new("song.mp3", 5_000_000, new DateTime(2026, 5, 3)),
        ];
        var organize = AiTasks.ReadOrganizePlan((await client.AskAsync(AiTasks.OrganizeFolder(request, "/Users/me/Downloads", files, [], "Turkish"), CancellationToken.None)).Text,
            files.Length, []);
        Assert.InRange(organize.Groups.Count, 2, 7);
        Assert.True(organize.Groups.Sum(g => g.Files.Count) >= 6);
        var pictures = organize.Groups.Single(g => g.Files.Contains(2));
        Assert.Contains(3, pictures.Files); // the two pictures together
        Assert.Contains(organize.Groups, g => g.Files.Contains(4) && g.Files.Contains(5)); // the invoices together
    }

    [Fact]
    public void Older_versions_and_new_names_are_worked_out_here()
    {
        var day = new DateTime(2026, 1, 1);
        VfsEntry[] files =
        [
            Entry("VMware-Workstation-17.5.exe", 300, day), Entry("VMware-Workstation-25H2.exe", 290, day.AddMonths(8)),
            Entry("VMware Serial.txt", 1, day), Entry("7z2602-x64.exe", 2, day), Entry("Symantec_14.3.exe", 97, day), Entry("Symantec_14.4.exe", 1285, day.AddMonths(5)),
        ];
        var groups = AssistantFiles.OldVersionGroups(files);
        Assert.Equal(2, groups.Count);
        Assert.Equal("VMware-Workstation-25H2.exe", groups[0][0].Name); // the newest first; the largest older ones first
        Assert.Equal(["VMware-Workstation-17.5.exe", "Symantec_14.3.exe"], groups.Select(g => g[1].Name));

        var photo = Entry("My Photo.JPG", 1, new DateTime(2026, 7, 18));
        Assert.Equal("My-Photo.JPG", AssistantFiles.NewName(photo, new AssistantPlan { Rename = AssistantRename.Replace, RenameFind = " ", RenameReplace = "-" }));
        Assert.Equal("2026-07-18 My Photo.JPG", AssistantFiles.NewName(photo, new AssistantPlan { Rename = AssistantRename.DatePrefix }));
        Assert.Equal("my photo.jpg", AssistantFiles.NewName(photo, new AssistantPlan { Rename = AssistantRename.Lower }));
        Assert.Equal("MY PHOTO.JPG", AssistantFiles.NewName(photo, new AssistantPlan { Rename = AssistantRename.Upper }));
    }

    private const string ChatReply = """
        { "id": "c1", "object": "chat.completion", "model": "m",
          "choices": [ { "index": 0, "message": { "role": "assistant", "content": "```json\n{\"a\":\"b\"}\n```" }, "finish_reason": "stop" } ],
          "usage": { "prompt_tokens": 120, "completion_tokens": 30, "total_tokens": 150 } }
        """;

    [Fact]
    public async Task OpenAI_gets_a_strict_schema_and_the_key_and_the_answer_is_read()
    {
        var server = new FakeServer(HttpStatusCode.OK, ChatReply);
        var openai = AiProviders.Of(AiProvider.OpenAI);
        var client = new OpenAiCompatibleClient(openai, openai.BaseUrl, "sk-o", "gpt-x", new HttpClient(server));
        Assert.Equal("OpenAI (gpt-x)", client.Description);
        var answer = await client.AskAsync(new AiRequest("sys", "usr", s_schema, 700), CancellationToken.None);
        Assert.Equal(("""{"a":"b"}""", 120L, 30L, (decimal?)null), (answer.Text, answer.InputTokens, answer.OutputTokens, answer.CostUsd)); // the fence taken off

        var (request, body) = Assert.Single(server.Requests);
        Assert.Equal("https://api.openai.com/v1/chat/completions", request.RequestUri!.ToString());
        Assert.Equal(("Bearer", "sk-o"), (request.Headers.Authorization!.Scheme, request.Headers.Authorization.Parameter));
        using var json = JsonDocument.Parse(body);
        var root = json.RootElement;
        Assert.Equal("gpt-x", root.GetProperty("model").GetString());
        Assert.Equal(700, root.GetProperty("max_completion_tokens").GetInt32());
        Assert.Equal("sys", root.GetProperty("messages")[0].GetProperty("content").GetString());
        var format = root.GetProperty("response_format");
        Assert.Equal(("json_schema", true), (format.GetProperty("type").GetString(), format.GetProperty("json_schema").GetProperty("strict").GetBoolean()));
        Assert.Equal("object", format.GetProperty("json_schema").GetProperty("schema").GetProperty("type").GetString());
    }

    [Fact]
    public async Task DeepSeek_gets_a_json_object_with_the_schema_in_the_instructions_and_Gemini_its_own_address()
    {
        var server = new FakeServer(HttpStatusCode.OK, ChatReply);
        var deepseek = AiProviders.Of(AiProvider.DeepSeek);
        await new OpenAiCompatibleClient(deepseek, deepseek.BaseUrl, "k", "deepseek-chat", new HttpClient(server)).AskAsync(new AiRequest("sys", "usr", s_schema), CancellationToken.None);
        var (request, body) = server.Requests.Single();
        Assert.Equal("https://api.deepseek.com/chat/completions", request.RequestUri!.ToString());
        using (var json = JsonDocument.Parse(body))
        {
            Assert.Equal("json_object", json.RootElement.GetProperty("response_format").GetProperty("type").GetString());
            Assert.Contains("\"additionalProperties\"", json.RootElement.GetProperty("messages")[0].GetProperty("content").GetString(), StringComparison.Ordinal);
            Assert.True(json.RootElement.TryGetProperty("max_tokens", out _));
        }

        var gemini = AiProviders.Of(AiProvider.Gemini);
        var geminiServer = new FakeServer(HttpStatusCode.OK, ChatReply);
        await new OpenAiCompatibleClient(gemini, gemini.BaseUrl, "g", "gemini-x", new HttpClient(geminiServer)).AskAsync(new AiRequest("s", "u"), CancellationToken.None);
        Assert.Equal("https://generativelanguage.googleapis.com/v1beta/openai/chat/completions", geminiServer.Requests.Single().Request.RequestUri!.ToString());
        Assert.False(JsonElement.Parse(geminiServer.Requests.Single().Body).TryGetProperty("response_format", out _)); // no schema: plain text
    }

    [Fact]
    public async Task A_picture_goes_as_a_data_url_and_a_custom_server_may_have_no_key()
    {
        var server = new FakeServer(HttpStatusCode.OK, ChatReply);
        var custom = AiProviders.Of(AiProvider.Custom);
        var client = new OpenAiCompatibleClient(custom, "http://localhost:1234/v1/", null, "local", new HttpClient(server));
        Assert.Equal("Other (OpenAI-compatible address) (local) http://localhost:1234/v1/", client.Description);
        await client.AskAsync(AiTasks.DescribePicture("a.png", 1, 1, [1, 2, 3], "image/png", null, "English"), CancellationToken.None);
        var (request, body) = server.Requests.Single();
        Assert.Equal("http://localhost:1234/v1/chat/completions", request.RequestUri!.ToString());
        Assert.Null(request.Headers.Authorization);
        using var json = JsonDocument.Parse(body);
        var parts = json.RootElement.GetProperty("messages")[1].GetProperty("content");
        Assert.Equal("text", parts[0].GetProperty("type").GetString());
        Assert.Equal("data:image/png;base64,AQID", parts[1].GetProperty("image_url").GetProperty("url").GetString());
    }

    [Fact]
    public async Task Service_errors_say_what_to_change()
    {
        var mistral = AiProviders.Of(AiProvider.Mistral);
        async Task<string> Error(HttpStatusCode status, string reply, string model = "m") =>
            (await Assert.ThrowsAsync<AiException>(() => new OpenAiCompatibleClient(mistral, mistral.BaseUrl, "k", model, new HttpClient(new FakeServer(status, reply)))
                .AskAsync(new AiRequest("s", "u"), CancellationToken.None))).Message;
        Assert.Contains("API key was refused", await Error(HttpStatusCode.Unauthorized, """{ "error": { "message": "bad key" } }"""), StringComparison.Ordinal);
        Assert.Contains("“mistral-x”", await Error(HttpStatusCode.NotFound, """{ "error": "no such model" }""", "mistral-x"), StringComparison.Ordinal);
        Assert.Contains("too many requests", await Error((HttpStatusCode)429, "[{ \"error\": { \"message\": \"quota\" } }]"), StringComparison.Ordinal);
        Assert.Contains("Mistral: 500 boom", await Error(HttpStatusCode.InternalServerError, """{ "error": { "message": "boom" } }"""), StringComparison.Ordinal);
        Assert.Contains("no model is chosen", await Error(HttpStatusCode.OK, ChatReply, " "), StringComparison.Ordinal);
        var down = await Assert.ThrowsAsync<AiException>(() => new OpenAiCompatibleClient(mistral, mistral.BaseUrl, "k", "m", new HttpClient(new FakeServer(HttpStatusCode.OK, "") { Unreachable = true }))
            .AskAsync(new AiRequest("s", "u"), CancellationToken.None));
        Assert.Contains("could not be reached at https://api.mistral.ai/v1", down.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_services_list_their_models()
    {
        var groq = AiProviders.Of(AiProvider.Groq);
        var server = new FakeServer(HttpStatusCode.OK, """{ "object": "list", "data": [ { "id": "zeta" }, { "id": "models/alpha" }, { "id": "Beta" }, { "id": "zeta" } ] }""");
        var models = await new OpenAiCompatibleClient(groq, groq.BaseUrl, "k", "m", new HttpClient(server)).ListModelsAsync(CancellationToken.None);
        Assert.Equal(["alpha", "Beta", "zeta"], models);
        Assert.Equal("https://api.groq.com/openai/v1/models", server.Requests.Single().Request.RequestUri!.ToString());

        var ollama = new FakeServer(HttpStatusCode.OK, """{ "models": [ { "name": "qwen2.5:7b" }, { "name": "llama3.2:latest" } ] }""");
        Assert.Equal(["llama3.2:latest", "qwen2.5:7b"], await new OllamaAiClient("http://localhost:11434", "", new HttpClient(ollama)).ListModelsAsync(CancellationToken.None));
        Assert.Equal("http://localhost:11434/api/tags", ollama.Requests.Single().Request.RequestUri!.ToString());

        var claude = new FakeServer(HttpStatusCode.OK, """{ "data": [ { "type": "model", "id": "claude-sonnet-5-5", "display_name": "Claude Sonnet 5.5", "created_at": "2026-09-01T00:00:00Z" }, { "type": "model", "id": "claude-opus-5-5", "display_name": "Claude Opus 5.5", "created_at": "2026-09-01T00:00:00Z" } ], "has_more": false, "first_id": "a", "last_id": "b" }""");
        Assert.Equal(["claude-opus-5-5", "claude-sonnet-5-5"], await new ClaudeAiClient("k", "claude-opus-5-5", new HttpClient(claude)).ListModelsAsync(CancellationToken.None));
        Assert.EndsWith("/v1/models", claude.Requests.Single().Request.RequestUri!.AbsolutePath, StringComparison.Ordinal);
    }

    [Fact]
    public void The_service_table_and_the_settings_give_each_service_its_model_key_and_address()
    {
        Assert.Equal(12, AiProviders.All.Count); // with LM Studio and MLX (5 December 2026)
        Assert.All(AiProviders.All.Where(p => !p.HasAddress), p => Assert.True(p.NeedsKey && p.EnvVar is not null && p.KeyUrl is not null));
        Assert.Equal("ai:claude", AiProviders.Of(AiProvider.Claude).SecretId); // the key saved before stays
        Assert.Equal(AiProvider.XAi, AiProviders.ById("XAI")!.Provider);
        var settings = new Config.AppSettings();
        settings.SetAiModel(AiProvider.OpenAI, " gpt-x ");
        settings.SetAiModel(AiProvider.Ollama, "llama3.2");
        Assert.Equal(("gpt-x", "llama3.2", AiModels.DefaultClaudeModel), (settings.AiModelFor(AiProvider.OpenAI), settings.AiOllamaModel, settings.AiModelFor(AiProvider.Claude)));
        settings.AiCustomUrl = "http://x/v1";
        Assert.Equal(("http://x/v1", "https://api.x.ai/v1"), (settings.AiUrlFor(AiProvider.Custom), settings.AiUrlFor(AiProvider.XAi)));
        settings.AiApiKeyChanges["openai"] = "secret";
        var json = System.Text.Json.JsonSerializer.Serialize(settings, Config.SettingsStore.JsonOptions);
        Assert.DoesNotContain("secret", json, StringComparison.Ordinal);
        Assert.Contains("\"openai\": \"gpt-x\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Speech_goes_as_a_file_to_the_transcription_endpoint()
    {
        var server = new FakeServer(HttpStatusCode.OK, """{ "text": " Hello there " }""");
        var openai = AiProviders.Of(AiProvider.OpenAI);
        var client = new OpenAiCompatibleClient(openai, openai.BaseUrl, "sk", "gpt-x", new HttpClient(server));
        Assert.True(client.CanTranscribe);
        var wav = Platform.Audio.Wav.FromPcm(new byte[32000]);
        Assert.Equal("Hello there", await client.TranscribeAsync(wav, "tr", CancellationToken.None));
        var (request, body) = server.Requests.Single();
        Assert.Equal("https://api.openai.com/v1/audio/transcriptions", request.RequestUri!.ToString());
        Assert.Equal("Bearer", request.Headers.Authorization!.Scheme);
        Assert.Equal("multipart/form-data", request.Content!.Headers.ContentType!.MediaType);
        Assert.Contains("filename=speech.wav", body, StringComparison.Ordinal);
        Assert.Contains("whisper-1", body, StringComparison.Ordinal); // the table's default
        Assert.Contains("name=language", body, StringComparison.Ordinal);

        var groq = AiProviders.Of(AiProvider.Groq);
        var groqServer = new FakeServer(HttpStatusCode.OK, """{ "text": "x" }""");
        await new OpenAiCompatibleClient(groq, groq.BaseUrl, "k", "m", new HttpClient(groqServer)) { SpeechModel = "my-whisper" }.TranscribeAsync(wav, null, CancellationToken.None);
        Assert.Contains("my-whisper", groqServer.Requests.Single().Body, StringComparison.Ordinal);
        Assert.DoesNotContain("name=language", groqServer.Requests.Single().Body, StringComparison.Ordinal);

        var missing = new FakeServer(HttpStatusCode.NotFound, """{ "error": { "message": "no such model" } }""");
        var error = await Assert.ThrowsAsync<AiException>(() => new OpenAiCompatibleClient(groq, groq.BaseUrl, "k", "chat-model", new HttpClient(missing)) { SpeechModel = "wrong" }
            .TranscribeAsync(wav, null, CancellationToken.None));
        Assert.Contains("“wrong”", error.Message, StringComparison.Ordinal); // the speech model, not the chat model
    }

    [Fact]
    public async Task Gemini_gets_the_recording_in_a_chat_and_services_without_speech_say_so()
    {
        var server = new FakeServer(HttpStatusCode.OK, """{ "choices": [ { "message": { "content": "Merhaba" }, "finish_reason": "stop" } ] }""");
        var gemini = AiProviders.Of(AiProvider.Gemini);
        Assert.Equal("Merhaba", await new OpenAiCompatibleClient(gemini, gemini.BaseUrl, "g", "gemini-x", new HttpClient(server)).TranscribeAsync([1, 2, 3], "tr", CancellationToken.None));
        using (var json = JsonDocument.Parse(server.Requests.Single().Body))
        {
            var parts = json.RootElement.GetProperty("messages")[0].GetProperty("content");
            Assert.Equal(("input_audio", "AQID", "wav"), (parts[1].GetProperty("type").GetString(),
                parts[1].GetProperty("input_audio").GetProperty("data").GetString(), parts[1].GetProperty("input_audio").GetProperty("format").GetString()));
        }
        var deepseek = AiProviders.Of(AiProvider.DeepSeek);
        var client = new OpenAiCompatibleClient(deepseek, deepseek.BaseUrl, "k", "m", new HttpClient(new FakeServer(HttpStatusCode.OK, "{}")));
        Assert.False(client.CanTranscribe);
        await Assert.ThrowsAsync<AiException>(() => client.TranscribeAsync([1], null, CancellationToken.None));
        Assert.Equal([AiProvider.OpenAI, AiProvider.Gemini, AiProvider.Mistral, AiProvider.Groq, AiProvider.Custom],
            AiProviders.All.Where(p => p.Speech != AiSpeechMode.None).Select(p => p.Provider));
    }

    [Fact]
    public void Wav_files_are_made_put_right_and_measured()
    {
        var wav = Platform.Audio.Wav.FromPcm(new byte[16000]); // half a second at 16 kHz, 16 bit, mono
        Assert.Equal(44 + 16000, wav.Length);
        Assert.Equal(("RIFF", "WAVE", "data"), (Encoding.ASCII.GetString(wav, 0, 4), Encoding.ASCII.GetString(wav, 8, 4), Encoding.ASCII.GetString(wav, 36, 4)));
        Assert.Equal(16000, BitConverter.ToInt32(wav, 40));
        Assert.Equal(0.5, Platform.Audio.Wav.Length(wav).TotalSeconds, 3);

        // a recorder stopped by a signal leaves the sizes at 0 or at a maximum: set again from the length
        BitConverter.TryWriteBytes(wav.AsSpan(4, 4), int.MaxValue);
        BitConverter.TryWriteBytes(wav.AsSpan(40, 4), 0);
        var fixedWav = Platform.Audio.Wav.FixSizes(wav);
        Assert.Equal((wav.Length - 8, 16000), (BitConverter.ToInt32(fixedWav, 4), BitConverter.ToInt32(fixedWav, 40)));
        Assert.Equal(new byte[] { 1, 2 }, Platform.Audio.Wav.FixSizes([1, 2])); // not a WAV: left alone
    }

    // ---------------------------------------------------------------- local servers: LM Studio, MLX (user's request, 5 December 2026)

    [Fact]
    public void Lm_studio_and_mlx_are_local_services_without_a_key_with_their_own_addresses()
    {
        var lmStudio = AiProviders.Of(AiProvider.LmStudio);
        var mlx = AiProviders.Of(AiProvider.Mlx);
        Assert.Equal(("lmstudio", "http://localhost:1234/v1", false, true, AiJsonMode.Schema), (lmStudio.Id, lmStudio.BaseUrl, lmStudio.NeedsKey, lmStudio.IsLocal, lmStudio.JsonMode));
        Assert.Equal(("mlx", "http://localhost:8080/v1", false, true, AiJsonMode.SchemaAndInstructions), (mlx.Id, mlx.BaseUrl, mlx.NeedsKey, mlx.IsLocal, mlx.JsonMode));
        Assert.True(lmStudio.IsOpenAiCompatible && mlx.IsOpenAiCompatible);
        Assert.True(lmStudio.HasAddress && mlx.HasAddress && AiProviders.Of(AiProvider.Ollama).HasAddress && AiProviders.Of(AiProvider.Custom).HasAddress);
        Assert.False(AiProviders.Of(AiProvider.OpenAI).HasAddress);
        // listed with the local ones: after Ollama, before Other
        var ids = AiProviders.All.Select(p => p.Id).ToList();
        Assert.Equal(["ollama", "lmstudio", "mlx", "custom"], ids[ids.IndexOf("ollama")..]);

        // each keeps its own address and model; none set: the table's
        var s = new NextCommander.Core.Config.AppSettings();
        Assert.Equal("http://localhost:1234/v1", s.AiUrlFor(AiProvider.LmStudio));
        s.SetAiUrl(AiProvider.Mlx, " http://studio.local:9000/v1 ");
        s.SetAiModel(AiProvider.Mlx, "mlx-community/Qwen3-4B-4bit");
        Assert.Equal("http://studio.local:9000/v1", s.AiUrlFor(AiProvider.Mlx));
        Assert.Equal("http://localhost:1234/v1", s.AiUrlFor(AiProvider.LmStudio));
        Assert.Equal("mlx-community/Qwen3-4B-4bit", s.AiModelFor(AiProvider.Mlx));
        s.SetAiUrl(AiProvider.Mlx, "");
        Assert.Equal("http://localhost:8080/v1", s.AiUrlFor(AiProvider.Mlx));
    }

    [Fact]
    public async Task Lm_studio_gets_the_strict_schema_and_mlx_the_schema_also_in_the_instructions()
    {
        const string reply = """{ "choices": [ { "message": { "content": "{\"a\":\"b\"}" } } ], "usage": { "prompt_tokens": 9, "completion_tokens": 3 } }""";
        var lmStudio = AiProviders.Of(AiProvider.LmStudio);
        var lmServer = new FakeServer(HttpStatusCode.OK, reply);
        var answer = await new OpenAiCompatibleClient(lmStudio, lmStudio.BaseUrl, null, "qwen/qwen3.8-27b", new HttpClient(lmServer))
            .AskAsync(new AiRequest("sys", "usr", s_schema), CancellationToken.None);
        Assert.Equal("""{"a":"b"}""", answer.Text);
        var (request, body) = lmServer.Requests.Single();
        Assert.Equal("http://localhost:1234/v1/chat/completions", request.RequestUri!.ToString());
        Assert.Null(request.Headers.Authorization);
        Assert.Equal("json_schema", JsonElement.Parse(body).GetProperty("response_format").GetProperty("type").GetString());

        var mlx = AiProviders.Of(AiProvider.Mlx);
        var mlxServer = new FakeServer(HttpStatusCode.OK, reply);
        await new OpenAiCompatibleClient(mlx, mlx.BaseUrl, null, "mlx-community/Qwen3-4B-4bit", new HttpClient(mlxServer))
            .AskAsync(new AiRequest("sys", "usr", s_schema), CancellationToken.None);
        var mlxBody = JsonElement.Parse(mlxServer.Requests.Single().Body);
        Assert.Equal("http://localhost:8080/v1/chat/completions", mlxServer.Requests.Single().Request.RequestUri!.ToString());
        Assert.Contains("\"additionalProperties\"", mlxBody.GetProperty("messages")[0].GetProperty("content").GetString(), StringComparison.Ordinal);
        // mlx_lm.server refuses json_object: "'response_format.type' must be 'json_schema' or 'text'" (5 December 2026)
        Assert.Equal("json_schema", mlxBody.GetProperty("response_format").GetProperty("type").GetString());
    }

    [Fact]
    public async Task A_local_server_that_is_not_running_says_how_to_start_it()
    {
        var lmStudio = AiProviders.Of(AiProvider.LmStudio);
        var down = new HttpClient(new FakeServer(HttpStatusCode.OK, "") { Unreachable = true });
        var error = await Assert.ThrowsAsync<AiException>(() => new OpenAiCompatibleClient(lmStudio, lmStudio.BaseUrl, null, "m", down)
            .AskAsync(new AiRequest("s", "u"), CancellationToken.None));
        Assert.Equal("LM Studio (a model on this computer) does not answer at http://localhost:1234/v1: start its server (Developer › Start Server, or lms server start) and load a model, or correct the address in Configuration > Operation > AI.", error.Message);

        var mlx = AiProviders.Of(AiProvider.Mlx);
        var mlxError = await Assert.ThrowsAsync<AiException>(() => new OpenAiCompatibleClient(mlx, mlx.BaseUrl, null, "m", down)
            .ListModelsAsync(CancellationToken.None));
        Assert.Contains("mlx_lm.server --model", mlxError.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_reasoning_model_that_answers_in_reasoning_content_is_read()
    {
        var lmStudio = AiProviders.Of(AiProvider.LmStudio);
        var server = new FakeServer(HttpStatusCode.OK,
            """{"choices":[{"message":{"role":"assistant","content":"","reasoning_content":"{\"a\": \"hello\"}"},"finish_reason":"stop"}]}""");
        var answer = await new OpenAiCompatibleClient(lmStudio, lmStudio.BaseUrl, null, "qwen", new HttpClient(server))
            .AskAsync(new AiRequest("s", "u", s_schema, 100), CancellationToken.None);
        Assert.Equal("""{"a": "hello"}""", answer.Text);
    }

    /// <summary>The real LM Studio of this computer (FM_TEST_LMSTUDIO=1, its server running with a model loaded).</summary>
    [Fact]
    public async Task A_running_lm_studio_lists_its_models_and_answers()
    {
        if (Environment.GetEnvironmentVariable("FM_TEST_LMSTUDIO") != "1")
        {
            return;
        }
        var lmStudio = AiProviders.Of(AiProvider.LmStudio);
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        var models = await new OpenAiCompatibleClient(lmStudio, lmStudio.BaseUrl, null, string.Empty, http).ListModelsAsync(CancellationToken.None);
        Assert.NotEmpty(models);
        var model = Environment.GetEnvironmentVariable("FM_TEST_LMSTUDIO_MODEL") ?? models.First(m => !m.Contains("embed", StringComparison.OrdinalIgnoreCase));
        var answer = await new OpenAiCompatibleClient(lmStudio, lmStudio.BaseUrl, null, model, http)
            .AskAsync(new AiRequest("Answer as data.", "Put the word hello into a.", s_schema, 2000), CancellationToken.None);
        Assert.Equal(JsonValueKind.String, JsonElement.Parse(answer.Text).GetProperty("a").ValueKind);
    }
}
