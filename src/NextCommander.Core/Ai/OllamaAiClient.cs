using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace NextCommander.Core.Ai;

/// <summary>
/// A local model through Ollama's HTTP API (<c>POST /api/chat</c>, not streamed; an answer as data through its
/// <c>format</c> with the JSON schema). Nothing leaves the computer when Ollama runs on it.
/// </summary>
public sealed class OllamaAiClient(string baseUrl, string model, HttpClient http) : IAiClient
{
    public string Description => "Ollama (" + model + ") " + baseUrl;

    public async Task<AiAnswer> AskAsync(AiRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(model))
        {
            throw new AiException("Ollama: no model is chosen. Configuration > Operation > AI: the name of a model you pulled (ollama pull ...).");
        }
        var body = new JsonObject
        {
            ["model"] = model,
            ["stream"] = false,
            ["messages"] = new JsonArray(
                new JsonObject { ["role"] = "system", ["content"] = request.System },
                request.Image is { } image
                    ? new JsonObject { ["role"] = "user", ["content"] = request.User, ["images"] = new JsonArray(Convert.ToBase64String(image)) }
                    : new JsonObject { ["role"] = "user", ["content"] = request.User }),
            ["options"] = new JsonObject { ["num_predict"] = request.MaxTokens },
        };
        if (request.Schema is { } schema)
        {
            body["format"] = JsonNode.Parse(schema.GetRawText());
        }
        HttpResponseMessage response;
        try
        {
            response = await http.PostAsync(new Uri(new Uri(baseUrl.TrimEnd('/') + "/"), "api/chat"), JsonContent.Create(body), cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            throw new AiException($"Ollama does not answer at {baseUrl}: start it (ollama serve) or correct the address in Configuration > Operation > AI.", ex);
        }
        using (response)
        {
            var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                var error = TryError(text);
                throw new AiException($"Ollama: {(int)response.StatusCode} {error ?? response.ReasonPhrase}".Trim());
            }
            using var json = JsonDocument.Parse(text);
            var root = json.RootElement;
            var content = root.TryGetProperty("message", out var message) && message.TryGetProperty("content", out var c) ? c.GetString() ?? string.Empty : string.Empty;
            long Count(string name) => root.TryGetProperty(name, out var v) && v.TryGetInt64(out var n) ? n : 0;
            return new AiAnswer(content, model, Count("prompt_eval_count"), Count("eval_count"), CostUsd: null);
        }
    }

    public async Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken)
    {
        HttpResponseMessage response;
        try
        {
            response = await http.GetAsync(new Uri(new Uri(baseUrl.TrimEnd('/') + "/"), "api/tags"), cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            throw new AiException($"Ollama does not answer at {baseUrl}: start it (ollama serve) or correct the address in Configuration > Operation > AI.", ex);
        }
        using (response)
        {
            var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                throw new AiException($"Ollama: {(int)response.StatusCode} {TryError(text) ?? response.ReasonPhrase}".Trim());
            }
            using var json = JsonDocument.Parse(text);
            return json.RootElement.TryGetProperty("models", out var models) && models.ValueKind == JsonValueKind.Array
                ? [.. models.EnumerateArray().Select(m => m.TryGetProperty("name", out var n) ? n.GetString() : null).Where(n => !string.IsNullOrEmpty(n)).Select(n => n!).Order(StringComparer.OrdinalIgnoreCase)]
                : [];
        }
    }

    private static string? TryError(string text)
    {
        try
        {
            using var json = JsonDocument.Parse(text);
            return json.RootElement.TryGetProperty("error", out var e) ? e.GetString() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
