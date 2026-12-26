using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using NextCommander.App.Views.Dialogs;
using NextCommander.App.Views.Tools;
using NextCommander.Core.Ai;
using NextCommander.Core.Config;
using NextCommander.Core.Vfs;
using static NextCommander.App.Tests.UiFixture;

namespace NextCommander.App.Tests;

/// <summary>The AI features (user's requests, 28 and 29 November 2026): a rename rule and a search in words, Explain on a connection error and on differences, translations suggested, the settings page.</summary>
[Collection("Appearance")]
public sealed class AiUiTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose()
    {
        SettingsView.StartAt = null;
        SettingsView.AiKeySaved = null;
        SettingsView.ListAiModels = null;
        SettingsView.TestAi = null;
        LanguageEditorDialog.Ai = null;
        Services.UiLocalization.UserDirectory = null;
        _fx.Dispose();
    }

    /// <summary>Answers every question with one text and keeps the questions.</summary>
    private sealed class FakeAi(string reply) : IAiClient, IAiTranscriber
    {
        public bool CanTranscribe { get; init; } = true;

        public string Spoken { get; init; } = "spoken words";

        public List<byte[]> Heard { get; } = [];

        public Task<string> TranscribeAsync(byte[] wav, string? language, CancellationToken cancellationToken)
        {
            Heard.Add(wav);
            return Task.FromResult(Spoken);
        }

        public List<AiRequest> Asked { get; } = [];

        public string Description => "Fake AI";

        public Task<AiAnswer> AskAsync(AiRequest request, CancellationToken cancellationToken)
        {
            Asked.Add(request);
            return Task.FromResult(new AiAnswer(reply, "Fake model", 1200, 80, 0.006m));
        }

        public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<string>>(["fake-1", "fake-2"]);
    }

    private const string RenameReply = """
        { "nameMask": "[YMD]_[N]", "extensionMask": "[E]", "search": " ", "replace": "_", "searchIsRegex": false,
          "searchCaseSensitive": false, "replaceFirstOnly": false, "searchIncludesExtension": false, "case": "Lower",
          "counterStart": 1, "counterStep": 1, "counterDigits": 1 }
        """;

    private async Task<List<VfsEntry>> FilesAsync(Views.MainWindow w, ViewModels.MainWindowViewModel vm)
    {
        File.WriteAllText(_fx.L("My Photo.JPG"), "x");
        File.SetLastWriteTime(_fx.L("My Photo.JPG"), new DateTime(2026, 11, 28, 9, 0, 0));
        var dir = VfsPath.Local(_fx.L());
        return [.. (await vm.Tools.Registry.Resolve(dir).ListAsync(dir, CancellationToken.None)).Where(e => e.Name == "My Photo.JPG")];
    }

    [AvaloniaFact]
    public async Task A_rule_in_words_fills_the_options_after_the_text_was_shown()
    {
        _fx.Configure = s => s.AiEnabled = false;
        var (w, vm) = await _fx.OpenAsync();
        var entries = await FilesAsync(w, vm);
        var off = _fx.Track(new MultiRenameWindow(entries, vm.Tools, () => Task.CompletedTask));
        off.Show();
        await SettleAsync(2);
        Assert.Null(off.AiRuleBox); // AI off: nothing is offered
        off.Close();

        vm.Settings.AiEnabled = true;
        var ai = new FakeAi(RenameReply);
        vm.Ai.ClientOverride = () => ai;
        var window = _fx.Track(new MultiRenameWindow(entries, vm.Tools, () => Task.CompletedTask));
        window.Show();
        await SettleAsync(2);
        Assert.NotNull(window.AiRuleBox);

        // cancelled at the shown text: nothing is asked, nothing changes
        window.AiRuleBox!.Text = "date first, spaces to underscores";
        _fx.Dialogs.AiSendAnswer = false;
        await window.FillFromRuleAsync();
        Assert.Empty(ai.Asked);
        Assert.Contains("My Photo.JPG", _fx.Dialogs.AiSent.Single(), StringComparison.Ordinal);
        Assert.Equal("My Photo.JPG", window.Rows.Single().NewName);

        _fx.Dialogs.AiSendAnswer = true;
        await window.FillFromRuleAsync();
        Assert.Single(ai.Asked);
        Assert.Equal("20261128_my_photo.jpg", window.Rows.Single().NewName); // only the preview: nothing renamed
        Assert.True(File.Exists(_fx.L("My Photo.JPG")));
        Assert.Contains("Fake model", window.AiStatusText, StringComparison.Ordinal);

        // an answer that is no rule: said in the window, the options stay
        vm.Ai.ClientOverride = () => new FakeAi("sorry");
        await window.FillFromRuleAsync();
        Assert.Equal("20261128_my_photo.jpg", window.Rows.Single().NewName);
        Assert.DoesNotContain("Fake model", window.AiStatusText, StringComparison.Ordinal);
    }

    /// <summary>
    /// A local Whisper for a service without audio (5 December 2026): the microphone is offered, whisper-cli writes the
    /// recording down, nothing is asked (it stays on this computer); the settings page shows the engine's rows.
    /// </summary>
    [AvaloniaFact]
    public async Task A_local_whisper_writes_down_for_a_service_without_audio()
    {
        var (_, vm) = await _fx.OpenAsync();
        vm.Settings.AiEnabled = true;
        vm.ApplyOperationSettings();
        vm.Ai.ClientOverride = () => new FakeAi("answer") { CanTranscribe = false }; // like Claude
        Assert.False(vm.Ai.CanTranscribe);

        var model = _fx.L("ggml-tiny.bin");
        File.WriteAllText(model, "model");
        vm.Settings.AiSpeechEngine = AiSpeechEngine.WhisperCli;
        vm.Settings.AiWhisperProgram = "/opt/whisper/whisper-cli";
        vm.Settings.AiWhisperModel = model;
        var runs = new List<(string Program, IReadOnlyList<string> Arguments)>();
        vm.Ai.WhisperRunner = (program, arguments, _) =>
        {
            runs.Add((program, arguments));
            File.WriteAllText(arguments[arguments.ToList().IndexOf("-of") + 1] + ".txt", " Select the pictures\n of last week \n");
            return Task.FromResult((0, "done"));
        };
        Assert.True(vm.Ai.CanTranscribe);
        Assert.Equal("Select the pictures of last week", await vm.Ai.TranscribeAsync([1, 2, 3], TimeSpan.FromSeconds(2), "tr"));
        var run = runs.Single();
        Assert.Equal("/opt/whisper/whisper-cli", run.Program);
        Assert.Equal(["-m", model], run.Arguments.Take(2));
        Assert.Equal(["-l", "tr"], run.Arguments.TakeLast(2));
        Assert.Empty(_fx.Dialogs.ConfirmMessages); // nothing leaves the computer: nothing asked

        // no model file: what to do
        vm.Settings.AiWhisperModel = string.Empty;
        Assert.Null(await vm.Ai.TranscribeAsync([1], TimeSpan.FromSeconds(1), null));
        Assert.Contains(_fx.Dialogs.Messages, m => m.Contains("needs a model file", StringComparison.Ordinal));

        // a speech server elsewhere is asked first
        vm.Settings.AiSpeechEngine = AiSpeechEngine.LocalServer;
        vm.Settings.AiWhisperUrl = "http://192.0.2.10:8000/v1";
        _fx.Dialogs.ConfirmAnswer = false;
        Assert.Null(await vm.Ai.TranscribeAsync([1], TimeSpan.FromSeconds(1), null));
        Assert.Contains("http://192.0.2.10:8000/v1", _fx.Dialogs.ConfirmMessages.Single(), StringComparison.Ordinal);

        // the settings page: the rows follow the engine
        var settings = new NextCommander.Core.Config.AppSettings { AiEnabled = true, AiSpeechEngine = AiSpeechEngine.MlxWhisper };
        var window = _fx.Track(new Views.Dialogs.SettingsWindow(settings, () => { }, []));
        window.Show();
        await SettleAsync(3);
        window.Search("Speech to text");
        await SettleAsync(2);
        TextBox Box(string name) => window.GetLogicalDescendants().OfType<TextBox>().Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == name);
        Assert.True(Box("Whisper model").IsEffectivelyVisible);
        Assert.Equal(LocalWhisper.DefaultMlxModel, Box("Whisper model").PlaceholderText);
        Assert.False(Box("Speech server").IsEffectivelyVisible);
        var combo = window.GetLogicalDescendants().OfType<ComboBox>().Single(c => Avalonia.Automation.AutomationProperties.GetName(c) == "Speech to text");
        combo.SelectedIndex = 3;
        await SettleAsync(2);
        Assert.True(Box("Speech server").IsEffectivelyVisible);
        Assert.False(Box("Whisper model").IsEffectivelyVisible);
    }

    /// <summary>The window of what is sent can be turned off (user's request, 5 December 2026); on by default.</summary>
    [AvaloniaFact]
    public async Task What_is_sent_is_shown_first_unless_turned_off()
    {
        var (_, vm) = await _fx.OpenAsync();
        Assert.True(new NextCommander.Core.Config.AppSettings().AiShowsWhatIsSent);
        vm.Settings.AiEnabled = true;
        var ai = new FakeAi("answer");
        vm.Ai.ClientOverride = () => ai;
        var wav = new byte[] { 1, 2, 3 };

        // on: the text and the recording are shown first; cancelled, nothing leaves
        _fx.Dialogs.AiSendAnswer = false;
        _fx.Dialogs.ConfirmAnswer = false;
        Assert.Null(await vm.Ai.AskAsync(new AiRequest("system", "the question")));
        Assert.Null(await vm.Ai.TranscribeAsync(wav, TimeSpan.FromSeconds(3), null));
        Assert.Equal(["the question"], _fx.Dialogs.AiSent);
        Assert.Single(_fx.Dialogs.ConfirmMessages);
        Assert.Empty(ai.Asked);
        Assert.Empty(ai.Heard);

        // off: sent at once, nothing shown
        vm.Settings.AiShowsWhatIsSent = false;
        Assert.Equal("answer", (await vm.Ai.AskAsync(new AiRequest("system", "another question")))?.Text);
        Assert.Equal("spoken words", await vm.Ai.TranscribeAsync(wav, TimeSpan.FromSeconds(3), null));
        Assert.Single(_fx.Dialogs.AiSent);
        Assert.Single(_fx.Dialogs.ConfirmMessages);
        Assert.Single(ai.Asked);
        Assert.Single(ai.Heard);
    }

    [AvaloniaFact]
    public async Task A_connection_error_offers_Explain_while_the_AI_is_on()
    {
        var (_, vm) = await _fx.OpenAsync();
        var connection = new RemoteConnection { Name = "web", Protocol = RemoteProtocol.Sftp, Host = "web.example.com", User = "deploy" };
        var error = new InvalidOperationException("Login failed", new UnauthorizedAccessException("Permission denied (publickey)"));

        await vm.ShowConnectionErrorAsync(connection, null, error);
        Assert.Empty(_fx.Dialogs.Choices); // AI off: the error as before

        vm.Settings.AiEnabled = true;
        var ai = new FakeAi("The server wants a key.");
        vm.Ai.ClientOverride = () => ai;
        _fx.Dialogs.ChooseAnswer = -1;
        await vm.ShowConnectionErrorAsync(connection, null, error);
        Assert.Contains("Explain", _fx.Dialogs.Choices.Single());
        Assert.Empty(ai.Asked);

        var buttons = _fx.Dialogs.Choices.Single();
        _fx.Dialogs.ChooseAnswer = buttons.ToList().IndexOf("Explain");
        await vm.ShowConnectionErrorAsync(connection, null, error);
        var sent = _fx.Dialogs.AiSent.Single();
        Assert.Contains("Permission denied (publickey)", sent, StringComparison.Ordinal);
        Assert.Contains("web.example.com", sent, StringComparison.Ordinal);
        Assert.Equal("The server wants a key.", _fx.Dialogs.AiAnswers.Single().Text);
    }

    /// <summary>The settings search in plain words (5 December 2026): the words find nothing, the AI points at the setting.</summary>
    [AvaloniaFact]
    public async Task The_settings_search_asks_the_ai_when_the_words_find_nothing()
    {
        string? asked = null;
        IReadOnlyList<SettingEntry>? sent = null;
        SettingsView.AskAiForSettings = (request, entries) =>
        {
            (asked, sent) = (request, entries);
            var index = entries.ToList().FindIndex(e => e.Label == "Delete to Recycle Bin");
            return Task.FromResult<SettingMatches?>(new SettingMatches([index], "Turn off “Delete to Recycle Bin”."));
        };
        try
        {
            var window = _fx.Track(new SettingsWindow(new AppSettings(), () => { }, []));
            window.Show();
            await SettleAsync(3);
            window.Search("silinen dosyalar çöpe gitmesin");
            await SettleAsync(2);
            Assert.Empty(window.VisibleLabels);
            var ask = window.GetLogicalDescendants().OfType<Button>().Where(b => Equals(b.Content, "Ask the AI")).ToList();
            Assert.NotEmpty(ask); // under the title and in the empty results

            await window.View.AskAiAsync();
            await SettleAsync(2);
            Assert.Equal("silinen dosyalar çöpe gitmesin", asked);
            Assert.Contains(sent!, e => e.Label == "Delete to Recycle Bin" && e.Page == "Operation/Copy and delete" && e.Description!.Contains("Shift+Del", StringComparison.Ordinal));
            Assert.Equal(["Delete to Recycle Bin"], window.VisibleLabels);
            Assert.StartsWith("AI suggestions for", window.PageTitle, StringComparison.Ordinal);
            Assert.Equal("Turn off “Delete to Recycle Bin”.", window.View.AiSearchReply);
            Assert.True(window.GetLogicalDescendants().OfType<CheckBox>().Single(c => Equals(c.Content, "Delete to Recycle Bin")).IsChecked); // shown, not changed
            if (Environment.GetEnvironmentVariable("FM_SCREENSHOT_DIR") is { Length: > 0 } shots)
            {
                window.CaptureRenderedFrame()!.SavePng(Path.Combine(shots, "settings-ai-search.png"));
            }

            // other words: the usual search again
            window.Search("solid");
            await SettleAsync(2);
            Assert.Equal(["Create solid archives"], window.VisibleLabels);
            Assert.Equal(string.Empty, window.View.AiSearchReply);

            // the AI features off: no button
            SettingsView.AskAiForSettings = null;
            window.Search("nothing like this at all");
            await SettleAsync(2);
            Assert.DoesNotContain(window.GetLogicalDescendants().OfType<Button>(), b => Equals(b.Content, "Ask the AI"));
        }
        finally
        {
            SettingsView.AskAiForSettings = null;
        }
    }

    [AvaloniaFact]
    public async Task The_AI_page_keeps_the_key_out_of_the_settings_file_and_tests_the_service()
    {
        var settings = new AppSettings();
        AppSettings? tested = null;
        SettingsView.TestAi = s =>
        {
            tested = s;
            return Task.FromResult("✓ It works");
        };
        SettingsView.StartAt = (SettingsView.AiPage, "AI");
        var window = _fx.Track(new SettingsWindow(settings, () => { }, []));
        window.Show();
        await SettleAsync(4);
        foreach (var label in new[] { "Offer the AI features", "Service", "Test the service" })
        {
            Assert.Contains(label, window.VisibleLabels);
        }

        var keyBox = window.GetLogicalDescendants().OfType<TextBox>().Single(t => t.PasswordChar == '•');
        Assert.Equal("Not set", keyBox.PlaceholderText);
        keyBox.Text = "sk-ant-secret";
        window.GetLogicalDescendants().OfType<CheckBox>().Single(c => Equals(c.Content, "Offer the AI features")).IsChecked = true;
        await SettleAsync();
        Assert.True(window.IsDirty);

        var test = window.GetLogicalDescendants().OfType<Button>().Single(b => Equals(b.Content, "Test"));
        test.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await SettleAsync(2);
        Assert.Equal("sk-ant-secret", tested!.AiApiKeyChanges["claude"]); // the typed key, before Apply
        Assert.Contains(window.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text == "✓ It works");

        window.Apply();
        Assert.True(settings.AiEnabled);
        Assert.Equal("sk-ant-secret", settings.AiApiKeyChanges["claude"]);
        Assert.DoesNotContain("sk-ant-secret", System.Text.Json.JsonSerializer.Serialize(settings, SettingsStore.JsonOptions), StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task The_service_rows_follow_the_chosen_service_and_list_its_models()
    {
        var settings = new AppSettings();
        AppSettings? asked = null;
        SettingsView.ListAiModels = s =>
        {
            asked = s;
            return Task.FromResult<IReadOnlyList<string>>(["gpt-a", "gpt-b"]);
        };
        SettingsView.AiKeySaved = id => id == "ai:openai";
        SettingsView.StartAt = (SettingsView.AiPage, "Service");
        var window = _fx.Track(new SettingsWindow(settings, () => { }, []));
        window.Show();
        await SettleAsync(4);
        var combo = window.GetLogicalDescendants().OfType<ComboBox>().Single(c => Avalonia.Automation.AutomationProperties.GetName(c) == "Service");
        TextBox Named(string name) => window.GetLogicalDescendants().OfType<TextBox>().Single(t => Avalonia.Automation.AutomationProperties.GetName(t) == name);
        bool RowShown(Control c) => c.GetLogicalAncestors().OfType<StackPanel>().First().IsVisible;
        Assert.Equal("Claude (Anthropic)", combo.SelectedItem);
        Assert.False(RowShown(Named("Address")));

        // OpenAI: a saved key, no address; its models listed from the service with the window's settings
        combo.SelectedIndex = AiProviders.All.ToList().FindIndex(p => p.Provider == AiProvider.OpenAI);
        await SettleAsync();
        Assert.Equal("saved (type to change)", Named("API key").PlaceholderText);
        Assert.False(RowShown(Named("Address")));
        Assert.True(RowShown(Named("Speech model"))); // OpenAI writes speech down
        Assert.Equal("whisper-1", Named("Speech model").PlaceholderText);
        window.GetLogicalDescendants().OfType<Button>().Single(b => Equals(b.Content, "Get the models")).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await SettleAsync(2);
        Assert.Equal(AiProvider.OpenAI, asked!.AiProvider);
        var model = window.GetLogicalDescendants().OfType<AutoCompleteBox>().Single();
        Assert.Equal(["gpt-a", "gpt-b"], model.ItemsSource!.Cast<string>());
        model.Text = "gpt-b";
        Named("API key").Text = "sk-openai";
        await SettleAsync();

        // Ollama: no key, an address; Other: an address and an optional key
        combo.SelectedIndex = AiProviders.All.ToList().FindIndex(p => p.Provider == AiProvider.Ollama);
        await SettleAsync();
        Assert.False(RowShown(Named("API key")));
        Assert.True(RowShown(Named("Address")));
        combo.SelectedIndex = AiProviders.All.ToList().FindIndex(p => p.Provider == AiProvider.Custom);
        await SettleAsync();
        Assert.True(RowShown(Named("API key")));
        Assert.Equal("Optional", Named("API key").PlaceholderText);
        Named("Address").Text = "http://localhost:1234/v1";
        await SettleAsync(); // TextChanged comes after the change

        window.Apply();
        Assert.Equal(AiProvider.Custom, settings.AiProvider);
        Assert.Equal("gpt-b", settings.AiModelFor(AiProvider.OpenAI));
        Assert.Equal("http://localhost:1234/v1", settings.AiCustomUrl);
        Assert.Equal("sk-openai", settings.AiApiKeyChanges["openai"]);
        SettingsView.ListAiModels = null;
    }

    [AvaloniaFact]
    public async Task The_main_window_keeps_one_key_per_service_and_makes_its_client()
    {
        var (_, vm) = await _fx.OpenAsync();
        var secrets = new NextCommander.Platform.SecretStore(Path.Combine(_fx.Root, "secrets"));
        vm.Remote = new Services.RemoteSession(vm.Settings, secrets, _fx.Dialogs);
        vm.Settings.AiApiKeyChanges["claude"] = "sk-ant-moved";
        vm.Settings.AiApiKeyChanges["gemini"] = "gm-key";
        vm.ApplyOperationSettings();
        Assert.Empty(vm.Settings.AiApiKeyChanges);
        await WaitUntilAsync(() => secrets.Contains(Services.AiService.ClaudeKeySecretId) && secrets.Contains("ai:gemini"));
        Assert.Equal("Claude (Claude Opus 5.5)", (await vm.Ai.ClientAsync()).Description); // the saved key is used

        vm.Settings.AiProvider = AiProvider.Gemini;
        vm.Settings.SetAiModel(AiProvider.Gemini, "gemini-x");
        Assert.Equal("Google Gemini (gemini-x)", (await vm.Ai.ClientAsync()).Description);
        Assert.IsType<OpenAiCompatibleClient>(await vm.Ai.ClientAsync());

        vm.Settings.AiProvider = AiProvider.DeepSeek; // no key saved (nor in the environment of the test)
        if (Environment.GetEnvironmentVariable("DEEPSEEK_API_KEY") is null)
        {
            var error = await Assert.ThrowsAsync<AiException>(() => vm.Ai.ClientAsync());
            Assert.Contains("DEEPSEEK_API_KEY", error.Message, StringComparison.Ordinal);
        }
        vm.Settings.AiProvider = AiProvider.Custom;
        Assert.Contains("no address", (await Assert.ThrowsAsync<AiException>(() => vm.Ai.ClientAsync())).Message, StringComparison.Ordinal);
        vm.Settings.AiCustomUrl = "http://localhost:1234/v1";
        Assert.IsType<OpenAiCompatibleClient>(await vm.Ai.ClientAsync()); // a key is optional

        vm.Settings.AiApiKeyChanges["claude"] = string.Empty; // Forget
        vm.ApplyOperationSettings();
        await WaitUntilAsync(() => !secrets.Contains(Services.AiService.ClaudeKeySecretId));
        Assert.True(secrets.Contains("ai:gemini"));
    }

    private const string SearchReply = """
        { "nameMask": "*.pdf", "nameIsRegex": false, "kind": "Files", "containingText": "", "caseSensitive": false,
          "wholeWords": false, "contentIsRegex": false, "notContaining": false, "minSizeBytes": 104857600, "maxSizeBytes": 0,
          "modifiedAfter": "2026-11-22", "modifiedBefore": "", "maxDepth": -1, "hidden": "Any", "readOnly": "Any", "duplicates": "None" }
        """;

    [AvaloniaFact]
    public async Task A_search_in_words_fills_the_form_and_keeps_the_folder()
    {
        var (_, vm) = await _fx.OpenAsync();
        var request = new Services.FindFilesRequest(vm.Tools, _fx.L(), null, false, vm.FeedSearchResultsAsync, vm.GoToFileAsync);
        var off = _fx.Track(new Views.Search.FindFilesWindow(request));
        off.Show();
        await SettleAsync(2);
        Assert.Null(off.AiSearchBox); // AI off: nothing is offered
        off.Close();

        vm.Settings.AiEnabled = true;
        var ai = new FakeAi(SearchReply);
        vm.Ai.ClientOverride = () => ai;
        var window = _fx.Track(new Views.Search.FindFilesWindow(request));
        window.Show();
        await SettleAsync(2);
        window.AiSearchBox!.Text = "PDFs over 100 MB changed in the last 7 days";
        await window.FillFromDescriptionAsync();
        var sent = _fx.Dialogs.AiSent.Single();
        Assert.StartsWith("Search: PDFs over 100 MB", sent, StringComparison.Ordinal);
        Assert.DoesNotContain(_fx.L(), sent, StringComparison.OrdinalIgnoreCase); // no folder names leave the computer
        var options = window.ReadOptions();
        Assert.Equal(("*.pdf", 104857600L, new DateTime(2026, 11, 22)), (options.NameMask, options.MinSize!.Value, options.ModifiedAfter!.Value));
        Assert.Equal(_fx.L(), options.SearchIn);
        Assert.Contains("Fake model", window.AiStatusText, StringComparison.Ordinal);
        Assert.Empty(window.ResultEntries); // filled in only: nothing searched
    }

    /// <summary>A vector per text: how often each topic word occurs.</summary>
    private sealed class FakeEmbeddings(bool local) : IEmbeddingClient
    {
        public string Description => local ? "Fake · words" : "Cloud · words";

        public bool IsLocal => local;

        public int Texts { get; private set; }

        public Task<float[][]> EmbedAsync(IReadOnlyList<string> texts, CancellationToken cancellationToken)
        {
            Texts += texts.Count;
            return Task.FromResult(texts.Select(t => new[] { "invoice", "cat", "recipe" }
                .Select(w => (float)t.Split(' ', '.', '\n').Count(x => x.Equals(w, StringComparison.OrdinalIgnoreCase)) + 0.01f).ToArray()).ToArray());
        }
    }

    [AvaloniaFact]
    public async Task A_search_by_meaning_lists_the_closest_files_and_asks_before_a_cloud_service()
    {
        var (_, vm) = await _fx.OpenAsync();
        var folder = _fx.L("meaning");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "bills.txt"), "The invoice of November. Pay the invoice.");
        File.WriteAllText(Path.Combine(folder, "pets.md"), "My cat sleeps. The cat eats.");
        File.WriteAllText(Path.Combine(folder, "soup.txt"), "A recipe for soup.");
        File.WriteAllBytes(Path.Combine(folder, "photo.jpg"), [0xFF, 0xD8, 0xFF]);
        vm.Settings.AiEnabled = true;
        var local = new FakeEmbeddings(local: true);
        vm.Ai.EmbeddingOverride = () => local;
        var request = new Services.FindFilesRequest(vm.Tools, folder, null, false, vm.FeedSearchResultsAsync, vm.GoToFileAsync);
        var window = _fx.Track(new Views.Search.FindFilesWindow(request));
        window.Show();
        await SettleAsync(2);
        Assert.NotNull(window.AiMeaningButton);
        window.SetFields("*", folder);
        window.AiSearchBox!.Text = "cat";
        await window.SearchByMeaningAsync();
        Assert.Equal("pets.md", window.ResultEntries[0].Name);
        Assert.Equal(["bills.txt", "pets.md", "soup.txt"], window.ResultEntries.Select(e => e.Name).Order(StringComparer.Ordinal)); // the picture has no text
        Assert.Equal(0, _fx.Dialogs.Confirmations); // on this computer: nothing asked
        Assert.Equal(4, local.Texts);
        Assert.Equal((3, 3), vm.Ai.SemanticIndexSize);

        window.AiSearchBox.Text = "invoice";
        await window.SearchByMeaningAsync();
        Assert.Equal("bills.txt", window.ResultEntries[0].Name);
        Assert.Equal(5, local.Texts); // only the question: the files were known
        vm.Ai.ClearSemanticIndex();
        Assert.Equal((0, 0), vm.Ai.SemanticIndexSize);

        // a service off the computer: asked first, refused = nothing sent
        var cloud = new FakeEmbeddings(local: false);
        vm.Ai.EmbeddingOverride = () => cloud;
        _fx.Dialogs.ConfirmAnswer = false;
        await window.SearchByMeaningAsync();
        Assert.Contains("Cloud · words", _fx.Dialogs.ConfirmMessages.Single(), StringComparison.Ordinal);
        Assert.Equal(0, cloud.Texts);
        Assert.Empty(window.ResultEntries);
    }

    [AvaloniaFact]
    public async Task The_background_index_reads_the_folders_once_and_find_files_searches_it()
    {
        var (_, vm) = await _fx.OpenAsync();
        var folder = _fx.L("indexed");
        Directory.CreateDirectory(Path.Combine(folder, "sub"));
        File.WriteAllText(Path.Combine(folder, "bills.txt"), "The invoice of November. Pay the invoice.");
        File.WriteAllText(Path.Combine(folder, "sub", "pets.md"), "My cat sleeps. The cat eats.");
        File.WriteAllText(Path.Combine(folder, "soup.txt"), "A recipe for soup.");
        vm.Settings.AiEnabled = true;
        vm.Settings.AiSemanticFolders = folder;
        var local = new FakeEmbeddings(local: true);
        vm.Ai.EmbeddingOverride = () => local;
        vm.Ai.SemanticPace = TimeSpan.Zero;
        var statuses = new List<string>();
        vm.Ai.SemanticStatusChanged += (_, _) => statuses.Add(vm.Ai.SemanticStatus);

        // through the loop the settings start
        vm.SemanticStartDelay = TimeSpan.Zero;
        vm.Settings.AiSemanticBackground = true;
        vm.ApplySemanticIndexing();
        await WaitUntilAsync(() => vm.Ai.SemanticStatus.StartsWith("The index is up to date", StringComparison.Ordinal));
        vm.StopSemanticIndexing();
        Assert.Equal(3, local.Texts);
        Assert.Contains(statuses, t => t.StartsWith("Indexing by meaning", StringComparison.Ordinal));
        Assert.Equal((3, 3), vm.Ai.SemanticIndexSize);

        // a second round reads nothing new; a deleted file is forgotten
        File.Delete(Path.Combine(folder, "soup.txt"));
        Assert.Equal(0, await vm.Ai.IndexInBackgroundAsync(vm.SemanticRoots, null, (e, t) => Task.FromResult<string?>("x"), CancellationToken.None));
        Assert.Equal((2, 2), vm.Ai.SemanticIndexSize);

        // Find files answers from the index: only the question is sent, the name pattern and the folder count
        var request = new Services.FindFilesRequest(vm.Tools, folder, null, false, vm.FeedSearchResultsAsync, vm.GoToFileAsync);
        var window = _fx.Track(new Views.Search.FindFilesWindow(request));
        window.Show();
        await SettleAsync(2);
        window.SetFields("*", folder);
        window.AiSearchBox!.Text = "cat";
        await window.SearchByMeaningAsync();
        Assert.Equal("pets.md", window.ResultEntries[0].Name);
        Assert.Equal(2, window.ResultEntries.Count);
        Assert.Equal(4, local.Texts);
        window.SetFields("*.txt", folder);
        await window.SearchByMeaningAsync();
        Assert.Equal(["bills.txt"], window.ResultEntries.Select(e => e.Name));
        window.SetFields("*", Path.Combine(folder, "sub"));
        await window.SearchByMeaningAsync();
        Assert.Equal(["pets.md"], window.ResultEntries.Select(e => e.Name));

        // a service off the computer never indexes in the background
        vm.Ai.EmbeddingOverride = () => new FakeEmbeddings(local: false);
        Assert.Equal(0, await vm.Ai.IndexInBackgroundAsync(vm.SemanticRoots, null, (e, t) => Task.FromResult<string?>("x"), CancellationToken.None));
        Assert.StartsWith("Only a service on this computer", vm.Ai.SemanticStatus, StringComparison.Ordinal);
        Assert.Equal(0, _fx.Dialogs.Confirmations);
    }

    [AvaloniaFact]
    public async Task Translations_are_suggested_for_the_empty_boxes_and_shown_to_be_checked()
    {
        var (_, vm) = await _fx.OpenAsync();
        Services.UiLocalization.UserDirectory = _fx.L("languages");
        vm.Settings.AiEnabled = true;
        var dialog = _fx.Track(new LanguageEditorDialog(null));
        dialog.Show();
        await SettleAsync(2);
        dialog.Code = "it";
        dialog.LanguageName = "Italiano";
        dialog.SearchText = "Copy";
        var shown = dialog.Shown.Take(AiTasks.TranslationBatch).ToList();
        var holed = shown.FirstOrDefault(r => r.English.Contains("{0}", StringComparison.Ordinal));
        var reply = System.Text.Json.JsonSerializer.Serialize(new
        {
            translations = shown.Select(r => new { key = r.Key, text = r == holed ? "senza segnaposto" : "IT " + r.English.Replace("_", "", StringComparison.Ordinal) + (r.Key.StartsWith("Menu.", StringComparison.Ordinal) ? " (_C)" : "") }),
        });
        vm.Ai.ClientOverride = () => new FakeAi(reply);
        await dialog.SuggestAsync();

        Assert.Contains(shown[0].Key, _fx.Dialogs.AiSent.Single(), StringComparison.Ordinal);
        Assert.Equal(shown.Count - (holed is null ? 0 : 1), dialog.Suggested.Count);
        Assert.All(dialog.Shown, r => Assert.Contains(r.Key, dialog.Suggested)); // the list shows the suggestions
        if (holed is not null)
        {
            Assert.Equal(string.Empty, holed.Translation); // the one that lost its {0} is left out
        }
        Assert.Contains("Fake model", dialog.AiStatusText, StringComparison.Ordinal);
        dialog.Save();
        Assert.Equal("it", dialog.Result);
    }

    [AvaloniaFact]
    public async Task The_differences_of_two_versions_are_explained()
    {
        var (_, vm) = await _fx.OpenAsync();
        File.WriteAllText(_fx.L("a.txt"), "port = 21\nuser = me\n");
        File.WriteAllText(_fx.R("a.txt"), "port = 22\nuser = me\nkey = id_ed25519\n");
        var l = (await vm.Left.GetEntryAsync(VfsPath.Local(_fx.L("a.txt"))))!;
        var r = (await vm.Left.GetEntryAsync(VfsPath.Local(_fx.R("a.txt"))))!;
        vm.Settings.AiEnabled = true;
        var ai = new FakeAi("The port changed to SSH and a key was added.");
        vm.Ai.ClientOverride = () => ai;
        var window = _fx.Track(new CompareWindow(l, r, vm.Tools) { Width = 1100, Height = 700 });
        window.Show();
        await WaitUntilAsync(() => window.Comparing is { IsCompleted: true });
        await window.ExplainDifferencesAsync();
        var sent = _fx.Dialogs.AiSent.Single();
        Assert.Contains("-port = 21", sent, StringComparison.Ordinal);
        Assert.Contains("+key = id_ed25519", sent, StringComparison.Ordinal);
        Assert.Equal("The port changed to SSH and a key was added.", _fx.Dialogs.AiAnswers.Single().Text);
    }

    [AvaloniaFact]
    public async Task Folder_sizes_list_the_build_output_the_AI_names_without_deleting()
    {
        var (_, vm) = await _fx.OpenAsync();
        Directory.CreateDirectory(_fx.R("app", "bin", "Debug"));
        File.WriteAllText(_fx.R("app", "bin", "Debug", "app.dll"), new string('x', 40_000));
        Directory.CreateDirectory(_fx.R("app", "src"));
        File.WriteAllText(_fx.R("app", "src", "Program.cs"), new string('y', 2_000));
        var request = new Services.DiskUsageRequest(vm.Tools, VfsPath.Local(_fx.R()), _ => Task.CompletedTask);
        var off = new DiskUsageView(request);
        _fx.Track(new Window { Content = off, Width = 1100, Height = 700 }).Show();
        await off.StartAsync();
        await off.FindCleanupAsync();
        Assert.Empty(_fx.Dialogs.AiSent); // AI off: nothing is asked

        vm.Settings.AiEnabled = true;
        vm.Ai.ClientOverride = () => new FakeAi("""{ "findings": [ { "path": "app/bin", "kind": "Build", "reason": "build output" } ] }""");
        var view = new DiskUsageView(request);
        _fx.Track(new Window { Content = view, Width = 1100, Height = 700 }).Show();
        await view.StartAsync();
        await view.FindCleanupAsync();
        var sent = _fx.Dialogs.AiSent.Single();
        Assert.Contains("app/bin | ", sent, StringComparison.Ordinal);
        Assert.Contains("app/src | ", sent, StringComparison.Ordinal);
        Assert.DoesNotContain(_fx.R(), sent, StringComparison.OrdinalIgnoreCase); // paths relative to the folder shown
        var (node, finding) = Assert.Single(view.Findings);
        Assert.Equal(("bin", "build output"), (node.Name, finding.Reason));
        Assert.True(Directory.Exists(_fx.R("app", "bin"))); // pointed out only

        // deleted by the user (to the trash, asked first): it leaves the list
        view.Reveal(node);
        view.Confirm = false;
        await view.DeleteSelectedAsync(useTrash: false);
        Assert.False(Directory.Exists(_fx.R("app", "bin")));
        Assert.Empty(view.Findings);
    }

    [AvaloniaFact]
    public async Task Duplicates_in_caches_are_marked_and_one_copy_always_stays()
    {
        var (_, vm) = await _fx.OpenAsync();
        Directory.CreateDirectory(_fx.L("cache"));
        Directory.CreateDirectory(_fx.L("cache2"));
        File.WriteAllText(_fx.L("photo.jpg"), new string('x', 5000));
        File.WriteAllText(_fx.L("cache", "photo.jpg"), new string('x', 5000));
        File.WriteAllText(_fx.L("cache", "lib.bin"), new string('z', 3000));
        File.WriteAllText(_fx.L("cache2", "lib.bin"), new string('z', 3000)); // every copy in a cache
        vm.Settings.AiEnabled = true;
        string Display(params string[] parts) => VfsPath.Local(_fx.L(parts)).ToDisplayString();
        var reply = System.Text.Json.JsonSerializer.Serialize(new
        {
            findings = new[]
            {
                new { path = Display("cache"), kind = "Cache", reason = "a cache" },
                new { path = Display("cache2"), kind = "Cache", reason = "another cache" },
            },
        });
        vm.Ai.ClientOverride = () => new FakeAi(reply);
        var view = new DuplicatesView(new Services.DuplicatesRequest(vm.Tools, [_fx.L()], (_, _) => Task.CompletedTask, _ => Task.CompletedTask)) { Confirm = false };
        _fx.Track(new Window { Content = view, Width = 1060, Height = 820 }).Show();
        await view.StartAsync();
        Assert.Equal(2, view.Groups.Count);
        await view.MarkCleanupAsync();

        Assert.Contains(Display("cache"), _fx.Dialogs.AiSent.Single(), StringComparison.Ordinal);
        Assert.Equal(2, view.CleanupFindings.Count);
        var marked = view.Marked.Select(e => e.Path.Path).ToList();
        Assert.Contains(_fx.L("cache", "photo.jpg"), marked);
        Assert.DoesNotContain(_fx.L("photo.jpg"), marked);
        Assert.Single(marked, p => p.EndsWith("lib.bin", StringComparison.Ordinal)); // one of the two stays
        Assert.Contains("another cache", _fx.Dialogs.AiAnswers.Single().Text, StringComparison.Ordinal);
        Assert.True(File.Exists(_fx.L("cache", "photo.jpg"))); // marked only
    }

    [AvaloniaFact]
    public async Task The_risks_of_a_sync_plan_are_summed_up_before_it_starts()
    {
        var (_, vm) = await _fx.OpenAsync();
        File.WriteAllText(_fx.L("report.docx"), "old");
        File.SetLastWriteTime(_fx.L("report.docx"), DateTime.Now.AddDays(-10));
        File.WriteAllText(_fx.R("report.docx"), "newer and longer");
        File.WriteAllText(_fx.R("only-right.txt"), "R");
        vm.Settings.AiEnabled = true;
        var ai = new FakeAi("1 newer file would be replaced by an older one.");
        vm.Ai.ClientOverride = () => ai;
        var view = new SyncDirsView(VfsPath.Local(_fx.L()), VfsPath.Local(_fx.R()), vm.Tools);
        _fx.Track(new Window { Content = view, Width = 1180, Height = 780 }).Show();
        await view.CompareAsync();
        foreach (var row in view.AllRows)
        {
            row.SetAction(row.Item.RelativePath == "report.docx" ? Core.Compare.SyncAction.CopyToRight : Core.Compare.SyncAction.DeleteRight);
        }
        var running = view.SynchronizeAsync();
        await WaitUntilAsync(() => view.IsConfirming);
        await view.SumUpRisksAsync();
        var sent = _fx.Dialogs.AiSent.Single();
        Assert.Contains("Files replaced by an older one: 1", sent, StringComparison.Ordinal);
        Assert.Contains("only-right.txt", sent, StringComparison.Ordinal);
        Assert.DoesNotContain(_fx.R(), sent, StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith("1 newer file would be replaced", view.RiskText, StringComparison.Ordinal);
        view.AnswerConfirmation(start: false); // nothing done
        await running;
        Assert.Equal("newer and longer", File.ReadAllText(_fx.R("report.docx")));
        Assert.True(File.Exists(_fx.R("only-right.txt")));
    }

    [AvaloniaFact]
    public async Task A_question_mark_on_the_command_line_puts_a_suggestion_there_and_runs_nothing()
    {
        var (_, vm) = await _fx.OpenAsync();
        Assert.False(vm.AiOffered); // AI off: the menu item is hidden, the command says how to turn it on
        await vm.ExecuteAsync("nc_SuggestCommand");
        Assert.Contains("Configuration > Operation > AI", _fx.Dialogs.Messages.Last(), StringComparison.Ordinal);

        vm.Settings.AiEnabled = true;
        vm.ApplyOperationSettings();
        Assert.True(vm.AiOffered);
        var ai = new FakeAi("""{ "kind": "shell", "command": "dir /o-s", "explanation": "Lists the files, largest first." }""");
        vm.Ai.ClientOverride = () => ai;
        vm.CommandLineText = "? list the largest files";
        await vm.ExecuteCommandLineAsync(false);

        var sent = _fx.Dialogs.AiSent.Single();
        Assert.StartsWith("Wanted: list the largest files", sent, StringComparison.Ordinal);
        Assert.Contains("nc_Copy:", sent, StringComparison.Ordinal); // the program's commands go along
        Assert.DoesNotContain("nc_SuggestCommand", sent, StringComparison.Ordinal);
        Assert.DoesNotContain(_fx.L(), sent, StringComparison.OrdinalIgnoreCase); // no folder
        Assert.Equal(("dir /o-s", "Lists the files, largest first.", "Put on the command line"), _fx.Dialogs.AiCommands.Single());
        Assert.Equal("dir /o-s", vm.CommandLineText); // offered, not run
        Assert.DoesNotContain(vm.Settings.CommandLineHistory, h => h.StartsWith('?'));

        // a chain of the program's commands, edited in the window before it goes on the command line
        vm.Ai.ClientOverride = () => new FakeAi("""{ "kind": "commands", "command": "nc_SelectAll, nc_Copy", "explanation": "x" }""");
        _fx.Dialogs.AiCommandAnswer = command => command + ", nc_ClearAll";
        await vm.ExecuteAsync("nc_SuggestCommand copy everything");
        Assert.Equal("nc_SelectAll, nc_Copy, nc_ClearAll", vm.CommandLineText);

        // an answer with a command the program does not have is refused
        vm.Ai.ClientOverride = () => new FakeAi("""{ "kind": "commands", "command": "nc_Teleport", "explanation": "x" }""");
        vm.CommandLineText = string.Empty;
        await vm.SuggestCommandAsync("go somewhere");
        Assert.Contains("nc_Teleport", _fx.Dialogs.Messages.Last(), StringComparison.Ordinal);
        Assert.Equal(string.Empty, vm.CommandLineText);
    }

    private sealed class RecordingTerminal : Services.Terminal.PseudoTerminal
    {
        public System.Text.StringBuilder Sent { get; } = new();

        public override void Write(byte[] data) => Sent.Append(System.Text.Encoding.UTF8.GetString(data));

        /// <summary>What the shell prints.</summary>
        public void Print(string text)
        {
            var bytes = System.Text.Encoding.UTF8.GetBytes(text);
            RaiseOutput(bytes, bytes.Length);
        }

        public override void Resize(int columns, int rows)
        {
        }

        public override void Dispose()
        {
        }
    }

    [AvaloniaFact]
    public async Task The_terminal_types_a_suggested_command_without_enter_and_explains_its_output()
    {
        var (_, vm) = await _fx.OpenAsync();
        var view = new Views.TerminalView { Ai = vm.Ai, AiDialogs = _fx.Dialogs };
        _fx.Track(new Window { Content = view, Width = 900, Height = 400 }).Show();
        var shell = new RecordingTerminal();
        var tab = view.NewTab(new Services.TerminalSession.ShellInfo("bash", "bash", string.Empty, true, string.Empty), (_, _) => shell);
        await SettleAsync();
        view.RefreshAi();
        Assert.DoesNotContain(view.GetLogicalDescendants().OfType<Button>(), b => Equals(b.Tag, "ai") && b.IsVisible); // AI off

        vm.Settings.AiEnabled = true;
        view.RefreshAi();
        Assert.Contains(view.GetLogicalDescendants().OfType<Button>(), b => Equals(b.Tag, "ai") && b.IsVisible);
        vm.Ai.ClientOverride = () => new FakeAi("""{ "kind": "shell", "command": "du -sh * | sort -h", "explanation": "Sizes of the items." }""");
        await view.SuggestCommandAsync("what takes the space here");
        Assert.Equal("Type into the terminal", _fx.Dialogs.AiCommands.Single().UseText);
        Assert.Equal("du -sh * | sort -h", shell.Sent.ToString()); // typed, no Enter

        shell.Print("$ foo\r\nbash: foo: command not found\r\n");
        await WaitUntilAsync(() => tab.OutputText.Contains("command not found", StringComparison.Ordinal));
        var explainer = new FakeAi("There is no program called foo.");
        vm.Ai.ClientOverride = () => explainer;
        await view.ExplainOutputAsync();
        Assert.Contains("bash: foo: command not found", _fx.Dialogs.AiSent.Last(), StringComparison.Ordinal);
        Assert.Equal("There is no program called foo.", _fx.Dialogs.AiAnswers.Single().Text);
    }

    private async Task<Views.Lister.ListerWindow> OpenListerAsync(ViewModels.MainWindowViewModel vm, string path)
    {
        var entry = (await new NextCommander.Vfs.Local.LocalFileSystemProvider().GetEntryAsync(VfsPath.Local(path), CancellationToken.None))!;
        var window = _fx.Track(new Views.Lister.ListerWindow(new Services.ListerRequest([entry], 0, vm.Tools)));
        window.Show();
        await WaitUntilAsync(() => window.View.Entry is not null && window.View.Loading is { IsCompleted: true });
        await SettleAsync(2);
        return window;
    }

    private static Dictionary<string, MenuItem> OpenMenu(Views.Lister.ListerWindow window)
    {
        var menu = window.View.ContextMenu!;
        menu.Open(window.View);
        var items = menu.Items.OfType<MenuItem>().Where(m => m.Header is string).ToDictionary(m => (string)m.Header!);
        menu.Close();
        return items;
    }

    [AvaloniaFact]
    public async Task The_lister_summarizes_translates_and_answers_about_the_text_of_the_file()
    {
        var (_, vm) = await _fx.OpenAsync();
        File.WriteAllText(_fx.L("notes.txt"), "Kickoff meeting on Friday at 10.\nBudget: 12,000 EUR.\n");
        var window = await OpenListerAsync(vm, _fx.L("notes.txt"));
        Assert.False(OpenMenu(window)["Summarize (AI)"].IsVisible); // AI off: not offered

        vm.Settings.AiEnabled = true;
        var items = OpenMenu(window);
        Assert.True(items["Summarize (AI)"].IsVisible);
        Assert.True(items["Ask about this file (AI)..."].IsVisible);
        Assert.False(items["Describe the picture (AI)"].IsVisible);
        Assert.True(items["Translate (AI)"].Icon is Control);

        var ai = new FakeAi("A kickoff on Friday; budget 12,000 EUR.");
        vm.Ai.ClientOverride = () => ai;
        await window.View.SummarizeAsync();
        Assert.Contains("Budget: 12,000 EUR.", _fx.Dialogs.AiSent.Last(), StringComparison.Ordinal);
        Assert.StartsWith("File: notes.txt", ai.Asked.Last().User, StringComparison.Ordinal);
        Assert.Equal("A kickoff on Friday; budget 12,000 EUR.", _fx.Dialogs.AiAnswers.Last().Text);

        await window.View.TranslateAsync();
        Assert.Contains("translate", ai.Asked.Last().System, StringComparison.Ordinal);

        await window.View.AskAsync("When is the meeting?");
        Assert.StartsWith("Question: When is the meeting?", ai.Asked.Last().User, StringComparison.Ordinal);
        Assert.Equal(3, _fx.Dialogs.AiAnswers.Count);
    }

    [AvaloniaFact]
    public async Task The_lister_sends_a_documents_text_and_a_picture()
    {
        var (_, vm) = await _fx.OpenAsync();
        vm.Settings.AiEnabled = true;
        var ai = new FakeAi("ok");
        vm.Ai.ClientOverride = () => ai;
        if (Core.Documents.PdfDocument.IsAvailable)
        {
            File.WriteAllBytes(_fx.L("invoice.pdf"), NextCommander.Tests.Shared.TestDocuments.Pdf(2, text: page => $"Invoice page {page + 1}"));
            var pdf = await OpenListerAsync(vm, _fx.L("invoice.pdf"));
            await pdf.View.SummarizeAsync();
            Assert.Contains("Invoice page 2", ai.Asked.Last().User, StringComparison.Ordinal); // the text, not the bytes
            Assert.DoesNotContain("%PDF", ai.Asked.Last().User, StringComparison.Ordinal);
        }

        File.WriteAllBytes(_fx.L("dot.png"), Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg=="));
        var picture = await OpenListerAsync(vm, _fx.L("dot.png"));
        var items = OpenMenu(picture);
        Assert.True(items["Describe the picture (AI)"].IsVisible);
        Assert.False(items["Summarize (AI)"].IsVisible);
        await picture.View.DescribePictureAsync(null);
        var asked = ai.Asked.Last();
        Assert.NotNull(asked.Image);
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, asked.Image!.Take(4));
        Assert.Contains("Picture: dot.png (1 × 1", _fx.Dialogs.AiSent.Last(), StringComparison.Ordinal);

        await picture.View.AskAsync("What color is it?");
        Assert.StartsWith("Question: What color is it?", ai.Asked.Last().User, StringComparison.Ordinal);
        Assert.NotNull(ai.Asked.Last().Image);
    }

    private static string Plan(string intent, string extra = "") => "{ \"intent\": \"" + intent + "\", \"reply\": \"ok\"" + (extra.Length > 0 ? ", " + extra : string.Empty) + " }";

    private async Task<ViewModels.MainWindowViewModel> AssistantAsync(Views.MainWindow? window = null)
    {
        var (w, vm) = await _fx.OpenAsync();
        vm.Settings.AiEnabled = true;
        vm.ApplyOperationSettings();
        vm.AssistantNow = () => new DateTime(2026, 11, 29, 12, 0, 0);
        return vm;
    }

    private static void Setup(string folder)
    {
        File.WriteAllText(Path.Combine(folder, "old setup.exe"), new string('x', 3000));
        File.SetLastWriteTime(Path.Combine(folder, "old setup.exe"), new DateTime(2024, 1, 1));
        File.WriteAllText(Path.Combine(folder, "new setup.exe"), new string('x', 3000));
        File.SetLastWriteTime(Path.Combine(folder, "new setup.exe"), new DateTime(2026, 11, 20));
        File.WriteAllText(Path.Combine(folder, "My Photo.jpg"), "jpg");
    }

    /// <summary>
    /// Comments suggested by the AI (5 December 2026): the start of a text goes, the kept suggestions go to descript.ion,
    /// Ctrl+Z puts the earlier comments back; one picture goes as a picture.
    /// </summary>
    [AvaloniaFact]
    public async Task Comments_are_suggested_saved_and_undone()
    {
        var vm = await AssistantAsync();
        File.WriteAllText(_fx.L("notes.txt"), "Shopping list\nmilk\nbread");
        File.WriteAllText(_fx.L("setup.exe"), "MZ\0\0binary");
        File.WriteAllText(_fx.L("other.dat"), "x");
        NextCommander.Core.Tools.Descriptions.Write(_fx.L(), "setup.exe", "old comment");
        await vm.Left.RefreshAsync();
        Assert.Same(vm.Left, vm.ActivePanel);
        vm.Left.MarkNames(["notes.txt", "setup.exe"]);
        var fake = new FakeAi("""{ "comments": [ { "id": 1, "comment": "Shopping list" }, { "id": 2, "comment": "Installer" } ] }""");
        vm.Ai.ClientOverride = () => fake;
        _fx.Dialogs.CommentAnswer = suggestions => [.. suggestions.Select(s => (s.Name, s.Name == "setup.exe" ? "Installer of the tool" : s.Suggested))];

        await vm.ExecuteAsync("nc_SuggestComments");
        var sent = fake.Asked.Single().User;
        Assert.Contains("| milk", sent, StringComparison.Ordinal);
        Assert.Contains("comment now: old comment", sent, StringComparison.Ordinal);
        Assert.DoesNotContain("binary", sent, StringComparison.Ordinal); // not a text file
        Assert.DoesNotContain("other.dat", sent, StringComparison.Ordinal);
        var shown = _fx.Dialogs.CommentSuggestions.Single();
        Assert.Equal(["notes.txt", "setup.exe"], shown.Select(s => s.Name));
        Assert.Equal("old comment", shown[1].Existing);
        var saved = NextCommander.Core.Tools.Descriptions.Read(_fx.L());
        Assert.Equal("Shopping list", saved["notes.txt"]);
        Assert.Equal("Installer of the tool", saved["setup.exe"]);

        var step = vm.Undo.Next!;
        Assert.Equal("Comments of 2 files", step.Title);
        Assert.Contains("setup.exe: back to “old comment”", step.Plan);
        await step.RunAsync(CancellationToken.None);
        saved = NextCommander.Core.Tools.Descriptions.Read(_fx.L());
        Assert.False(saved.ContainsKey("notes.txt"));
        Assert.Equal("old comment", saved["setup.exe"]);

        // one picture: it goes with the request
        using (var bitmap = new Avalonia.Media.Imaging.WriteableBitmap(new Avalonia.PixelSize(2000, 1000), new Avalonia.Vector(96, 96), Avalonia.Platform.PixelFormat.Bgra8888, Avalonia.Platform.AlphaFormat.Premul))
        {
            bitmap.Save(_fx.L("beach.png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
        }
        await vm.Left.RefreshAsync();
        vm.Left.MarkNames(["beach.png"]);
        fake.Asked.Clear();
        await vm.ExecuteAsync("nc_SuggestComments");
        var picture = fake.Asked.Single();
        Assert.NotNull(picture.Image);
        using var sentPicture = new Avalonia.Media.Imaging.Bitmap(new MemoryStream(picture.Image!));
        Assert.Equal(1024, sentPicture.PixelSize.Width); // scaled down
    }

    /// <summary>The suggestions window: a row switched off is not saved, an edited comment is saved as edited.</summary>
    [AvaloniaFact]
    public async Task The_comment_window_saves_the_switched_on_rows_as_edited()
    {
        var dialog = new Views.Dialogs.CommentSuggestionsDialog(
            [new("a.txt", null, "First"), new("b.pdf", "an older comment", "Second"), new("c.png", null, "Third")],
            new AiAnswer("{}", "Fake model", 10, 5, null));
        dialog.Show();
        await SettleAsync(2);
        var switches = dialog.GetLogicalDescendants().OfType<CheckBox>().ToList();
        var boxes = dialog.GetLogicalDescendants().OfType<TextBox>().ToList();
        Assert.Equal(3, switches.Count);
        Assert.Contains(dialog.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text == "an older comment");
        switches[1].IsChecked = false;
        boxes[2].Text = "  Beach at sunset ";
        if (Environment.GetEnvironmentVariable("FM_SCREENSHOT_DIR") is { Length: > 0 } shots)
        {
            dialog.CaptureRenderedFrame()!.SavePng(Path.Combine(shots, "comment-suggestions.png"));
        }
        Assert.Equal([("a.txt", "First"), ("c.png", "Beach at sunset")], dialog.Chosen);
        boxes[0].Text = "";
        await SettleAsync(1); // TextChanged comes later
        Assert.False(switches[0].IsChecked); // an emptied comment switches its row off
        dialog.Close();
    }

    /// <summary>
    /// "Organize this folder" (5 December 2026): the AI's folders as a tree card, asked before running; Run makes the new
    /// folders and moves the files; the one undo step puts them back and removes the folders made.
    /// </summary>
    [AvaloniaFact]
    public async Task The_assistant_organizes_a_folder_into_subfolders_and_undoes_it()
    {
        var vm = await AssistantAsync();
        vm.Settings.AiAssistantAsksEveryChange = false; // still asked: organizing is risky
        Directory.CreateDirectory(_fx.L("dl", "Installers"));
        File.WriteAllText(_fx.L("dl", "Installers", "old.msi"), "x");
        foreach (var name in new[] { "setup.exe", "a.jpg", "b.jpg", "invoice.pdf", "keep.txt" })
        {
            File.WriteAllText(_fx.L("dl", name), name);
        }
        await vm.Left.RefreshAsync();
        var fake = new QueuedAi(
            Plan("organize", "\"source\": " + System.Text.Json.JsonSerializer.Serialize(_fx.L("dl"))),
            """{ "folders": [ { "name": "installers", "files": [5] }, { "name": "Pictures", "files": [1, 2] }, { "name": "Invoices", "files": [3] } ], "reply": "By kind." }""");
        vm.Ai.ClientOverride = () => fake;
        await vm.AskAssistantAsync("organize this folder");

        Assert.Contains("Subfolders already there: Installers", fake.Asked[1].User, StringComparison.Ordinal);
        Assert.Contains("1. a.jpg | picture | ", fake.Asked[1].User, StringComparison.Ordinal);
        var message = vm.Assistant.Messages.Last();
        Assert.Equal("By kind.", message.Text);
        var card = message.Card!;
        Assert.Equal(Services.AssistantCardStatus.Pending, card.Status);
        Assert.Equal(["Installers", "Pictures", "Invoices"], card.Groups.Select(g => g.Folder));
        Assert.Equal([false, true, true], card.Groups.Select(g => g.IsNew));
        Assert.Equal(["setup.exe"], card.Groups[0].Files.Select(f => f.Name));
        Assert.False(Directory.Exists(_fx.L("dl", "Pictures"))); // nothing yet

        await vm.RunCardAsync(card);
        Assert.Equal(Services.AssistantCardStatus.Done, card.Status);
        Assert.True(File.Exists(_fx.L("dl", "Installers", "setup.exe")));
        Assert.True(File.Exists(_fx.L("dl", "Pictures", "a.jpg")));
        Assert.True(File.Exists(_fx.L("dl", "Pictures", "b.jpg")));
        Assert.True(File.Exists(_fx.L("dl", "Invoices", "invoice.pdf")));
        Assert.True(File.Exists(_fx.L("dl", "keep.txt")));
        Assert.StartsWith("Organizing ", vm.Undo.Next!.Title, StringComparison.Ordinal);
        Assert.Equal(1, vm.Undo.Count); // the three moves as one step

        await vm.UndoCardAsync(card);
        Assert.Equal(Services.AssistantCardStatus.Undone, card.Status);
        Assert.True(File.Exists(_fx.L("dl", "setup.exe")));
        Assert.True(File.Exists(_fx.L("dl", "a.jpg")));
        Assert.True(File.Exists(_fx.L("dl", "invoice.pdf")));
        Assert.False(Directory.Exists(_fx.L("dl", "Pictures")));
        Assert.False(Directory.Exists(_fx.L("dl", "Invoices")));
        Assert.True(File.Exists(_fx.L("dl", "Installers", "old.msi"))); // the folder that was there stays
        Assert.Equal(0, vm.Undo.Count);
    }

    /// <summary>Answers the questions in turn (the last answer again after the end).</summary>
    private sealed class QueuedAi(params string[] replies) : IAiClient
    {
        public List<AiRequest> Asked { get; } = [];

        public string Description => "Fake AI";

        public Task<AiAnswer> AskAsync(AiRequest request, CancellationToken cancellationToken)
        {
            Asked.Add(request);
            return Task.FromResult(new AiAnswer(replies[Math.Min(Asked.Count, replies.Length) - 1], "Fake model", 1200, 80, 0.006m));
        }

        public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<string>>(["fake-1"]);
    }

    /// <summary>
    /// "How do I compare two folders?" (5 December 2026): looked up in the built-in user guide, the section goes with the
    /// question, the answer offers the command and its source.
    /// </summary>
    [AvaloniaFact]
    public async Task The_assistant_answers_how_to_questions_from_the_user_guide()
    {
        var vm = await AssistantAsync();
        var fake = new QueuedAi(
            Plan("howTo", "\"topic\": \"synchronize directories compare two folders\""),
            """{ "answer": "Tools > Synchronize directories compares the two folders.", "sections": [1], "command": "nc_SyncDirs" }""");
        vm.Ai.ClientOverride = () => fake;
        await vm.AskAssistantAsync("iki klasörü nasıl karşılaştırırım?");

        Assert.Equal(2, fake.Asked.Count);
        Assert.Contains("Question: iki klasörü nasıl karşılaştırırım?", fake.Asked[1].User, StringComparison.Ordinal);
        Assert.Contains("[1] Tools › Synchronize directories", fake.Asked[1].User, StringComparison.Ordinal);
        Assert.Contains("nc_SyncDirs: Synchronize directories", fake.Asked[1].User, StringComparison.Ordinal);
        var message = vm.Assistant.Messages.Last();
        Assert.Equal("Tools > Synchronize directories compares the two folders.", message.Text);
        Assert.Equal("Synchronize directories", message.Actions[0].Text);
        Assert.True(message.Actions[0].Primary);
        var guide = Assert.Single(message.Actions, a => a.Text.StartsWith("Guide: ", StringComparison.Ordinal));
        Assert.Equal("Guide: Synchronize directories", guide.Text);

        await guide.Run();
        var shown = _fx.Dialogs.LastLister!.Files.Single();
        Assert.EndsWith(".md", shown.Name, StringComparison.Ordinal);
        Assert.Contains("Compare by", await File.ReadAllTextAsync(shown.Path.ToDisplayString()), StringComparison.Ordinal);

        // a section in Turkish when the program is (the same index in the Turkish guide)
        var english = Services.Guides.English.Sections.First(s => s.Guide == "tools" && s.Title == "Synchronize directories");
        var turkish = Services.Guides.In(english, "tr");
        Assert.Equal("tools", turkish.Guide);
        Assert.NotEqual(english.Title, turkish.Title);
        Assert.Equal(english.Anchor, Services.Guides.In(english, "en").Anchor);
    }

    /// <summary>Every shipped guide is built in, and the Turkish ones have as many sections as the English ones.</summary>
    [AvaloniaFact]
    public void The_user_guides_are_built_in_with_their_turkish_sections()
    {
        var english = Services.Guides.English.Sections;
        var root = RepositoryRoot();
        var guides = Directory.GetFiles(Path.Combine(root, "docs", "guide"), "*.md").Select(Path.GetFileNameWithoutExtension).ToList();
        Assert.Equal(guides.Order(StringComparer.Ordinal), english.Select(s => s.Guide).Distinct().Order(StringComparer.Ordinal));
        foreach (var section in english.Where(s => s.Index == 0))
        {
            Assert.NotEqual(section, Services.Guides.In(section, "tr"));
        }
    }

    [AvaloniaFact]
    public async Task The_assistant_selects_by_conditions_and_changes_nothing()
    {
        var vm = await AssistantAsync();
        Setup(_fx.L());
        await vm.Left.RefreshAsync();
        vm.Ai.ClientOverride = () => new FakeAi(Plan("select", "\"extensions\": [\"exe\"], \"kindName\": \"Installers\", \"olderThanDays\": 365"));
        await vm.AskAssistantAsync("select installers older than a year");

        var sent = _fx.Dialogs.AiSent.Single();
        Assert.Contains("Request: select installers older than a year", sent, StringComparison.Ordinal);
        Assert.Contains("old setup.exe | ", sent, StringComparison.Ordinal);
        Assert.Equal(["old setup.exe"], vm.Left.MarkedFullNames());
        var card = vm.Assistant.Messages.Last().Card!;
        Assert.Equal(Services.AssistantCardStatus.Info, card.Status);
        Assert.Contains(card.Actions, a => a.Text == "Move...");
        Assert.True(File.Exists(_fx.L("old setup.exe")));

        // a condition taken away: the newer one matches too
        await vm.WidenCardAsync(card, "0:older");
        Assert.Equal(2, card.Files.Count);
        Assert.Equal(2, vm.Left.MarkedFullNames().Count);
    }

    /// <summary>
    /// "Copy the biggest file to the other panel", then "make a copy of the file in the same folder" (5 December 2026):
    /// the largest file, not the one under the cursor; the follow-up sees the conversation and duplicates in place.
    /// </summary>
    [AvaloniaFact]
    public async Task The_biggest_file_is_copied_and_a_named_file_is_duplicated_in_its_folder()
    {
        var vm = await AssistantAsync();
        Setup(_fx.L());
        File.WriteAllText(_fx.L("windows.iso"), new string('x', 9000));
        await vm.Left.RefreshAsync();
        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L()), "My Photo.jpg"); // the cursor elsewhere, as in the report

        // the model sets useSelection too: pick wins
        vm.Ai.ClientOverride = () => new FakeAi(Plan("copy", "\"useSelection\": true, \"pick\": \"largest\", \"pickCount\": 1, \"destination\": \"other\""));
        await vm.AskAssistantAsync("copy the biggest file to the other panel");
        var card = vm.Assistant.Pending!;
        Assert.Equal(["windows.iso"], card.Files.Select(f => f.Name));
        Assert.Equal(_fx.R(), card.Target!.Path);
        vm.CancelCard(card);

        // the follow-up: the earlier turns go with it, the file by its name, a copy beside it
        vm.Ai.ClientOverride = () => new FakeAi(Plan("copy", "\"names\": [\"windows.iso\"], \"destination\": \"same\""));
        await vm.AskAssistantAsync("make a copy of the file in the same folder");
        var sent = _fx.Dialogs.AiSent.Last();
        Assert.Contains("Earlier in this conversation:", sent, StringComparison.Ordinal);
        Assert.Contains("User: copy the biggest file to the other panel", sent, StringComparison.Ordinal);
        Assert.Contains("windows.iso", sent[..sent.IndexOf("Request:", StringComparison.Ordinal)], StringComparison.Ordinal);
        Assert.DoesNotContain("make a copy of the file", sent[..sent.IndexOf("Request:", StringComparison.Ordinal)], StringComparison.Ordinal);

        var copy = vm.Assistant.Pending!;
        Assert.Equal(["windows.iso"], copy.Files.Select(f => f.Name));
        Assert.Equal(_fx.L(), copy.Target!.Path);
        await vm.RunCardAsync(copy);
        Assert.Equal(Services.AssistantCardStatus.Done, copy.Status);
        Assert.True(File.Exists(_fx.L("windows (2).iso")));
        Assert.False(File.Exists(_fx.R("windows.iso")));
    }

    /// <summary>"The pdf files created in the last 3 days and the dmg files over 15 MB" (5 December 2026): two groups, "or" on the card.</summary>
    [AvaloniaFact]
    public async Task Two_groups_of_conditions_select_the_files_of_either()
    {
        var (w, vm) = await _fx.OpenAsync();
        vm.Settings.AiEnabled = true;
        vm.ApplyOperationSettings();
        var now = DateTime.Now;
        vm.AssistantNow = () => now;
        void Make(string name, long size, int createdDaysAgo, int changedDaysAgo)
        {
            var path = _fx.L(name);
            using (var stream = File.Create(path))
            {
                stream.SetLength(size);
            }
            File.SetCreationTime(path, now.AddDays(-createdDaysAgo));
            File.SetLastWriteTime(path, now.AddDays(-changedDaysAgo));
        }
        Make("new.pdf", 1000, 1, 1);
        Make("old.pdf", 1000, 30, 2); // made long ago, changed lately: not "created in the last 3 days"
        Make("big.dmg", 20 << 20, 90, 90);
        Make("small.dmg", 1 << 20, 1, 1);
        await vm.Left.RefreshAsync();
        var groups = """
            "groups": [
              { "dateField": "created", "extensions": ["pdf"], "newerThanDays": 3 },
              { "dateField": "modified", "extensions": ["dmg"], "minSizeBytes": 15728640 } ]
            """;
        vm.Ai.ClientOverride = () => new FakeAi(Plan("select", groups));
        await vm.AskAssistantAsync("dizinde son 3 gün içerisinde oluşturulan pdf dosyalarını ve 15 mb üzerindeki dmg dosyalarını seç");

        Assert.Equal(["big.dmg", "new.pdf"], vm.Left.MarkedFullNames().Order());
        var card = vm.Assistant.Messages.Last().Card!;
        Assert.Equal(2, card.Plan.Criteria.Groups.Count);
        Assert.Null(card.Note); // local files have their creation dates

        w.Assistant!.Render();
        await SettleAsync(2);
        var texts = w.Assistant.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
        Assert.Contains("or", texts);
        Assert.Contains(texts, t => t is not null && t.Contains("pdf", StringComparison.Ordinal));
        if (Environment.GetEnvironmentVariable("FM_SCREENSHOT_DIR") is { Length: > 0 } shots)
        {
            w.CaptureRenderedFrame()!.SavePng(Path.Combine(shots, "assistant-two-groups.png"));
        }

        // one condition less in the second group: the small dmg too
        await vm.WidenCardAsync(card, "1:min");
        Assert.Equal(["big.dmg", "new.pdf", "small.dmg"], vm.Left.MarkedFullNames().Order());
    }

    [AvaloniaFact]
    public async Task A_move_waits_for_the_user_runs_and_is_undone()
    {
        var vm = await AssistantAsync();
        Setup(_fx.L());
        await vm.Left.RefreshAsync();
        vm.Ai.ClientOverride = () => new FakeAi(Plan("move", "\"extensions\": [\"exe\"], \"destination\": \"other\""));
        await vm.AskAssistantAsync("move the installers to the other panel");
        var card = vm.Assistant.Pending!;
        Assert.Equal(2, card.Files.Count);
        Assert.Equal(_fx.R(), card.Target!.Path);
        Assert.True(File.Exists(_fx.L("old setup.exe"))); // nothing yet

        await vm.RunCardAsync(card);
        Assert.Equal(Services.AssistantCardStatus.Done, card.Status);
        Assert.True(File.Exists(_fx.R("old setup.exe")));
        Assert.False(File.Exists(_fx.L("old setup.exe")));
        Assert.NotNull(card.Undo);

        await vm.UndoCardAsync(card);
        Assert.Equal(Services.AssistantCardStatus.Undone, card.Status);
        Assert.True(File.Exists(_fx.L("old setup.exe")));
        Assert.False(File.Exists(_fx.R("old setup.exe")));
    }

    [AvaloniaFact]
    public async Task Rename_zip_and_a_cancelled_delete()
    {
        var vm = await AssistantAsync();
        Setup(_fx.L());
        await vm.Left.RefreshAsync();
        vm.Ai.ClientOverride = () => new FakeAi(Plan("rename", "\"nameContains\": \"Photo\", \"renameKind\": \"replace\", \"renameFind\": \" \", \"renameReplace\": \"-\""));
        await vm.AskAssistantAsync("replace spaces with dashes in My Photo");
        var rename = vm.Assistant.Pending!;
        Assert.Equal("My-Photo.jpg", rename.NewName!(rename.Files.Single()));
        await vm.RunCardAsync(rename);
        Assert.True(File.Exists(_fx.L("My-Photo.jpg")));
        await vm.UndoCardAsync(rename);
        Assert.True(File.Exists(_fx.L("My Photo.jpg")));

        vm.Ai.ClientOverride = () => new FakeAi(Plan("zip", "\"extensions\": [\"exe\"], \"name\": \"installers\""));
        await vm.AskAssistantAsync("zip the installers as installers");
        var zip = vm.Assistant.Pending!;
        Assert.Equal("installers.zip", zip.Name);
        await vm.RunCardAsync(zip);
        Assert.True(File.Exists(_fx.L("installers.zip")));
        await vm.UndoCardAsync(zip);
        Assert.False(File.Exists(_fx.L("installers.zip")));

        vm.Ai.ClientOverride = () => new FakeAi(Plan("delete", "\"extensions\": [\"exe\"]"));
        await vm.AskAssistantAsync("delete the installers");
        var delete = vm.Assistant.Pending!;
        vm.CancelCard(delete);
        Assert.Equal(Services.AssistantCardStatus.Cancelled, delete.Status);
        Assert.True(File.Exists(_fx.L("old setup.exe")));
        Assert.Empty(vm.Left.MarkedFullNames());
    }

    [AvaloniaFact]
    public async Task Only_risky_changes_wait_when_the_settings_say_so()
    {
        var vm = await AssistantAsync();
        vm.Settings.AiAssistantAsksEveryChange = false;
        vm.Ai.ClientOverride = () => new FakeAi(Plan("newFolder", "\"name\": \"Reports\""));
        await vm.AskAssistantAsync("make a folder called Reports");
        var card = vm.Assistant.Messages.Last().Card!;
        Assert.Equal(Services.AssistantCardStatus.Done, card.Status); // ran at once
        Assert.True(Directory.Exists(_fx.L("Reports")));
        await vm.UndoCardAsync(card);
        Assert.False(Directory.Exists(_fx.L("Reports")));

        File.WriteAllText(_fx.L("x.tmp"), "x");
        await vm.Left.RefreshAsync();
        vm.Ai.ClientOverride = () => new FakeAi(Plan("delete", "\"extensions\": [\"tmp\"]"));
        await vm.AskAssistantAsync("delete the tmp files");
        Assert.Equal(Services.AssistantCardStatus.Pending, vm.Assistant.Messages.Last().Card!.Status); // deleting still waits
    }

    private static Button? AssistantToolbarButton(Views.MainWindow w) =>
        w.GetLogicalDescendants().OfType<Button>().FirstOrDefault(b => b.Tag is Core.Config.ButtonDefinition { Command: "nc_ToggleAssistant" });

    [AvaloniaFact]
    public async Task The_toolbar_button_opens_the_panel_and_the_panel_takes_the_requests()
    {
        var (w, vm) = await _fx.OpenAsync();
        await SettleAsync(2);
        var button = AssistantToolbarButton(w);
        Assert.NotNull(button); // in the default bar
        Assert.False(button.IsVisible); // AI off: hidden
        Assert.False(w.FindControl<Border>("AssistantHost")!.IsVisible);
        await vm.ExecuteAsync("nc_ToggleAssistant");
        Assert.False(vm.AssistantOpen);
        Assert.Contains("Configuration > Operation > AI", _fx.Dialogs.Messages.Last(), StringComparison.Ordinal);

        vm.Settings.AiEnabled = true;
        vm.ApplyOperationSettings();
        await SettleAsync(2);
        Assert.True(button.IsVisible);
        button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await WaitUntilAsync(() => vm.AssistantOpen);
        await SettleAsync(2);
        Assert.True(w.FindControl<Border>("AssistantHost")!.IsVisible);
        Assert.True(button.IsSet(Button.BackgroundProperty)); // marked while the panel is open
        var panel = w.Assistant!;
        panel.Render();
        Assert.Contains(panel.Buttons, b => b.Content is StackPanel s && s.Children.OfType<TextBlock>().Any(t => t.Text == "What are the biggest files here?"));

        // the requests go in the panel's own box; the command line stays a command line
        var commandLine = w.FindControl<TextBox>("CommandLine")!;
        Assert.StartsWith("Type a command", commandLine.PlaceholderText, StringComparison.Ordinal);
        vm.Ai.ClientOverride = () => new FakeAi("""{ "intent": "answer", "reply": "There are 4 files." }""");
        await vm.ExecuteAsync("nc_AskAssistant"); // Ctrl+K: the panel's box
        panel.InputText = "how many files are here?";
        await panel.SendAsync();
        Assert.Contains(vm.Assistant.Messages, m => m.Text == "There are 4 files.");
        Assert.Equal(string.Empty, panel.InputText);
        Assert.Equal(string.Empty, vm.CommandLineText);

        // the box can be made higher, within limits
        panel.InputHeight = 250;
        Assert.Equal(250, panel.InputHeight);
        panel.InputHeight = 5000;
        Assert.Equal(420, panel.InputHeight);

        // the assistant turned off (the AI still on): the button and the panel go
        vm.Settings.AiAssistantEnabled = false;
        vm.ApplyOperationSettings();
        await SettleAsync(2);
        Assert.False(button.IsVisible);
        Assert.False(w.FindControl<Border>("AssistantHost")!.IsVisible);
        Assert.True(vm.AiOffered); // the other AI features stay
    }

    [AvaloniaFact]
    public async Task Conversations_are_kept_and_shown_in_the_history()
    {
        var (w, vm) = await _fx.OpenAsync();
        vm.Settings.AiEnabled = true;
        vm.ApplyOperationSettings();
        vm.AssistantHistory.Clear();
        vm.Ai.ClientOverride = () => new FakeAi("""{ "intent": "answer", "reply": "Four files." }""");
        await vm.AskAssistantAsync("how many files?");
        File.WriteAllText(_fx.L("x.tmp"), "x");
        await vm.Left.RefreshAsync();
        vm.Ai.ClientOverride = () => new FakeAi("""{ "intent": "delete", "reply": "Deleting the tmp files.", "extensions": ["tmp"] }""");
        await vm.AskAssistantAsync("delete the tmp files");
        vm.CancelCard(vm.Assistant.Pending!);

        var kept = Assert.Single(vm.AssistantHistory.Conversations);
        Assert.Equal("how many files?", kept.Title);
        Assert.Contains(kept.Lines, l => !l.FromUser && l.Text == "Four files.");
        Assert.Contains(kept.Lines, l => !l.FromUser && l.Text.Contains("Cancelled", StringComparison.Ordinal));
        var file = Path.Combine(_fx.Root, "settings", "assistant", "history.json");
        vm.AssistantHistory.Flush(); // written a second later, on a worker
        Assert.Contains("how many files?", File.ReadAllText(file), StringComparison.Ordinal);

        vm.NewAssistantConversation();
        vm.Ai.ClientOverride = () => new FakeAi("""{ "intent": "answer", "reply": "Yes." }""");
        await vm.AskAssistantAsync("is it Friday?");
        Assert.Equal(["is it Friday?", "how many files?"], vm.AssistantHistory.Conversations.Select(c => c.Title));

        // the panel's History button lists them; a click reads one back
        await vm.ExecuteAsync("nc_ToggleAssistant");
        await SettleAsync(2);
        var panel = w.Assistant!;
        panel.Buttons.Single(b => ToolTip.GetTip(b) as string == "Conversation history").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.True(panel.ShowingHistory);
        var older = panel.Buttons.Single(b => b.Content is StackPanel s && s.Children.OfType<TextBlock>().Any(t => t.Text == "how many files?"));
        older.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.Contains("Four files.", panel.Texts);

        // not kept while the setting is off
        vm.Settings.AiAssistantKeepsHistory = false;
        vm.NewAssistantConversation();
        await vm.AskAssistantAsync("not kept");
        Assert.DoesNotContain(vm.AssistantHistory.Conversations, c => c.Title == "not kept");
        vm.AssistantHistory.Clear();
    }

    [AvaloniaFact]
    public async Task The_assistant_options_are_disabled_while_the_AI_is_off()
    {
        var settings = new Core.Config.AppSettings();
        SettingsView.StartAt = (SettingsView.AiPage, "AI");
        var window = _fx.Track(new SettingsWindow(settings, () => { }, []));
        window.Show();
        await SettleAsync(4);
        CheckBox Box(string text) => window.GetLogicalDescendants().OfType<CheckBox>().Single(c => Equals(c.Content, text));
        Assert.False(Box("Offer the assistant").IsEffectivelyEnabled);
        Assert.False(Box("Keep the conversation history").IsEffectivelyEnabled);
        Box("Offer the AI features").IsChecked = true;
        await SettleAsync();
        Assert.True(Box("Offer the assistant").IsEffectivelyEnabled);
        Assert.True(Box("Preview in the panels").IsEffectivelyEnabled);
    }

    [AvaloniaFact]
    public async Task A_question_mark_line_typed_in_the_window_asks_and_does_not_open_the_terminal()
    {
        var (w, vm) = await _fx.OpenAsync();
        vm.Settings.AiEnabled = true;
        vm.ApplyOperationSettings();
        vm.Ai.ClientOverride = () => new FakeAi("""{ "kind": "shell", "command": "dir", "explanation": "Lists the files." }""");
        vm.CommandLineText = "? list the files";
        w.FindControl<TextBox>("CommandLine")!.Focus();
        UiFixture.Press(w, Avalonia.Input.Key.Enter);
        await WaitUntilAsync(() => _fx.Dialogs.AiCommands.Count == 1);
        Assert.Equal("dir", vm.CommandLineText); // put on the line, not run in the terminal
        Assert.False(w.FindControl<Border>("TerminalHost")!.IsVisible);
    }

    /// <summary>Records one second of silence, or what the test sets.</summary>
    private sealed class FakeRecorder : NextCommander.Platform.Audio.IAudioRecorder
    {
        public string Name => "Fake";

        public bool IsRecording { get; private set; }

        public int Cancelled { get; private set; }

        public byte[] Recording { get; set; } = NextCommander.Platform.Audio.Wav.FromPcm(new byte[32000]);

        public void Start() => IsRecording = true;

        public Task<byte[]> StopAsync()
        {
            IsRecording = false;
            return Task.FromResult(Recording);
        }

        public void Cancel()
        {
            IsRecording = false;
            Cancelled++;
        }

        public void Dispose()
        {
        }
    }

    [AvaloniaFact]
    public async Task The_microphone_writes_speech_into_the_box_after_asking()
    {
        var recorder = new FakeRecorder();
        var previous = Views.AssistantPanel.RecorderFactory;
        Views.AssistantPanel.RecorderFactory = () => recorder;
        try
        {
            var (w, vm) = await _fx.OpenAsync();
            vm.Settings.AiEnabled = true;
            vm.Settings.AiProvider = AiProvider.DeepSeek; // no speech
            vm.ApplyOperationSettings();
            await vm.ExecuteAsync("nc_ToggleAssistant");
            await SettleAsync(2);
            var panel = w.Assistant!;
            Button Mic() => panel.Buttons.Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Speak");
            panel.Render();
            Assert.False(Mic().IsVisible);

            var ai = new FakeAi("unused") { Spoken = "move the old installers" };
            vm.Ai.ClientOverride = () => ai;
            panel.Render();
            Assert.True(Mic().IsVisible);

            // the microphone sits above the send button, in the same column
            await SettleAsync(3);
            var send = panel.Buttons.Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Send");
            var micAt = Mic().TranslatePoint(new Avalonia.Point(0, 0), panel)!.Value;
            var sendAt = send.TranslatePoint(new Avalonia.Point(0, 0), panel)!.Value;
            Assert.True(micAt.Y + Mic().Bounds.Height <= sendAt.Y, $"mic {micAt}, send {sendAt}");
            Assert.Equal(micAt.X, sendAt.X, 1);
            if (Environment.GetEnvironmentVariable("FM_SCREENSHOT_DIR") is { Length: > 0 } shots)
            {
                w.CaptureRenderedFrame()!.SavePng(Path.Combine(shots, "assistant-input.png"));
            }

            // speaking: the recording, asked about (how long, where to), written into the box, not sent
            panel.InputText = "please";
            await panel.ToggleRecordingAsync();
            Assert.True(panel.IsRecording);
            await panel.ToggleRecordingAsync();
            Assert.False(panel.IsRecording);
            Assert.Equal("please move the old installers", panel.InputText);
            Assert.Contains("(1 s) goes to Fake AI", _fx.Dialogs.ConfirmMessages.Last(), StringComparison.Ordinal);
            Assert.Single(ai.Heard);
            Assert.DoesNotContain(vm.Assistant.Messages, m => m.FromUser);

            // said no: nothing written; Esc while recording: thrown away, nothing asked
            _fx.Dialogs.ConfirmAnswer = false;
            await panel.ToggleRecordingAsync();
            await panel.ToggleRecordingAsync();
            Assert.Single(ai.Heard);
            Assert.Equal("please move the old installers", panel.InputText);
            _fx.Dialogs.ConfirmAnswer = true;
            var asked = _fx.Dialogs.ConfirmMessages.Count;
            await panel.ToggleRecordingAsync();
            panel.CancelRecording();
            Assert.Equal(1, recorder.Cancelled);
            Assert.Equal(asked, _fx.Dialogs.ConfirmMessages.Count);

            // too short to be speech: not sent
            recorder.Recording = NextCommander.Platform.Audio.Wav.FromPcm(new byte[1000]);
            await panel.ToggleRecordingAsync();
            await panel.ToggleRecordingAsync();
            Assert.Single(ai.Heard);
        }
        finally
        {
            Views.AssistantPanel.RecorderFactory = previous;
        }
    }

    /// <summary>The repository's root, from this source file's place: the test may be built outside the repository.</summary>
    private static string RepositoryRoot([System.Runtime.CompilerServices.CallerFilePath] string source = "")
    {
        var root = Path.GetDirectoryName(source)!;
        while (!File.Exists(Path.Combine(root, "Directory.Packages.props")))
        {
            root = Path.GetDirectoryName(root) ?? throw new InvalidOperationException("Repository root not found.");
        }
        return root;
    }
}
