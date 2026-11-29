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
        Assert.Equal(["exe", "msi"], plan.Criteria.Extensions);
        Assert.Equal(("Installers", 365), (plan.Criteria.KindName, plan.Criteria.OlderThanDays));
        Assert.Null(plan.Criteria.MinSize);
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
}
