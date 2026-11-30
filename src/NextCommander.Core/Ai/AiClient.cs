using System.Globalization;
using System.Text.Json;

namespace NextCommander.Core.Ai;

/// <summary>
/// One question: the instructions (<paramref name="System"/>), the text that leaves the computer (<paramref name="User"/>,
/// shown to the user before it is sent) and, for an answer as data, a JSON schema it must follow.
/// </summary>
public sealed record AiRequest(string System, string User, JsonElement? Schema = null, int MaxTokens = 4000)
{
    /// <summary>A picture that goes with the text (PNG or JPEG bytes; <see cref="ImageMediaType"/>); named in <see cref="User"/> so the user sees it goes.</summary>
    public byte[]? Image { get; init; }

    /// <summary>"image/png" or "image/jpeg".</summary>
    public string ImageMediaType { get; init; } = "image/png";
}

/// <summary>An answer with what it used: the model, the tokens in and out, and its price in US dollars (null: free / unknown).</summary>
public sealed record AiAnswer(string Text, string Model, long InputTokens, long OutputTokens, decimal? CostUsd)
{
    /// <summary>"Claude Opus 5.5 · 1,234 tokens in, 310 out · about $0.011" (the line under an answer).</summary>
    public string UsageText =>
        string.Format(CultureInfo.CurrentCulture, "{0} · {1:N0} / {2:N0} tokens", Model, InputTokens, OutputTokens)
        + (CostUsd is { } cost ? " · ≈ $" + cost.ToString(cost < 0.01m ? "0.0000" : "0.000", CultureInfo.InvariantCulture) : string.Empty);
}

/// <summary>Asks one AI service.</summary>
public interface IAiClient
{
    /// <summary>The name shown before a request is sent ("Claude (claude-opus-5-5)", "Ollama (llama3.2) at localhost:11434").</summary>
    string Description { get; }

    /// <summary>Sends the question; an <see cref="AiException"/> with a message for the user when the service refuses or cannot be reached.</summary>
    Task<AiAnswer> AskAsync(AiRequest request, CancellationToken cancellationToken);

    /// <summary>The service's models (the settings' Get the models), sorted; an <see cref="AiException"/> when it cannot tell.</summary>
    Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken);
}

/// <summary>A service that turns speech into text (the assistant's microphone).</summary>
public interface IAiTranscriber
{
    /// <summary>The service of the settings can do it.</summary>
    bool CanTranscribe { get; }

    /// <summary>The words of a WAV recording; <paramref name="language"/> a two-letter hint ("tr") or null.</summary>
    Task<string> TranscribeAsync(byte[] wav, string? language, CancellationToken cancellationToken);
}

/// <summary>An AI request that failed, with a message for the user.</summary>
public sealed class AiException : Exception
{
    public AiException(string message)
        : base(message)
    {
    }

    public AiException(string message, Exception inner)
        : base(message, inner)
    {
    }

    public AiException()
    {
    }
}

/// <summary>The Claude models offered in the settings, with their prices (US dollars per million tokens in / out).</summary>
public static class AiModels
{
    public const string DefaultClaudeModel = "claude-opus-5-5";

    public const string DefaultOllamaUrl = "http://localhost:11434";

    public static readonly IReadOnlyList<(string Id, string Name, decimal Input, decimal Output)> Claude =
    [
        ("claude-opus-5-5", "Claude Opus 5.5", 4m, 20m),
        ("claude-sonnet-5-5", "Claude Sonnet 5.5", 2m, 10m),
        ("claude-haiku-5-5", "Claude Haiku 5.5", 0.10m, 0.50m),
    ];

    /// <summary>The price of a request on a Claude model of the list; null for another model.</summary>
    public static decimal? Cost(string model, long inputTokens, long outputTokens) =>
        Claude.FirstOrDefault(m => m.Id == model) is { Id: not null } known
            ? (known.Input * inputTokens + known.Output * outputTokens) / 1_000_000m
            : null;

    /// <summary>The name of a Claude model of the list, else its id.</summary>
    public static string NameOf(string model) => Claude.FirstOrDefault(m => m.Id == model).Name ?? model;
}
