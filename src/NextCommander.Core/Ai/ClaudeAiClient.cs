using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace NextCommander.Core.Ai;

/// <summary>
/// The Claude API over plain HTTP (the Messages and Models endpoints; Anthropic's SDK took 11 MB of the program for these
/// two calls): one message per question at effort low (thinking cannot be turned off on the current models; these are
/// short tasks), an answer as data through structured outputs (a JSON schema). Like the SDK, a request is tried again
/// twice on a lost connection, 408 / 409 / 429 / 5xx (and the server's <c>retry-after</c>, at most 10 s, is waited).
/// </summary>
public sealed class ClaudeAiClient(string apiKey, string model, HttpClient? http = null) : IAiClient
{
    private const string BaseUrl = "https://api.anthropic.com/v1/";

    /// <summary>The API version sent (no sampling settings are sent, which this version refuses).</summary>
    private const string ApiVersion = "2026-10-21";

    private const int Retries = 2;

    private const string Name = "Claude";

    private static readonly Lazy<HttpClient> s_default = new(() => new HttpClient { Timeout = TimeSpan.FromMinutes(10) });

    private HttpClient Http => http ?? s_default.Value;

    public string Description => "Claude (" + AiModels.NameOf(model) + ")";

    /// <summary>The body of a Messages request (tests read it).</summary>
    public JsonObject Body(AiRequest request)
    {
        JsonNode content = request.Image is { } image
            ? new JsonArray(
                // the picture first, then the text (Claude reads a picture better before the question about it)
                new JsonObject
                {
                    ["type"] = "image",
                    ["source"] = new JsonObject
                    {
                        ["type"] = "base64",
                        ["media_type"] = request.ImageMediaType == "image/jpeg" ? "image/jpeg" : "image/png",
                        ["data"] = Convert.ToBase64String(image),
                    },
                },
                new JsonObject { ["type"] = "text", ["text"] = request.User })
            : JsonValue.Create(request.User);
        var output = new JsonObject { ["effort"] = "low" };
        if (request.Schema is { } schema)
        {
            output["format"] = new JsonObject { ["type"] = "json_schema", ["schema"] = JsonNode.Parse(schema.GetRawText()) };
        }
        return new JsonObject
        {
            ["model"] = model,
            ["max_tokens"] = request.MaxTokens,
            ["system"] = request.System,
            ["messages"] = new JsonArray(new JsonObject { ["role"] = "user", ["content"] = content }),
            ["output_config"] = output,
        };
    }

