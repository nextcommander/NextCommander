using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using NextCommander.App.Views.Dialogs;
using NextCommander.App.Views.Tools;
using NextCommander.Core.Ai;
using NextCommander.Core.Config;
using NextCommander.Core.Vfs;
using static NextCommander.App.Tests.UiFixture;

namespace NextCommander.App.Tests;

/// <summary>The AI features (user's request, 28 November 2026): a rename rule in words, Explain on a connection error, the settings page.</summary>
[Collection("Appearance")]
public sealed class AiUiTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose()
    {
        SettingsView.StartAt = null;
        SettingsView.AiKeySaved = null;
        SettingsView.TestAi = null;
        _fx.Dispose();
    }

    /// <summary>Answers every question with one text and keeps the questions.</summary>
    private sealed class FakeAi(string reply) : IAiClient
    {
        public List<AiRequest> Asked { get; } = [];

        public string Description => "Fake AI";

        public Task<AiAnswer> AskAsync(AiRequest request, CancellationToken cancellationToken)
        {
            Asked.Add(request);
            return Task.FromResult(new AiAnswer(reply, "Fake model", 1200, 80, 0.006m));
        }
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
        foreach (var label in new[] { "Offer the AI features", "Service", "Model", "API key", "Address", "Test the service" })
        {
            Assert.Contains(label, window.VisibleLabels);
        }

        var keyBox = window.GetLogicalDescendants().OfType<TextBox>().Single(t => t.PasswordChar == '•');
        Assert.Equal("sk-ant-...", keyBox.PlaceholderText);
        keyBox.Text = "sk-ant-secret";
        window.GetLogicalDescendants().OfType<CheckBox>().Single(c => Equals(c.Content, "Offer the AI features")).IsChecked = true;
        await SettleAsync();
        Assert.True(window.IsDirty);

        var test = window.GetLogicalDescendants().OfType<Button>().Single(b => Equals(b.Content, "Test"));
        test.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await SettleAsync(2);
        Assert.Equal("sk-ant-secret", tested!.AiApiKeyChange); // the typed key, before Apply
        Assert.Contains(window.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text == "✓ It works");

        window.Apply();
        Assert.True(settings.AiEnabled);
        Assert.Equal("sk-ant-secret", settings.AiApiKeyChange);
        Assert.DoesNotContain("sk-ant-secret", System.Text.Json.JsonSerializer.Serialize(settings, SettingsStore.JsonOptions), StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task The_main_window_moves_a_typed_key_to_the_password_store()
    {
        var (_, vm) = await _fx.OpenAsync();
        var secrets = new NextCommander.Platform.SecretStore(Path.Combine(_fx.Root, "secrets"));
        vm.Remote = new Services.RemoteSession(vm.Settings, secrets, _fx.Dialogs);
        vm.Settings.AiApiKeyChange = "sk-ant-moved";
        vm.ApplyOperationSettings();
        Assert.Null(vm.Settings.AiApiKeyChange);
        await WaitUntilAsync(() => secrets.Contains(Services.AiService.ClaudeKeySecretId));
        Assert.Equal("Claude (Claude Opus 5.5)", (await vm.Ai.ClientAsync()).Description); // the saved key is used

        vm.Settings.AiApiKeyChange = string.Empty; // Forget
        vm.ApplyOperationSettings();
        await WaitUntilAsync(() => !secrets.Contains(Services.AiService.ClaudeKeySecretId));
    }
}
