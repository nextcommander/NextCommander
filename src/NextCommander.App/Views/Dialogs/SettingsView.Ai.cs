using Avalonia.Controls;
using Avalonia.Layout;
using NextCommander.Core.Ai;
using NextCommander.Core.Config;

namespace NextCommander.App.Views.Dialogs;

/// <summary>
/// The AI page (user's requests, 28 and 29 November 2026): on / off with the assistant's options, the service (Claude,
/// OpenAI, Gemini, DeepSeek, Mistral, Groq, xAI, OpenRouter, Ollama or any OpenAI-compatible address) with its model
/// (listed from the service or typed), its API key (to the password store, one per service) and address, and a test.
/// </summary>
public sealed partial class SettingsView
{
    internal const string AiPage = "Operation/AI";

    /// <summary>Whether a service's API key is saved in the password store, by its secret id (set by the main window).</summary>
    public static Func<string, bool>? AiKeySaved { get; set; }

    /// <summary>Tests the service of the working settings (typed keys: <see cref="AppSettings.AiApiKeyChanges"/>); a message (set by the main window).</summary>
    public static Func<AppSettings, Task<string>>? TestAi { get; set; }

    /// <summary>The models of the service of the working settings (Get the models; set by the main window).</summary>
    public static Func<AppSettings, Task<IReadOnlyList<string>>>? ListAiModels { get; set; }

    /// <summary>The size of the search by meaning's index: files, text parts (set by the main window).</summary>
    public static Func<(int Files, int Chunks)>? SemanticIndexSize { get; set; }

    /// <summary>What the search by meaning's background index is doing (set by the main window).</summary>
    public static Func<string>? SemanticStatus { get; set; }

    /// <summary>Forgets the search by meaning's index (set by the main window).</summary>
    public static Action? ClearSemanticIndex { get; set; }

