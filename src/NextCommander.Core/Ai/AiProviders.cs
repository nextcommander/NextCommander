namespace NextCommander.Core.Ai;

/// <summary>
/// Which AI service answers (user's requests, 28 and 29 November 2026). Claude and Ollama keep their numbers (settings
/// files store the name, but the order stays anyway); the others speak the OpenAI chat completions API.
/// </summary>
public enum AiProvider
{
    Claude,
    Ollama,
    OpenAI,
    Gemini,
    DeepSeek,
    Mistral,
    Groq,
    XAi,
    OpenRouter,
    /// <summary>Any OpenAI-compatible server at an address of the settings (LM Studio, a company server, Azure OpenAI ...).</summary>
    Custom,

    /// <summary>LM Studio's server on this computer (user's request, 5 December 2026).</summary>
    LmStudio,

    /// <summary>mlx_lm.server (Apple's MLX) on this computer (user's request, 5 December 2026).</summary>
    Mlx,
}

/// <summary>How a service is asked for an answer as data.</summary>
public enum AiJsonMode
{
    /// <summary><c>response_format: json_schema</c> (strict): the service keeps to the schema itself.</summary>
    Schema,

    /// <summary><c>response_format: json_object</c>, the schema written into the instructions (services without schemas).</summary>
    JsonObject,

    /// <summary>
    /// <c>response_format: json_schema</c> and the schema in the instructions too: mlx_lm.server takes only json_schema or
    /// text, and older versions of it do not keep to the schema (or ignore response_format).
    /// </summary>
    SchemaAndInstructions,
}

/// <summary>How a service turns speech into text (the assistant's microphone).</summary>
public enum AiSpeechMode
{
    /// <summary>It does not.</summary>
    None,

    /// <summary><c>POST audio/transcriptions</c> with the recording as a file (OpenAI, Groq, Mistral, Whisper servers).</summary>
    Transcriptions,

    /// <summary>The recording as an <c>input_audio</c> part of a chat request (Gemini).</summary>
    ChatAudio,
}

/// <summary>A service of the table: its name, address, key and how it answers with data.</summary>
/// <param name="Id">The short name in the settings and the key's secret id ("openai" → "ai:openai").</param>
/// <param name="BaseUrl">The API's base address (chat/completions and models below it); empty for Custom (the settings').</param>
/// <param name="EnvVar">The environment variable a key may come from when none is saved.</param>
/// <param name="KeyUrl">Where a key is made (the settings' Get a key... button).</param>
/// <param name="Speech">How it turns speech into text; <paramref name="SpeechModel"/> the default model for <see cref="AiSpeechMode.Transcriptions"/>.</param>
public sealed record AiProviderInfo(AiProvider Provider, string Id, string Name, string BaseUrl, string? EnvVar, string? KeyUrl, AiJsonMode JsonMode,
    bool NeedsKey = true, AiSpeechMode Speech = AiSpeechMode.None, string? SpeechModel = null, string? StartHint = null)
{
    /// <summary>A server on this computer: nothing leaves it.</summary>
    public bool IsLocal => Provider is AiProvider.Ollama or AiProvider.LmStudio or AiProvider.Mlx;

    /// <summary>Its address is a setting (the local servers and Other).</summary>
    public bool HasAddress => IsLocal || Provider == AiProvider.Custom;

    /// <summary>The key's id in the password store.</summary>
    public string SecretId => "ai:" + Id;

    /// <summary>Spoken to through <see cref="OpenAiCompatibleClient"/>.</summary>
    public bool IsOpenAiCompatible => Provider is not (AiProvider.Claude or AiProvider.Ollama);
}

/// <summary>The services the AI features can use (the settings' list, in this order).</summary>
public static class AiProviders
{
    /// <summary>LM Studio's server address (Developer › Start Server).</summary>
    public const string DefaultLmStudioUrl = "http://localhost:1234/v1";

    /// <summary>mlx_lm.server's address (its default port).</summary>
    public const string DefaultMlxUrl = "http://localhost:8080/v1";

    public static readonly IReadOnlyList<AiProviderInfo> All =
    [
        new(AiProvider.Claude, "claude", "Claude (Anthropic)", "https://api.anthropic.com", "ANTHROPIC_API_KEY", "https://console.anthropic.com/settings/keys", AiJsonMode.Schema),
        new(AiProvider.OpenAI, "openai", "OpenAI", "https://api.openai.com/v1", "OPENAI_API_KEY", "https://platform.openai.com/api-keys", AiJsonMode.Schema,
            Speech: AiSpeechMode.Transcriptions, SpeechModel: "whisper-1"),
        new(AiProvider.Gemini, "gemini", "Google Gemini", "https://generativelanguage.googleapis.com/v1beta/openai", "GEMINI_API_KEY", "https://aistudio.google.com/apikey", AiJsonMode.Schema,
            Speech: AiSpeechMode.ChatAudio),
        new(AiProvider.DeepSeek, "deepseek", "DeepSeek", "https://api.deepseek.com", "DEEPSEEK_API_KEY", "https://platform.deepseek.com/api_keys", AiJsonMode.JsonObject),
        new(AiProvider.Mistral, "mistral", "Mistral", "https://api.mistral.ai/v1", "MISTRAL_API_KEY", "https://console.mistral.ai/api-keys", AiJsonMode.Schema,
            Speech: AiSpeechMode.Transcriptions, SpeechModel: "voxtral-mini-latest"),
        new(AiProvider.Groq, "groq", "Groq", "https://api.groq.com/openai/v1", "GROQ_API_KEY", "https://console.groq.com/keys", AiJsonMode.JsonObject,
            Speech: AiSpeechMode.Transcriptions, SpeechModel: "whisper-large-v3-turbo"),
        new(AiProvider.XAi, "xai", "xAI (Grok)", "https://api.x.ai/v1", "XAI_API_KEY", "https://console.x.ai", AiJsonMode.Schema),
        new(AiProvider.OpenRouter, "openrouter", "OpenRouter", "https://openrouter.ai/api/v1", "OPENROUTER_API_KEY", "https://openrouter.ai/keys", AiJsonMode.JsonObject),
        new(AiProvider.Ollama, "ollama", "Ollama (a model on this computer)", AiModels.DefaultOllamaUrl, null, null, AiJsonMode.Schema, NeedsKey: false),
        new(AiProvider.LmStudio, "lmstudio", "LM Studio (a model on this computer)", DefaultLmStudioUrl, null, null, AiJsonMode.Schema, NeedsKey: false,
            StartHint: "start its server (Developer › Start Server, or lms server start) and load a model"),
        new(AiProvider.Mlx, "mlx", "MLX (mlx_lm.server on this computer)", DefaultMlxUrl, null, null, AiJsonMode.SchemaAndInstructions, NeedsKey: false,
            StartHint: "start it (mlx_lm.server --model <model>)"),
        new(AiProvider.Custom, "custom", "Other (OpenAI-compatible address)", string.Empty, null, null, AiJsonMode.JsonObject, NeedsKey: false,
            Speech: AiSpeechMode.Transcriptions, SpeechModel: "whisper-1"),
    ];

    public static AiProviderInfo Of(AiProvider provider) => All.First(p => p.Provider == provider);

    public static AiProviderInfo? ById(string id) => All.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));
}
