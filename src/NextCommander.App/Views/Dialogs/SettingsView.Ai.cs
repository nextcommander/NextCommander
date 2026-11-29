using Avalonia.Controls;
using Avalonia.Layout;
using NextCommander.Core.Ai;
using NextCommander.Core.Config;

namespace NextCommander.App.Views.Dialogs;

/// <summary>
/// The AI page (user's request, 28 November 2026): on / off, the service (Claude API or Ollama), the Claude model and
/// its API key (to the password store), Ollama's address and model, and a test of the service.
/// </summary>
public sealed partial class SettingsView
{
    internal const string AiPage = "Operation/AI";

    /// <summary>Whether a Claude API key is saved in the password store (set by the main window).</summary>
    public static Func<bool>? AiKeySaved { get; set; }

    /// <summary>Tests the service of the working settings (a typed key: <see cref="AppSettings.AiApiKeyChange"/>); a message (set by the main window).</summary>
    public static Func<AppSettings, Task<string>>? TestAi { get; set; }

    private static IEnumerable<SettingItem> AiItems()
    {
        const string page = AiPage;
        yield return Bool(page, "AI", "Offer the AI features",
            "A rename rule described in words (Multi-Rename) and \"Explain\" in a connection's error. Off: nothing is ever sent. Before every request the text that leaves the computer is shown, to send or to cancel.",
            s => s.AiEnabled, (s, v) => s.AiEnabled = v);
        // the assistant under the AI features: disabled while they are off (user's request, 29 November 2026)
        yield return Bool(page, "AI", "Offer the assistant",
            "A panel at the right (Ctrl+Shift+I, Ctrl+K, its toolbar button) that does what you ask in words; it shows every change in a card first and can undo it.",
            s => s.AiAssistantEnabled, (s, v) => s.AiAssistantEnabled = v, indent: true);
        yield return Choice(page, "AI", "Ask before",
            "When the assistant waits for you before running a change.",
            [("Every change to files (recommended)", true), ("Only deleting, moving and replacing files", false)],
            s => s.AiAssistantAsksEveryChange, (s, v) => s.AiAssistantAsksEveryChange = v) with { Indent = true };
        yield return Bool(page, "AI", "Preview in the panels", "The files a request will touch are marked in the panel before it runs.",
            s => s.AiAssistantPreview, (s, v) => s.AiAssistantPreview = v, indent: true);
        yield return Bool(page, "AI", "Keep the conversation history",
            "The assistant's conversations are kept on this computer (assistant/history.json in the settings folder) and shown by its History button.",
            s => s.AiAssistantKeepsHistory, (s, v) => s.AiAssistantKeepsHistory = v, indent: true);
        yield return Choice(page, "AI", "Service", "The Claude API (an account and API key at console.anthropic.com), or a model on this computer through Ollama (nothing leaves it).",
            [("Claude API", AiProvider.Claude), ("Ollama (local model)", AiProvider.Ollama)], s => s.AiProvider, (s, v) => s.AiProvider = v);
        yield return Choice(page, "Claude", "Model", "Prices per million tokens in / out; one request here uses a few thousand tokens.",
            [.. AiModels.Claude.Select(m => ($"{m.Name} (${m.Input:0.##} / ${m.Output:0.##})", m.Id))], s => s.AiClaudeModel, (s, v) => s.AiClaudeModel = v);
        yield return new SettingItem(page, "Claude", "API key",
            "Kept in the password store. Empty: the ANTHROPIC_API_KEY environment variable, when it is set.", (s, changed) =>
            {
                var saved = AiKeySaved?.Invoke() == true;
                var box = new TextBox
                {
                    PasswordChar = '•', MinWidth = 360, MaxWidth = 560, Text = s.AiApiKeyChange,
                    PlaceholderText = saved ? "saved (type to change)" : "sk-ant-...",
                };
                var forget = new Button { Content = "Forget", VerticalAlignment = VerticalAlignment.Center, IsEnabled = saved };
                box.TextChanged += (_, _) =>
                {
                    s.AiApiKeyChange = string.IsNullOrEmpty(box.Text) ? null : box.Text.Trim();
                    changed();
                };
                forget.Click += (_, _) =>
                {
                    box.Text = null;
                    s.AiApiKeyChange = string.Empty; // removed from the store with Apply / OK
                    box.PlaceholderText = "sk-ant-...";
                    forget.IsEnabled = false;
                    changed();
                };
                var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                row.Children.AddRange([box, forget]);
                return row;
            }, (from, to) => to.AiApiKeyChange = from.AiApiKeyChange);
        yield return Text(page, "Ollama", "Address", null, s => s.AiOllamaUrl, (s, v) => s.AiOllamaUrl = v ?? AiModels.DefaultOllamaUrl, AiModels.DefaultOllamaUrl);
        yield return Text(page, "Ollama", "Model", "The name of a model pulled with \"ollama pull\", for example llama3.2 or qwen2.5.",
            s => s.AiOllamaModel, (s, v) => s.AiOllamaModel = v ?? string.Empty, "llama3.2");
        yield return new SettingItem(page, "Test", "Test the service",
            "Sends one short fixed question (no file names, no logs) and shows the answer and what it used.", (s, _) =>
            {
                var result = new TextBlock { TextWrapping = Avalonia.Media.TextWrapping.Wrap, MaxWidth = 560, VerticalAlignment = VerticalAlignment.Center, Classes = { "noloc" } };
                var test = new Button { Content = "Test", VerticalAlignment = VerticalAlignment.Center, IsEnabled = TestAi is not null };
                test.Click += async (_, _) =>
                {
                    test.IsEnabled = false;
                    result.Text = Core.Localization.Localizer.T("Asking ...");
                    try
                    {
                        result.Text = await TestAi!(s);
                    }
                    finally
                    {
                        test.IsEnabled = true;
                    }
                };
                var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
                row.Children.AddRange([test, result]);
                return row;
            }, (_, _) => { });
    }
}
