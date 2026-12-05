using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace NextCommander.Core.Ai;

/// <summary>Where the meaning of texts is worked out (the search by meaning).</summary>
public enum AiEmbeddingService
{
    /// <summary>Ollama on this computer (<c>/api/embed</c>).</summary>
    Ollama,
    /// <summary>LM Studio on this computer (OpenAI-compatible <c>/v1/embeddings</c>).</summary>
    LmStudio,
    /// <summary>OpenAI (the key of the OpenAI service): file contents leave the computer.</summary>
    OpenAI,
    /// <summary>Any OpenAI-compatible <c>/embeddings</c> address.</summary>
    Custom,
}

/// <summary>Turns texts into vectors whose closeness is closeness of meaning.</summary>
public interface IEmbeddingClient
{
    /// <summary>"Ollama · nomic-embed-text": also names the index the vectors are kept in.</summary>
    string Description { get; }

    /// <summary>Whether the texts stay on this computer.</summary>
    bool IsLocal { get; }

    /// <summary>One vector per text, in order.</summary>
    Task<float[][]> EmbedAsync(IReadOnlyList<string> texts, CancellationToken cancellationToken);
}

/// <summary>
/// The embedding services (user's request, 5 December 2026): Ollama's <c>/api/embed</c> and the OpenAI-compatible
/// <c>/embeddings</c> (LM Studio, OpenAI, others). Plain HTTP like the chat clients; errors become <see cref="AiException"/>.
/// </summary>
public sealed class EmbeddingClient(AiEmbeddingService service, string baseUrl, string? apiKey, string model, HttpClient http) : IEmbeddingClient
{
    /// <summary>The default models: Ollama's nomic-embed-text, OpenAI's text-embedding-3-small.</summary>
    public static string DefaultModel(AiEmbeddingService service) => service switch
    {
        AiEmbeddingService.Ollama => "nomic-embed-text",
        AiEmbeddingService.OpenAI => "text-embedding-3-small",
        _ => "text-embedding-nomic-embed-text-v1.5",
    };

    /// <summary>The default addresses.</summary>
    public static string DefaultUrl(AiEmbeddingService service) => service switch
    {
        AiEmbeddingService.Ollama => AiModels.DefaultOllamaUrl,
        AiEmbeddingService.LmStudio => "http://localhost:1234/v1",
        AiEmbeddingService.OpenAI => "https://api.openai.com/v1",
        _ => string.Empty,
    };

    public string Description => Describe(service, baseUrl, model);

    /// <summary>The <see cref="Description"/> of a client of these settings (the index's name), without making one.</summary>
    public static string Describe(AiEmbeddingService service, string baseUrl, string model) => $"{NameOf(service, baseUrl)} · {model}";

    public bool IsLocal => service is AiEmbeddingService.Ollama or AiEmbeddingService.LmStudio
        || (Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri) && (uri.IsLoopback || uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase)));

    private string Name => NameOf(service, baseUrl);

    private static string NameOf(AiEmbeddingService service, string baseUrl) => service switch
    {
        AiEmbeddingService.Ollama => "Ollama",
        AiEmbeddingService.LmStudio => "LM Studio",
        AiEmbeddingService.OpenAI => "OpenAI",
        _ => baseUrl,
    };

    public async Task<float[][]> EmbedAsync(IReadOnlyList<string> texts, CancellationToken cancellationToken)
    {
        if (texts.Count == 0)
        {
            return [];
        }
        var ollama = service == AiEmbeddingService.Ollama;
        var url = baseUrl.TrimEnd('/') + (ollama ? "/api/embed" : "/embeddings");
        using var message = new HttpRequestMessage(HttpMethod.Post, url);
        if (!string.IsNullOrWhiteSpace(apiKey))
        {
            message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());
        }
        var input = new JsonArray([.. texts.Select(t => (JsonNode?)JsonValue.Create(t))]);
        message.Content = new StringContent(new JsonObject { ["model"] = model, ["input"] = input }.ToJsonString(), Encoding.UTF8, "application/json");
        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(message, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            throw new AiException(IsLocal
                ? $"{Name} does not answer at {baseUrl}: start it (and load the model {model}). {ex.Message}"
                : $"{Name} could not be reached: {ex.Message}");
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new AiException($"{Name} did not answer in time.");
        }
        using (response)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                var detail = body.Length > 400 ? body[..400] : body;
                throw new AiException((int)response.StatusCode switch
                {
                    401 or 403 => $"{Name}: the API key was refused.",
                    404 when ollama => $"{Name}: the model {model} was not found (ollama pull {model}).",
                    404 => $"{Name}: the model {model} was not found.",
                    _ => $"{Name}: {(int)response.StatusCode} {detail}",
                });
            }
            try
            {
                using var json = JsonDocument.Parse(body);
                var root = json.RootElement;
                var vectors = ollama
                    ? root.GetProperty("embeddings").EnumerateArray().Select(Vector).ToArray()
                    : [.. root.GetProperty("data").EnumerateArray().OrderBy(d => d.TryGetProperty("index", out var i) ? i.GetInt32() : 0).Select(d => Vector(d.GetProperty("embedding")))];
                if (vectors.Length != texts.Count)
                {
                    throw new AiException($"{Name}: {vectors.Length} vectors for {texts.Count} texts.");
                }
                return vectors;
            }
            catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
            {
                throw new AiException($"{Name}: the answer is not a list of vectors.");
            }
        }
    }

    private static float[] Vector(JsonElement e) => [.. e.EnumerateArray().Select(v => v.GetSingle())];
}
