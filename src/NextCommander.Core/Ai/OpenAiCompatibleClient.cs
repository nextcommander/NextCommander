using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace NextCommander.Core.Ai;

/// <summary>
/// The services that speak the OpenAI chat completions API (user's request, 29 November 2026): OpenAI, Gemini (its
/// OpenAI-compatible address), DeepSeek, Mistral, Groq, xAI, OpenRouter and any compatible server. One request per
/// question (not streamed); an answer as data through <c>response_format</c> (a strict schema, or a JSON object with the
/// schema in the instructions: <see cref="AiJsonMode"/>); a picture as a data URL. Prices are not built in: tokens only.
/// </summary>
public sealed class OpenAiCompatibleClient(AiProviderInfo provider, string baseUrl, string? apiKey, string model, HttpClient http) : IAiClient, IAiTranscriber
{
    /// <summary>The speech-to-text model (<see cref="AiSpeechMode.Transcriptions"/>); empty: the table's default.</summary>
    public string? SpeechModel { get; init; }

    public bool CanTranscribe => provider.Speech != AiSpeechMode.None;

    public string Description => provider.Name + " (" + model + ")" + (provider.HasAddress ? " " + baseUrl : string.Empty);

    private Uri Endpoint(string path) => new(new Uri(baseUrl.TrimEnd('/') + "/"), path);

