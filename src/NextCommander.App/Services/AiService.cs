using NextCommander.Core.Ai;
using NextCommander.Core.Config;

namespace NextCommander.App.Services;

/// <summary>
/// The AI features' one way out (user's request, 28 November 2026): the service of the settings (Claude API or Ollama),
/// the exact text shown before it leaves the computer (Send / Cancel), errors as messages. Off: nothing is offered.
/// </summary>
public sealed class AiService(AppSettings settings, IDialogService dialogs)
{
    /// <summary>The Claude API key in the password store.</summary>
    public const string ClaudeKeySecretId = "ai:claude";

    /// <summary>Reads the saved Claude key when it is first needed (the password store may ask for its master password then).</summary>
    public Func<Task<string?>>? LoadKey { get; set; }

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

    /// <summary>The client of <paramref name="from"/> (the settings in use, or the settings window's copy with a typed key).</summary>
    public async Task<IAiClient> ClientAsync(AppSettings? from = null)
    {
        if (ClientOverride is { } fake)
        {
            return fake();
        }
        var s = from ?? settings;
        if (s.AiProvider == AiProvider.Ollama)
        {
            return new OllamaAiClient(s.AiOllamaUrl, s.AiOllamaModel.Trim(), Http());
        }
        var key = s.AiApiKeyChange is { Length: > 0 } typed ? typed
            : LoadKey is { } load ? await load().ConfigureAwait(true) : null;
        key ??= Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY");
        if (string.IsNullOrWhiteSpace(key))
        {
            throw new AiException("No Claude API key: Configuration > Operation > AI (or the ANTHROPIC_API_KEY environment variable).");
        }
        return new ClaudeAiClient(key.Trim(), s.AiClaudeModel, Http());
    }

    /// <summary>
    /// Shows what leaves the computer, sends it when the user agrees and returns the answer; null when cancelled or
    /// failed (the failure is shown).
    /// </summary>
    public async Task<AiAnswer?> AskAsync(AiRequest request, CancellationToken cancellationToken = default)
    {
        try
        {
            var client = await ClientAsync().ConfigureAwait(true);
            if (!await dialogs.ConfirmAiSendAsync(client.Description, request.User).ConfigureAwait(true))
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
