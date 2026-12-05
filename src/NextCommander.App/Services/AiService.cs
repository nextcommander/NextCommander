using NextCommander.Core.Search;
using NextCommander.Core.Ai;
using NextCommander.Core.Config;

namespace NextCommander.App.Services;

/// <summary>
/// The AI features' one way out (user's requests, 28 and 29 November 2026): the service of the settings (Claude, Ollama or an OpenAI-compatible one),
/// the exact text shown before it leaves the computer (Send / Cancel), errors as messages. Off: nothing is offered.
/// </summary>
public sealed class AiService(AppSettings settings, IDialogService dialogs)
{
    /// <summary>The Claude API key in the password store (the other services: <see cref="AiProviderInfo.SecretId"/>).</summary>
    public const string ClaudeKeySecretId = "ai:claude";

    /// <summary>Reads a saved key (by secret id) when it is first needed (the password store may ask for its master password then).</summary>
    public Func<string, Task<string?>>? LoadKey { get; set; }

    /// <summary>Tests: the client to use instead of the one of the settings.</summary>
    public Func<IAiClient>? ClientOverride { get; set; }

    /// <summary>The main window's service, for windows opened without it (the language editor).</summary>
    public static AiService? Shared { get; set; }

    /// <summary>The features are offered.</summary>
    public bool Enabled => settings.AiEnabled;

    private static HttpClient? s_http;
    private static int s_httpProxyVersion;

    /// <summary>One client with the program's proxy (made again when it changes); answers may take a while.</summary>
    private static HttpClient Http()
    {
        if (s_http is null || s_httpProxyVersion != Core.Net.WebProxyConfig.Version)
        {
            s_httpProxyVersion = Core.Net.WebProxyConfig.Version;
            s_http = new HttpClient(Core.Net.WebProxyConfig.CreateHandler()) { Timeout = TimeSpan.FromMinutes(3) };
        }
        return s_http;
    }