    private HttpRequestMessage Request(HttpMethod method, string path)
    {
        var request = new HttpRequestMessage(method, Endpoint(path));
        if (!string.IsNullOrWhiteSpace(apiKey))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());
        }
        if (provider.Provider == AiProvider.OpenRouter)
        {
            request.Headers.TryAddWithoutValidation("X-Title", "NextCommander"); // OpenRouter's name of the app
        }
        return request;
    }

    /// <summary>The body of a chat request (tests read it).</summary>
    public JsonObject Body(AiRequest request)
    {
        var system = request.System;
        if (request.Schema is { } schemaForPrompt && provider.JsonMode is AiJsonMode.JsonObject or AiJsonMode.SchemaAndInstructions)
        {
            system += "\n\nAnswer with one JSON object only, following this JSON schema exactly:\n" + schemaForPrompt.GetRawText();
        }
        JsonNode user = request.Image is { } image
            ? new JsonArray(
                new JsonObject { ["type"] = "text", ["text"] = request.User },
                new JsonObject { ["type"] = "image_url", ["image_url"] = new JsonObject { ["url"] = $"data:{request.ImageMediaType};base64,{Convert.ToBase64String(image)}" } })
            : JsonValue.Create(request.User);
        var body = new JsonObject
        {
            ["model"] = model,
            ["messages"] = new JsonArray(
                new JsonObject { ["role"] = "system", ["content"] = system },
                new JsonObject { ["role"] = "user", ["content"] = user }),
        };
        // OpenAI's newer models take max_completion_tokens; the others max_tokens
        body[provider.Provider == AiProvider.OpenAI ? "max_completion_tokens" : "max_tokens"] = request.MaxTokens;
        if (request.Schema is { } schema)
        {
            body["response_format"] = provider.JsonMode is AiJsonMode.Schema or AiJsonMode.SchemaAndInstructions
                ? new JsonObject
                {
                    ["type"] = "json_schema",
                    ["json_schema"] = new JsonObject { ["name"] = "answer", ["strict"] = true, ["schema"] = JsonNode.Parse(schema.GetRawText()) },
                }
                : new JsonObject { ["type"] = "json_object" };
        }
        return body;
    }

    public async Task<AiAnswer> AskAsync(AiRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(model))
        {
            throw new AiException($"{provider.Name}: no model is chosen. Configuration > Operation > AI: Get the models, or type a model's name.");
        }
        using var message = Request(HttpMethod.Post, "chat/completions");
        message.Content = new StringContent(Body(request).ToJsonString(), Encoding.UTF8, "application/json");
        var text = await SendAsync(message, cancellationToken).ConfigureAwait(false);
        using var json = Parse(text);
        var root = json.RootElement;
        if (!root.TryGetProperty("choices", out var choices) || choices.ValueKind != JsonValueKind.Array || choices.GetArrayLength() == 0)
        {
            throw new AiException($"{provider.Name}: the answer had no text.");
        }
        var choice = choices[0];
        if (choice.TryGetProperty("finish_reason", out var finish) && finish.GetString() == "content_filter")
        {
            throw new AiException($"{provider.Name} declined to answer this request.");
        }
        var content = choice.TryGetProperty("message", out var m) && m.TryGetProperty("content", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() ?? string.Empty : string.Empty;
        if (string.IsNullOrWhiteSpace(content) && m.ValueKind == JsonValueKind.Object
            && m.TryGetProperty("reasoning_content", out var r) && r.ValueKind == JsonValueKind.String)
        {
            // LM Studio's reasoning models put a structured answer into reasoning_content and leave content empty.
            content = r.GetString() ?? string.Empty;
        }
        long Count(string name) => root.TryGetProperty("usage", out var usage) && usage.TryGetProperty(name, out var v) && v.TryGetInt64(out var n) ? n : 0;
        return new AiAnswer(StripFence(content), model, Count("prompt_tokens"), Count("completion_tokens"), CostUsd: null);
    }

    public async Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken)
    {
        using var message = Request(HttpMethod.Get, "models");
        var text = await SendAsync(message, cancellationToken).ConfigureAwait(false);
        using var json = Parse(text);
        if (!json.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
        {
            throw new AiException($"{provider.Name}: the service sent no list of models.");
        }
        // Gemini names them "models/gemini-..."; the chat API takes them without the prefix
        return [.. data.EnumerateArray().Select(d => d.TryGetProperty("id", out var id) ? id.GetString() : null)
            .Where(id => !string.IsNullOrEmpty(id)).Select(id => id!.StartsWith("models/", StringComparison.Ordinal) ? id[7..] : id)
            .Distinct(StringComparer.Ordinal).Order(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>
    /// The words of a recording (user's request, 29 November 2026): <c>audio/transcriptions</c> with the WAV as a file, or
    /// for Gemini a chat request with the recording as <c>input_audio</c>.
    /// </summary>
    public async Task<string> TranscribeAsync(byte[] wav, string? language, CancellationToken cancellationToken)
    {
        switch (provider.Speech)
        {
            case AiSpeechMode.Transcriptions:
                var speechModel = string.IsNullOrWhiteSpace(SpeechModel) ? provider.SpeechModel ?? "whisper-1" : SpeechModel.Trim();
                using (var message = Request(HttpMethod.Post, "audio/transcriptions"))
                {
                    var form = new MultipartFormDataContent();
                    var file = new ByteArrayContent(wav);
                    file.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
                    form.Add(file, "file", "speech.wav");
                    form.Add(new StringContent(speechModel), "model");
                    form.Add(new StringContent("json"), "response_format");
                    if (!string.IsNullOrWhiteSpace(language))
                    {
                        form.Add(new StringContent(language), "language");
                    }
                    message.Content = form;
                    var text = await SendAsync(message, cancellationToken, speechModel).ConfigureAwait(false);
                    using var json = Parse(text);
                    return json.RootElement.TryGetProperty("text", out var t) ? (t.GetString() ?? string.Empty).Trim() : string.Empty;
                }
            case AiSpeechMode.ChatAudio:
                if (string.IsNullOrWhiteSpace(model))
                {
                    throw new AiException($"{provider.Name}: no model is chosen. Configuration > Operation > AI: Get the models, or type a model's name.");
                }
                using (var message = Request(HttpMethod.Post, "chat/completions"))
                {
                    var body = new JsonObject
                    {
                        ["model"] = model,
                        ["messages"] = new JsonArray(new JsonObject
                        {
                            ["role"] = "user",
                            ["content"] = new JsonArray(
                                new JsonObject { ["type"] = "text", ["text"] = "Write down exactly what is said in this recording, in the language it is spoken in. Answer with the spoken words only, nothing else." },
                                new JsonObject { ["type"] = "input_audio", ["input_audio"] = new JsonObject { ["data"] = Convert.ToBase64String(wav), ["format"] = "wav" } }),
                        }),
                    };
                    message.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
                    var text = await SendAsync(message, cancellationToken).ConfigureAwait(false);
                    using var json = Parse(text);
                    var root = json.RootElement;
                    return root.TryGetProperty("choices", out var choices) && choices.ValueKind == JsonValueKind.Array && choices.GetArrayLength() > 0
                        && choices[0].TryGetProperty("message", out var m) && m.TryGetProperty("content", out var c) ? (c.GetString() ?? string.Empty).Trim() : string.Empty;
                }
            default:
                throw new AiException($"{provider.Name} does not turn speech into text: choose OpenAI, Gemini, Groq, Mistral or an OpenAI-compatible server in Configuration > Operation > AI.");
        }
    }

    private async Task<string> SendAsync(HttpRequestMessage message, CancellationToken cancellationToken, string? modelInError = null)
    {
        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(message, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException ex) when (provider.StartHint is { } hint)
        {
            // a server of this computer that is not running: how to start it (LM Studio, MLX)
            throw new AiException($"{provider.Name} does not answer at {baseUrl.TrimEnd('/')}: {hint}, or correct the address in Configuration > Operation > AI.", ex);
        }
        catch (HttpRequestException ex)
        {
            throw new AiException($"{provider.Name} could not be reached at {baseUrl}: {ex.Message}", ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new AiException($"{provider.Name} did not answer in time.", ex);
        }
        using (response)
        {
            var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
            {
                return text;
            }
            var detail = ErrorText(text);
            throw new AiException(response.StatusCode switch
            {
                HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
                    $"{provider.Name}: the API key was refused. Check it in Configuration > Operation > AI.{(detail is null ? string.Empty : " (" + detail + ")")}",
                HttpStatusCode.NotFound => $"{provider.Name}: not found — is the model “{modelInError ?? model}” right?{(detail is null ? string.Empty : " (" + detail + ")")}",
                HttpStatusCode.TooManyRequests => $"{provider.Name}: too many requests or no credit left; try again later.{(detail is null ? string.Empty : " (" + detail + ")")}",
                _ => $"{provider.Name}: {(int)response.StatusCode} {detail ?? response.ReasonPhrase}",
            });
        }
    }

    private JsonDocument Parse(string text)
    {
        try
        {
            return JsonDocument.Parse(text);
        }
        catch (JsonException ex)
        {
            throw new AiException($"{provider.Name}: the answer could not be read.", ex);
        }
    }

    /// <summary>The service's own error message: <c>{"error":{"message":...}}</c>, <c>{"error":"..."}</c> or <c>[{"error":...}]</c> (Gemini).</summary>
    private static string? ErrorText(string text)
    {
        try
        {
            using var json = JsonDocument.Parse(text);
            var root = json.RootElement.ValueKind == JsonValueKind.Array && json.RootElement.GetArrayLength() > 0 ? json.RootElement[0] : json.RootElement;
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("error", out var error))
            {
                return error.ValueKind == JsonValueKind.String ? error.GetString()
                    : error.TryGetProperty("message", out var m) ? m.GetString() : null;
            }
        }
        catch (JsonException)
        {
            // not JSON
        }
        return string.IsNullOrWhiteSpace(text) ? null : text.Trim()[..Math.Min(200, text.Trim().Length)];
    }

    /// <summary>A JSON answer some models wrap in a ```json fence.</summary>
    private static string StripFence(string text)
    {
        var t = text.Trim();
        if (t.StartsWith("```", StringComparison.Ordinal))
        {
            var first = t.IndexOf('\n', StringComparison.Ordinal);
            var last = t.LastIndexOf("```", StringComparison.Ordinal);
            if (first > 0 && last > first)
            {
                return t[(first + 1)..last].Trim();
            }
        }
        return text;
    }
}