    private static IEnumerable<SettingItem> AiItems()
    {
        const string page = AiPage;
        yield return Bool(page, "AI", "Offer the AI features",
            "A rename rule described in words (Multi-Rename) and \"Explain\" in a connection's error. Off: nothing is ever sent.",
            s => s.AiEnabled, (s, v) => s.AiEnabled = v);
        // user's request, 5 December 2026: the window of what is sent can be turned off
        yield return Bool(page, "AI", "Show what is sent before every request",
            "The text that leaves the computer (for speech, the recording's length) is shown first, to send or to cancel. Off: requests are sent at once.",
            s => s.AiShowsWhatIsSent, (s, v) => s.AiShowsWhatIsSent = v, indent: true);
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
        yield return ServiceItem(page);
        yield return SpeechItem(page);
        yield return MeaningItem(page);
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

    /// <summary>
    /// The service and what it needs, in one group whose rows follow the chosen service: the model (typed, or picked from
    /// the list Get the models reads from the service), the API key (one per service, to the password store; Get a key...
    /// opens where it is made; none for Ollama, optional for the custom address) and the address (Ollama, custom).
    /// </summary>
    private static SettingItem ServiceItem(string page) => new(page, "Service", "Service",
        "Claude, OpenAI, Gemini, DeepSeek, Mistral, Groq, xAI and OpenRouter need an account and an API key of their own; Ollama runs a model on this computer (nothing leaves it); \"Other\" is any OpenAI-compatible server.",
        (s, changed) =>
        {
            var services = AiProviders.All;
            var combo = new ComboBox { ItemsSource = services.Select(p => p.Name).ToList(), MinWidth = 300 }; // brand names have no keys: they stay
            Avalonia.Automation.AutomationProperties.SetName(combo, "Service");
            var model = new AutoCompleteBox { MinWidth = 300, MaxWidth = 420, MinimumPrefixLength = 0, FilterMode = AutoCompleteFilterMode.Contains, Classes = { "noloc" } };
            Avalonia.Automation.AutomationProperties.SetName(model, "Model");
            var getModels = new Button { Content = "Get the models", VerticalAlignment = VerticalAlignment.Center, IsEnabled = ListAiModels is not null };
            var modelStatus = new TextBlock { FontSize = 12, Opacity = 0.7, TextWrapping = Avalonia.Media.TextWrapping.Wrap, MaxWidth = 420, VerticalAlignment = VerticalAlignment.Center, Classes = { "noloc" } };
            var key = new TextBox { PasswordChar = '•', MinWidth = 300, MaxWidth = 420 };
            Avalonia.Automation.AutomationProperties.SetName(key, "API key");
            var forget = new Button { Content = "Forget", VerticalAlignment = VerticalAlignment.Center };
            var getKey = new Button { Content = "Get a key...", VerticalAlignment = VerticalAlignment.Center };
            var address = new TextBox { MinWidth = 300, MaxWidth = 420, Classes = { "noloc" } };
            Avalonia.Automation.AutomationProperties.SetName(address, "Address");
            var speech = new TextBox { MinWidth = 300, MaxWidth = 420, Classes = { "noloc" } };
            Avalonia.Automation.AutomationProperties.SetName(speech, "Speech model");
            var keyHint = new TextBlock { FontSize = 12, Opacity = 0.65, TextWrapping = Avalonia.Media.TextWrapping.Wrap, MaxWidth = 520 };

            static Control Row(string label, params Control[] controls)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                row.Children.Add(new TextBlock { Text = label, Width = 90, VerticalAlignment = VerticalAlignment.Center });
                row.Children.AddRange(controls);
                return row;
            }
            var modelRow = Row("Model", model, getModels);
            var keyRow = Row("API key", key, forget, getKey);
            var addressRow = Row("Address", address);
            var speechRow = Row("Speech model", speech);
            ToolTip.SetTip(speech, "The model that writes down what is said into the assistant's microphone; empty: the one shown.");
            var loading = false;
            AiProviderInfo Current() => AiProviders.Of(s.AiProvider);

            void Show()
            {
                loading = true;
                var p = Current();
                combo.SelectedIndex = services.ToList().FindIndex(x => x.Provider == p.Provider);
                model.Text = s.AiModelFor(p.Provider);
                model.ItemsSource = p.Provider == AiProvider.Claude ? AiModels.Claude.Select(m => m.Id).ToList() : null;
                model.PlaceholderText = p.Provider == AiProvider.Ollama ? "llama3.2" : null;
                modelStatus.Text = string.Empty;
                var saved = AiKeySaved?.Invoke(p.SecretId) == true;
                key.Text = s.AiApiKeyChanges.TryGetValue(p.Id, out var typed) ? typed : null;
                key.PlaceholderText = Core.Localization.Localizer.T(saved ? "saved (type to change)" : p.NeedsKey ? "Not set" : "Optional");
                forget.IsEnabled = saved || (typed?.Length ?? 0) > 0;
                keyRow.IsVisible = !p.IsLocal; // Ollama, LM Studio, MLX: no key
                getKey.IsVisible = p.KeyUrl is not null;
                keyHint.IsVisible = keyRow.IsVisible;
                keyHint.Text = p.EnvVar is { } env
                    ? Core.Localization.Localizer.T($"Kept in the password store. Empty: the {env} environment variable, when it is set.")
                    : Core.Localization.Localizer.T("Kept in the password store.");
                addressRow.IsVisible = p.HasAddress;
                speechRow.IsVisible = p.Speech == AiSpeechMode.Transcriptions;
                speech.Text = s.AiSpeechModelFor(p.Provider);
                speech.PlaceholderText = p.SpeechModel;
                address.Text = s.AiUrlFor(p.Provider);
                address.PlaceholderText = p.Provider switch { AiProvider.Ollama => AiModels.DefaultOllamaUrl, AiProvider.Custom => "http://localhost:1234/v1", _ => p.BaseUrl };
                loading = false;
            }
            combo.SelectionChanged += (_, _) =>
            {
                if (loading || combo.SelectedIndex < 0)
                {
                    return;
                }
                s.AiProvider = services[combo.SelectedIndex].Provider;
                Show();
                changed();
            };
            model.TextChanged += (_, _) =>
            {
                if (!loading && !string.Equals(model.Text?.Trim() ?? string.Empty, s.AiModelFor(Current().Provider), StringComparison.Ordinal))
                {
                    s.SetAiModel(Current().Provider, model.Text ?? string.Empty);
                    changed();
                }
            };
            speech.TextChanged += (_, _) =>
            {
                if (!loading && Current().Speech == AiSpeechMode.Transcriptions
                    && !string.Equals(speech.Text?.Trim() ?? string.Empty, s.AiSpeechModelFor(Current().Provider), StringComparison.Ordinal))
                {
                    s.SetAiSpeechModel(Current().Provider, speech.Text ?? string.Empty);
                    changed();
                }
            };
            address.TextChanged += (_, _) =>
            {
                // TextChanged may come after Show() filled the box: only a typed change of an address that is a setting
                if (loading || !Current().HasAddress
                    || string.Equals(address.Text?.Trim() ?? string.Empty, s.AiUrlFor(Current().Provider), StringComparison.Ordinal))
                {
                    return;
                }
                s.SetAiUrl(Current().Provider, address.Text ?? string.Empty);
                changed();
            };
            key.TextChanged += (_, _) =>
            {
                var id = Current().Id;
                var typed = s.AiApiKeyChanges.TryGetValue(id, out var t) ? t : null;
                if (loading || string.Equals(key.Text ?? string.Empty, typed ?? string.Empty, StringComparison.Ordinal))
                {
                    return; // filled by Show() (TextChanged may come late)
                }
                if (string.IsNullOrEmpty(key.Text))
                {
                    s.AiApiKeyChanges.Remove(id);
                }
                else
                {
                    s.AiApiKeyChanges[id] = key.Text.Trim();
                }
                forget.IsEnabled = true;
                changed();
            };
            forget.Click += (_, _) =>
            {
                loading = true;
                key.Text = null;
                loading = false;
                s.AiApiKeyChanges[Current().Id] = string.Empty; // removed from the store with Apply / OK
                key.PlaceholderText = Core.Localization.Localizer.T(Current().NeedsKey ? "Not set" : "Optional");
                forget.IsEnabled = false;
                changed();
            };
            getKey.Click += (_, _) =>
            {
                if (Current().KeyUrl is { } url)
                {
                    OpenUrl?.Invoke(url);
                }
            };
            getModels.Click += async (_, _) =>
            {
                if (ListAiModels is not { } list)
                {
                    return;
                }
                getModels.IsEnabled = false;
                modelStatus.Text = Core.Localization.Localizer.T("Asking ...");
                try
                {
                    var models = await list(s);
                    model.ItemsSource = models;
                    modelStatus.Text = models.Count == 0
                        ? Core.Localization.Localizer.T("The service listed no models.")
                        : Core.Localization.Localizer.T($"{models.Count} models: pick one or type a name.");
                    if (models.Count > 0)
                    {
                        model.Focus();
                        model.IsDropDownOpen = true;
                    }
                }
                catch (AiException ex)
                {
                    modelStatus.Text = "✗ " + ex.Message;
                }
                finally
                {
                    getModels.IsEnabled = true;
                }
            };
            Show();
            var panel = new StackPanel { Spacing = 8 };
            panel.Children.AddRange([combo, modelRow, modelStatus, keyRow, keyHint, addressRow, speechRow]);
            return panel;
        },
        (from, to) =>
        {
            to.AiProvider = from.AiProvider;
            to.AiClaudeModel = from.AiClaudeModel;
            to.AiOllamaModel = from.AiOllamaModel;
            to.AiOllamaUrl = from.AiOllamaUrl;
            to.AiCustomUrl = from.AiCustomUrl;
            to.AiServiceUrls = new Dictionary<string, string>(from.AiServiceUrls, StringComparer.OrdinalIgnoreCase);
            to.AiServiceModels = new Dictionary<string, string>(from.AiServiceModels, StringComparer.OrdinalIgnoreCase);
            to.AiApiKeyChanges = new Dictionary<string, string>(from.AiApiKeyChanges, StringComparer.OrdinalIgnoreCase);
        });