    /// <summary>
    /// The client of <paramref name="from"/> (the settings in use, or the settings window's copy with typed keys): Claude,
    /// Ollama or an OpenAI-compatible service with its key (typed, saved, or from its environment variable).
    /// </summary>
    public async Task<IAiClient> ClientAsync(AppSettings? from = null)
    {
        if (ClientOverride is { } fake)
        {
            return fake();
        }
        var s = from ?? settings;
        var provider = AiProviders.Of(s.AiProvider);
        var model = s.AiModelFor(provider.Provider).Trim();
        if (provider.Provider == AiProvider.Ollama)
        {
            return new OllamaAiClient(s.AiOllamaUrl, model, Http());
        }
        var key = await KeyAsync(s, provider).ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(key) && provider.NeedsKey)
        {
            throw new AiException(provider.EnvVar is { } env
                ? $"No {provider.Name} API key: Configuration > Operation > AI (or the {env} environment variable)."
                : $"No {provider.Name} API key: Configuration > Operation > AI.");
        }
        if (provider.Provider == AiProvider.Claude)
        {
            return new ClaudeAiClient(key!.Trim(), model, Http());
        }
        var url = s.AiUrlFor(provider.Provider).Trim();
        if (url.Length == 0)
        {
            throw new AiException("Other (OpenAI-compatible): no address. Configuration > Operation > AI: the API's address, for example http://localhost:1234/v1.");
        }
        return new OpenAiCompatibleClient(provider, url, key, model, Http()) { SpeechModel = s.AiSpeechModelFor(provider.Provider) };
    }

    /// <summary>A service's key: the one typed in the settings window, else the saved one, else its environment variable.</summary>
    private async Task<string?> KeyAsync(AppSettings s, AiProviderInfo provider)
    {
        if (s.AiApiKeyChanges.TryGetValue(provider.Id, out var typed) && typed.Length > 0)
        {
            return typed;
        }
        var saved = LoadKey is { } load ? await load(provider.SecretId).ConfigureAwait(true) : null;
        return !string.IsNullOrWhiteSpace(saved) ? saved
            : provider.EnvVar is { } env ? Environment.GetEnvironmentVariable(env) : null;
    }

    /// <summary>The service of the settings turns speech into text (the assistant's microphone is offered).</summary>
    public bool CanTranscribe => settings.AiSpeechEngine != AiSpeechEngine.Service
        || (ClientOverride is { } fake ? fake() is IAiTranscriber { CanTranscribe: true } : AiProviders.Of(settings.AiProvider).Speech != AiSpeechMode.None);

    /// <summary>Runs whisper-cli / mlx_whisper (tests give a fake one).</summary>
    public ProgramRunner? WhisperRunner { get; set; }

    /// <summary>
    /// The local speech engine of the settings (user's request, 5 December 2026), what it is called and whether the
    /// recording leaves the computer; null: the AI service writes it down.
    /// </summary>
    private (IAiTranscriber Transcriber, string Description, bool Leaves)? LocalTranscriber()
    {
        switch (settings.AiSpeechEngine)
        {
            case AiSpeechEngine.WhisperCli:
            case AiSpeechEngine.MlxWhisper:
                var whisper = new LocalWhisper(settings.AiSpeechEngine, settings.AiWhisperProgram, settings.AiWhisperModel, WhisperRunner);
                return (whisper, whisper.Description, false);
            case AiSpeechEngine.LocalServer:
                var url = settings.AiWhisperUrl.Trim();
                if (url.Length == 0)
                {
                    throw new AiException("The speech server has no address: Configuration > Operation > AI, for example http://localhost:8000/v1.");
                }
                var server = new AiProviderInfo(AiProvider.Custom, "speech", "Speech server", url, null, null, AiJsonMode.JsonObject, NeedsKey: false,
                    Speech: AiSpeechMode.Transcriptions, SpeechModel: "whisper-1");
                var client = new OpenAiCompatibleClient(server, url, null, string.Empty, Http()) { SpeechModel = settings.AiWhisperServerModel };
                var local = Uri.TryCreate(url, UriKind.Absolute, out var uri) && (uri.IsLoopback || uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase));
                return (client, url, !local);
            default:
                return null;
        }
    }

    /// <summary>
    /// The words of a recording (user's request, 29 November 2026): asks first, as the recording leaves the computer
    /// (how long it is and where it goes); null when cancelled or failed (the failure is shown).
    /// </summary>
    public async Task<string?> TranscribeAsync(byte[] wav, TimeSpan length, string? language)
    {
        try
        {
            IAiTranscriber transcriber;
            string description;
            var leaves = true;
            if (LocalTranscriber() is { } local)
            {
                (transcriber, description, leaves) = local;
            }
            else
            {
                var client = await ClientAsync().ConfigureAwait(true);
                if (client is not IAiTranscriber { CanTranscribe: true } own)
                {
                    throw new AiException($"{AiProviders.Of(settings.AiProvider).Name} does not turn speech into text: choose OpenAI, Gemini, Groq, Mistral or an OpenAI-compatible server, or a local Whisper (Speech to text) in Configuration > Operation > AI.");
                }
                (transcriber, description) = (own, client.Description);
            }
            var seconds = Math.Max(1, (int)Math.Round(length.TotalSeconds));
            // a local Whisper keeps the recording on this computer: nothing to ask
            if (leaves && settings.AiShowsWhatIsSent && !await dialogs.ConfirmAsync("Speech to text",
                Core.Localization.Localizer.T($"The recording ({seconds} s) goes to {description} to be written down. Nothing else is sent."), "Send").ConfigureAwait(true))
            {
                return null;
            }
            return await transcriber.TranscribeAsync(wav, language, CancellationToken.None).ConfigureAwait(true);
        }
        catch (AiException ex)
        {
            await dialogs.ShowMessageAsync("AI", ex.Message).ConfigureAwait(true);
            return null;
        }
    }

    /// <summary>The settings folder (the search by meaning keeps its vectors in semantic/ there; null: in memory only).</summary>
    public string? IndexFolder { get; set; }

    /// <summary>The embedding client of the settings (tests give a fake one).</summary>
    public Func<IEmbeddingClient>? EmbeddingOverride { get; set; }

    private readonly SemaphoreSlim _semanticGate = new(1, 1);
    private SemanticIndex? _semantic;

    /// <summary>The embedding service of the settings; OpenAI uses the OpenAI service's key.</summary>
    public async Task<IEmbeddingClient> EmbeddingClientAsync()
    {
        if (EmbeddingOverride is { } fake)
        {
            return fake();
        }
        var (service, url, model) = EmbeddingSettings();
        if (url.Length == 0)
        {
            throw new AiException("The search by meaning has no address: Configuration > Operation > AI.");
        }
        string? key = null;
        if (service == AiEmbeddingService.OpenAI)
        {
            key = await KeyAsync(settings, AiProviders.Of(AiProvider.OpenAI)).ConfigureAwait(true);
            if (string.IsNullOrWhiteSpace(key))
            {
                throw new AiException("No OpenAI API key: Configuration > Operation > AI (choose OpenAI as the service to type it).");
            }
        }
        return new EmbeddingClient(service, url, key, model, Http());
    }

    private (AiEmbeddingService Service, string Url, string Model) EmbeddingSettings()
    {
        var service = settings.AiEmbeddingService;
        var url = settings.AiEmbeddingUrl.Trim() is { Length: > 0 } typed ? typed : EmbeddingClient.DefaultUrl(service);
        var model = settings.AiEmbeddingModel.Trim() is { Length: > 0 } m ? m : EmbeddingClient.DefaultModel(service);
        return (service, url, model);
    }

    /// <summary>The vectors kept for the service of the settings: files and parts (the settings page).</summary>
    public (int Files, int Chunks) SemanticIndexSize
    {
        get
        {
            var description = EmbeddingOverride is { } fake ? fake().Description : EmbeddingClient.Describe(EmbeddingSettings().Service, EmbeddingSettings().Url, EmbeddingSettings().Model);
            if ((_semantic is null || _semantic.Model != description) && IndexFolder is { } folder)
            {
                var path = Path.Combine(folder, "semantic", IndexFileName(description));
                if (File.Exists(path))
                {
                    _semantic = SemanticIndex.Load(path, description);
                }
            }
            return _semantic is { } index && index.Model == description ? (index.FileCount, index.ChunkCount) : (0, 0);
        }
    }

    /// <summary>Forgets the vectors of every model (the settings page's Clear).</summary>
    public void ClearSemanticIndex()
    {
        _semantic = null;
        if (IndexFolder is { } folder && Directory.Exists(Path.Combine(folder, "semantic")))
        {
            Directory.Delete(Path.Combine(folder, "semantic"), recursive: true);
        }
    }

    /// <summary>
    /// The files closest in meaning to <paramref name="question"/> (user's request, 5 December 2026). A service that is
    /// not on this computer is asked about first, as file contents go to it; null when cancelled or failed (shown).
    /// </summary>
    public async Task<IReadOnlyList<SemanticHit>?> SearchByMeaningAsync(IReadOnlyList<Core.Vfs.VfsEntry> files, string question,
        Func<Core.Vfs.VfsEntry, CancellationToken, Task<string?>> readText, IProgress<(int Done, int Total)>? progress, CancellationToken cancellationToken)
    {
        await _semanticGate.WaitAsync(cancellationToken).ConfigureAwait(true);
        try
        {
            var client = await EmbeddingClientAsync().ConfigureAwait(true);
            if (!client.IsLocal && settings.AiShowsWhatIsSent && !await dialogs.ConfirmAsync("Search by meaning",
                Core.Localization.Localizer.T($"The text of up to {files.Count} files (the ones not indexed yet) and the question go to {client.Description}. Send?"), "Send").ConfigureAwait(true))
            {
                return null;
            }
            var path = IndexFolder is { } folder ? Path.Combine(folder, "semantic", IndexFileName(client.Description)) : null;
            if (_semantic is null || _semantic.Model != client.Description)
            {
                _semantic = path is null ? new SemanticIndex(client.Description) : SemanticIndex.Load(path, client.Description);
            }
            var hits = await _semantic.SearchAsync(files, question, client, readText, progress, cancellationToken).ConfigureAwait(true);
            if (path is not null)
            {
                _semantic.Save(path);
            }
            return hits;
        }
        catch (AiException ex)
        {
            await dialogs.ShowMessageAsync("AI", ex.Message).ConfigureAwait(true);
            return null;
        }
        catch (IOException ex)
        {
            await dialogs.ShowMessageAsync("Search by meaning", ex.Message).ConfigureAwait(true);
            return null;
        }
        finally
        {
            _semanticGate.Release();
        }
    }

    /// <summary>One index file per service and model ("ollama-nomic-embed-text.bin").</summary>
    private static string IndexFileName(string description) =>
        string.Concat(description.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '-')).Trim('-') + ".bin";

    /// <summary>The settings window's Get the models: the models of the service of <paramref name="working"/>.</summary>
    public async Task<IReadOnlyList<string>> ListModelsAsync(AppSettings working) =>
        await (await ClientAsync(working).ConfigureAwait(true)).ListModelsAsync(CancellationToken.None).ConfigureAwait(true);

    /// <summary>
    /// Shows what leaves the computer (unless <see cref="AppSettings.AiShowsWhatIsSent"/> is off), sends it when the user
    /// agrees and returns the answer; null when cancelled or failed (the failure is shown).
    /// </summary>
    public async Task<AiAnswer?> AskAsync(AiRequest request, CancellationToken cancellationToken = default)
    {
        try
        {
            var client = await ClientAsync().ConfigureAwait(true);
            if (settings.AiShowsWhatIsSent && !await dialogs.ConfirmAiSendAsync(client.Description, request.User).ConfigureAwait(true))
            {
                return null;
            }
            return await client.AskAsync(request, cancellationToken).ConfigureAwait(true);
        }
        catch (AiException ex)
        {
            await dialogs.ShowMessageAsync("AI", ex.Message).ConfigureAwait(true);
            return null;
        }
    }

    /// <summary>The settings window's Test: one short fixed question to the service of <paramref name="working"/>.</summary>
    public async Task<string> TestAsync(AppSettings working)
    {
        try
        {
            var client = await ClientAsync(working).ConfigureAwait(true);
            var answer = await client.AskAsync(new AiRequest("Answer with one short sentence.", "Say that the connection works.", MaxTokens: 200), CancellationToken.None)
                .ConfigureAwait(true);
            return "✓ " + answer.Text.Trim() + "\n" + answer.UsageText;
        }
        catch (AiException ex)
        {
            return "✗ " + ex.Message;
        }
    }
}