    public async Task<AiAnswer> AskAsync(AiRequest request, CancellationToken cancellationToken)
    {
        var body = Body(request).ToJsonString();
        var text = await SendAsync(() => new HttpRequestMessage(HttpMethod.Post, BaseUrl + "messages")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        }, cancellationToken).ConfigureAwait(false);
        using var json = Parse(text);
        var root = json.RootElement;
        if (root.TryGetProperty("stop_reason", out var stop) && stop.ValueKind == JsonValueKind.String && stop.GetString() == "refusal")
        {
            throw new AiException("Claude declined to answer this request.");
        }
        var answer = new StringBuilder();
        if (root.TryGetProperty("content", out var blocks) && blocks.ValueKind == JsonValueKind.Array)
        {
            foreach (var block in blocks.EnumerateArray())
            {
                if (block.TryGetProperty("type", out var type) && type.GetString() == "text" && block.TryGetProperty("text", out var t))
                {
                    answer.Append(t.GetString());
                }
            }
        }
        long Count(string name) => root.TryGetProperty("usage", out var usage) && usage.TryGetProperty(name, out var v) && v.TryGetInt64(out var n) ? n : 0;
        var input = Count("input_tokens");
        var output = Count("output_tokens");
        return new AiAnswer(answer.ToString(), AiModels.NameOf(model), input, output, AiModels.Cost(model, input, output));
    }

    public async Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken)
    {
        var models = new List<string>();
        string? after = null;
        do
        {
            var url = BaseUrl + "models?limit=1000" + (after is null ? string.Empty : "&after_id=" + Uri.EscapeDataString(after));
            var text = await SendAsync(() => new HttpRequestMessage(HttpMethod.Get, url), cancellationToken).ConfigureAwait(false);
            using var json = Parse(text);
            var root = json.RootElement;
            if (!root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
            {
                throw new AiException($"{Name}: the answer could not be read.");
            }
            models.AddRange(data.EnumerateArray().Select(m => m.TryGetProperty("id", out var id) ? id.GetString() : null).Where(id => !string.IsNullOrEmpty(id))!);
            after = root.TryGetProperty("has_more", out var more) && more.ValueKind == JsonValueKind.True
                && root.TryGetProperty("last_id", out var last) && last.GetString() is { Length: > 0 } next && next != after ? next : null;
        }
        while (after is not null);
        return [.. models.Distinct(StringComparer.Ordinal).Order(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>Sends a request (made again for each try: a sent request cannot be sent twice) and gives the answer's text.</summary>
    private async Task<string> SendAsync(Func<HttpRequestMessage> make, CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            using var message = make();
            message.Headers.TryAddWithoutValidation("x-api-key", apiKey);
            message.Headers.TryAddWithoutValidation("anthropic-version", ApiVersion);
            HttpResponseMessage response;
            try
            {
                response = await Http.SendAsync(message, cancellationToken).ConfigureAwait(false);
            }
            catch (HttpRequestException ex)
            {
                if (attempt < Retries)
                {
                    await Task.Delay(Backoff(attempt, null), cancellationToken).ConfigureAwait(false);
                    continue;
                }
                throw new AiException($"Claude could not be reached: {ex.Message}", ex);
            }
            catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
            {
                throw new AiException($"Claude could not be reached: {ex.Message}", ex);
            }
            using (response)
            {
                var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                if (response.IsSuccessStatusCode)
                {
                    return text;
                }
                if (attempt < Retries && IsRetried(response.StatusCode))
                {
                    await Task.Delay(Backoff(attempt, response.Headers.RetryAfter), cancellationToken).ConfigureAwait(false);
                    continue;
                }
                throw new AiException("Claude: " + ErrorText(response, text));
            }
        }
    }

    private static bool IsRetried(HttpStatusCode status) =>
        status is HttpStatusCode.RequestTimeout or HttpStatusCode.Conflict or HttpStatusCode.TooManyRequests || (int)status >= 500;

    private static TimeSpan Backoff(int attempt, System.Net.Http.Headers.RetryConditionHeaderValue? retryAfter)
    {
        var wait = retryAfter?.Delta ?? (retryAfter?.Date is { } date ? date - DateTimeOffset.UtcNow : null);
        return wait is { } w && w > TimeSpan.Zero
            ? (w > TimeSpan.FromSeconds(10) ? TimeSpan.FromSeconds(10) : w)
            : TimeSpan.FromMilliseconds(500 * (1 << attempt));
    }

    /// <summary>The API's own error (<c>{"type":"error","error":{"type":...,"message":...}}</c>) with the status code.</summary>
    private static string ErrorText(HttpResponseMessage response, string text)
    {
        var status = (int)response.StatusCode;
        try
        {
            using var json = JsonDocument.Parse(text);
            if (json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty("error", out var error)
                && error.ValueKind == JsonValueKind.Object && error.TryGetProperty("message", out var m) && m.GetString() is { Length: > 0 } message)
            {
                return $"{status} {message}";
            }
        }
        catch (JsonException)
        {
            // not JSON
        }
        var trimmed = text.Trim();
        return trimmed.Length == 0 ? $"{status} {response.ReasonPhrase}" : $"{status} {trimmed[..Math.Min(200, trimmed.Length)]}";
    }

    private static JsonDocument Parse(string text)
    {
        try
        {
            return JsonDocument.Parse(text);
        }
        catch (JsonException ex)
        {
            throw new AiException($"{Name}: the answer could not be read.", ex);
        }
    }
}