    /// <summary>
    /// What writes down the assistant's recordings (user's request, 5 December 2026): the service, whisper-cli,
    /// mlx_whisper or a speech server; the rows follow the choice.
    /// </summary>
    private static SettingItem SpeechItem(string page) => new(page, "Speech to text", "Speech to text",
        "What writes down what is said into the assistant's microphone. Claude, DeepSeek, xAI, OpenRouter and Ollama take no audio: a Whisper on this computer does it for them, and the recording stays here.",
        (s, changed) =>
        {
            (string Text, AiSpeechEngine Value)[] engines =
            [
                ("The AI service", AiSpeechEngine.Service), ("whisper-cli (whisper.cpp) on this computer", AiSpeechEngine.WhisperCli),
                ("mlx_whisper on this computer (Apple silicon)", AiSpeechEngine.MlxWhisper), ("A speech server (OpenAI-compatible)", AiSpeechEngine.LocalServer),
            ];
            var combo = new ComboBox { ItemsSource = engines.Select(e => e.Text).ToList(), MinWidth = 300 };
            Avalonia.Automation.AutomationProperties.SetName(combo, "Speech to text");
            var program = new TextBox { MinWidth = 300, MaxWidth = 420, Classes = { "noloc" } };
            Avalonia.Automation.AutomationProperties.SetName(program, "Program");
            var model = new TextBox { MinWidth = 300, MaxWidth = 420, Classes = { "noloc" } };
            Avalonia.Automation.AutomationProperties.SetName(model, "Whisper model");
            var address = new TextBox { MinWidth = 300, MaxWidth = 420, PlaceholderText = "http://localhost:8000/v1", Classes = { "noloc" } };
            Avalonia.Automation.AutomationProperties.SetName(address, "Speech server");
            var serverModel = new TextBox { MinWidth = 300, MaxWidth = 420, PlaceholderText = "whisper-1", Classes = { "noloc" } };
            Avalonia.Automation.AutomationProperties.SetName(serverModel, "Server model");
            var hint = new TextBlock { FontSize = 12, Opacity = 0.65, TextWrapping = Avalonia.Media.TextWrapping.Wrap, MaxWidth = 520 };

            static Control Row(string label, Control control)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                row.Children.Add(new TextBlock { Text = label, Width = 90, VerticalAlignment = VerticalAlignment.Center });
                row.Children.Add(control);
                return row;
            }
            var programRow = Row("Program", program);
            var modelRow = Row("Model", model);
            var addressRow = Row("Address", address);
            var serverModelRow = Row("Model", serverModel);
            var loading = false;

            void Show()
            {
                loading = true;
                var engine = s.AiSpeechEngine;
                combo.SelectedIndex = Math.Max(0, Array.FindIndex(engines, e => e.Value == engine));
                var local = engine is AiSpeechEngine.WhisperCli or AiSpeechEngine.MlxWhisper;
                programRow.IsVisible = modelRow.IsVisible = local;
                addressRow.IsVisible = serverModelRow.IsVisible = engine == AiSpeechEngine.LocalServer;
                program.Text = s.AiWhisperProgram;
                program.PlaceholderText = local
                    ? LocalWhisper.FindProgram(engine, null) ?? Core.Localization.Localizer.T("Not found: install it or type its path")
                    : null;
                model.Text = s.AiWhisperModel;
                model.PlaceholderText = engine == AiSpeechEngine.MlxWhisper ? LocalWhisper.DefaultMlxModel : "/path/to/ggml-large-v3-turbo.bin";
                address.Text = s.AiWhisperUrl;
                serverModel.Text = s.AiWhisperServerModel;
                hint.IsVisible = engine != AiSpeechEngine.Service;
                hint.Text = Core.Localization.Localizer.T(engine switch
                {
                    AiSpeechEngine.WhisperCli => "brew install whisper-cpp (or a build of whisper.cpp); the model is a ggml-*.bin file from huggingface.co/ggerganov/whisper.cpp.",
                    AiSpeechEngine.MlxWhisper => "pip install mlx-whisper (it needs ffmpeg); the model is downloaded at the first use.",
                    _ => "faster-whisper-server, LocalAI, Speaches or whisper.cpp's server: the address of its OpenAI-compatible API. On this computer the recording stays here.",
                });
                loading = false;
            }
            combo.SelectionChanged += (_, _) =>
            {
                if (loading || combo.SelectedIndex < 0)
                {
                    return;
                }
                s.AiSpeechEngine = engines[combo.SelectedIndex].Value;
                Show();
                changed();
            };
            void Typed(TextBox box, Func<string> get, Action<string> set) => box.TextChanged += (_, _) =>
            {
                // TextChanged may come after Show() filled the box: only a change of what is set
                if (!loading && !string.Equals(box.Text?.Trim() ?? string.Empty, get(), StringComparison.Ordinal))
                {
                    set(box.Text?.Trim() ?? string.Empty);
                    changed();
                }
            };
            Typed(program, () => s.AiWhisperProgram, v => s.AiWhisperProgram = v);
            Typed(model, () => s.AiWhisperModel, v => s.AiWhisperModel = v);
            Typed(address, () => s.AiWhisperUrl, v => s.AiWhisperUrl = v);
            Typed(serverModel, () => s.AiWhisperServerModel, v => s.AiWhisperServerModel = v);
            Show();
            var panel = new StackPanel { Spacing = 8 };
            panel.Children.AddRange([combo, programRow, modelRow, addressRow, serverModelRow, hint]);
            return panel;
        },
        (from, to) =>
        {
            to.AiSpeechEngine = from.AiSpeechEngine;
            to.AiWhisperProgram = from.AiWhisperProgram;
            to.AiWhisperModel = from.AiWhisperModel;
            to.AiWhisperUrl = from.AiWhisperUrl;
            to.AiWhisperServerModel = from.AiWhisperServerModel;
        });

    /// <summary>
    /// Where the search by meaning (Find files) turns texts into vectors (user's request, 5 December 2026): Ollama or
    /// LM Studio on this computer, OpenAI or another address; the index's size and Clear.
    /// </summary>
    private static SettingItem MeaningItem(string page) => new(page, "Search by meaning", "Search by meaning",
        "Find files' By meaning button reads the text of the files found and works out how close it is to the words typed. The texts go to this service; on this computer they stay here.",
        (s, changed) =>
        {
            (string Text, AiEmbeddingService Value)[] services =
            [
                ("Ollama on this computer", AiEmbeddingService.Ollama), ("LM Studio on this computer", AiEmbeddingService.LmStudio),
                ("OpenAI (file contents leave the computer)", AiEmbeddingService.OpenAI), ("Another address (OpenAI-compatible)", AiEmbeddingService.Custom),
            ];
            var combo = new ComboBox { ItemsSource = services.Select(e => e.Text).ToList(), MinWidth = 300 };
            Avalonia.Automation.AutomationProperties.SetName(combo, "Search by meaning");
            var address = new TextBox { MinWidth = 300, MaxWidth = 420, Classes = { "noloc" } };
            Avalonia.Automation.AutomationProperties.SetName(address, "Embedding address");
            var model = new TextBox { MinWidth = 300, MaxWidth = 420, Classes = { "noloc" } };
            Avalonia.Automation.AutomationProperties.SetName(model, "Embedding model");
            var hint = new TextBlock { FontSize = 12, Opacity = 0.65, TextWrapping = Avalonia.Media.TextWrapping.Wrap, MaxWidth = 520 };
            var size = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
            var clear = new Button { Content = "Clear the index", IsEnabled = ClearSemanticIndex is not null };
            var background = new CheckBox { Content = "Keep an index of these folders in the background (a service on this computer only)" };
            var folders = new TextBox { MinWidth = 300, MaxWidth = 520, Classes = { "noloc" },
                PlaceholderText = string.Join("; ", Core.Search.SemanticIndexer.DefaultRoots()) };
            Avalonia.Automation.AutomationProperties.SetName(folders, "Folders to index");
            var status = new TextBlock { FontSize = 12, Opacity = 0.65, TextWrapping = Avalonia.Media.TextWrapping.Wrap, MaxWidth = 520 };

            static Control Row(string label, Control control)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                row.Children.Add(new TextBlock { Text = label, Width = 90, VerticalAlignment = VerticalAlignment.Center });
                row.Children.Add(control);
                return row;
            }
            void ShowSize()
            {
                var (files, chunks) = SemanticIndexSize?.Invoke() ?? (0, 0);
                size.Text = string.Format(System.Globalization.CultureInfo.CurrentCulture,
                    "The index: {0:N0} files, {1:N0} text parts", files, chunks);
            }
            clear.Click += (_, _) =>
            {
                ClearSemanticIndex?.Invoke();
                ShowSize();
            };
            var loading = false;
            void Show()
            {
                loading = true;
                background.IsChecked = s.AiSemanticBackground;
                folders.Text = s.AiSemanticFolders;
                folders.IsEnabled = s.AiSemanticBackground;
                status.Text = SemanticStatus?.Invoke() ?? string.Empty;
                status.IsVisible = s.AiSemanticBackground && status.Text.Length > 0;
                var service = s.AiEmbeddingService;
                combo.SelectedIndex = Math.Max(0, Array.FindIndex(services, e => e.Value == service));
                address.Text = s.AiEmbeddingUrl;
                address.PlaceholderText = service == AiEmbeddingService.Custom ? "http://server:port/v1" : EmbeddingClient.DefaultUrl(service);
                model.Text = s.AiEmbeddingModel;
                model.PlaceholderText = EmbeddingClient.DefaultModel(service);
                hint.Text = Core.Localization.Localizer.T(service switch
                {
                    AiEmbeddingService.Ollama => "ollama pull nomic-embed-text, then keep Ollama running.",
                    AiEmbeddingService.LmStudio => "Load an embedding model in LM Studio (e.g. nomic-embed-text) and start its server.",
                    AiEmbeddingService.OpenAI => "Uses the key of the OpenAI service. The text of the files is sent to OpenAI; it is asked first while \"Show what is sent\" is on.",
                    _ => "The address of an OpenAI-compatible API with /embeddings (LocalAI, vLLM, Infinity ...). A key is not sent.",
                });
                loading = false;
            }
            combo.SelectionChanged += (_, _) =>
            {
                if (loading || combo.SelectedIndex < 0)
                {
                    return;
                }
                s.AiEmbeddingService = services[combo.SelectedIndex].Value;
                Show();
                changed();
            };
            void Typed(TextBox box, Func<string> get, Action<string> set) => box.TextChanged += (_, _) =>
            {
                if (!loading && !string.Equals(box.Text?.Trim() ?? string.Empty, get(), StringComparison.Ordinal))
                {
                    set(box.Text?.Trim() ?? string.Empty);
                    changed();
                }
            };
            Typed(address, () => s.AiEmbeddingUrl, v => s.AiEmbeddingUrl = v);
            Typed(model, () => s.AiEmbeddingModel, v => s.AiEmbeddingModel = v);
            Typed(folders, () => s.AiSemanticFolders, v => s.AiSemanticFolders = v);
            background.IsCheckedChanged += (_, _) =>
            {
                if (!loading && background.IsChecked != s.AiSemanticBackground)
                {
                    s.AiSemanticBackground = background.IsChecked == true;
                    Show();
                    changed();
                }
            };
            Show();
            ShowSize();
            var indexRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            indexRow.Children.AddRange([clear, size]);
            var panel = new StackPanel { Spacing = 8 };
            panel.Children.AddRange([combo, Row("Address", address), Row("Model", model), hint, background, Row("Folders", folders), status, indexRow]);
            return panel;
        },
        (from, to) =>
        {
            to.AiEmbeddingService = from.AiEmbeddingService;
            to.AiEmbeddingUrl = from.AiEmbeddingUrl;
            to.AiEmbeddingModel = from.AiEmbeddingModel;
            to.AiSemanticBackground = from.AiSemanticBackground;
            to.AiSemanticFolders = from.AiSemanticFolders;
        });
}
