using System.Text.Json;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Messages;

namespace NextCommander.Core.Ai;

/// <summary>
/// The Claude API through Anthropic's C# SDK: one message per question at effort low (thinking cannot be turned off on
/// the current models; these are short tasks), an answer as data through structured outputs (a JSON schema).
/// </summary>
public sealed class ClaudeAiClient(string apiKey, string model, HttpClient? http = null) : IAiClient
{
    public string Description => "Claude (" + AiModels.NameOf(model) + ")";

    public async Task<AiAnswer> AskAsync(AiRequest request, CancellationToken cancellationToken)
    {
        var client = http is null ? new AnthropicClient { ApiKey = apiKey } : new AnthropicClient { ApiKey = apiKey, HttpClient = http };
        var parameters = new MessageCreateParams
        {
            Model = model,
            MaxTokens = request.MaxTokens,
            System = request.System,
            Messages = [request.Image is { } image ? new UserMessageParam { Content = WithImage(request.User, image, request.ImageMediaType) } : new UserMessageParam { Content = request.User }],
            OutputConfig = request.Schema is { } schema
                ? new OutputConfig { Effort = Effort.Low, Format = new JsonOutputFormat { Schema = Properties(schema) } }
                : new OutputConfig { Effort = Effort.Low },
        };
        Message response;
        try
        {
            response = await client.Messages.Create(parameters, cancellationToken).ConfigureAwait(false);
        }
        catch (AnthropicApiException ex)
        {
            throw new AiException("Claude: " + ex.Message, ex);
        }
        catch (HttpRequestException ex)
        {
            throw new AiException($"Claude could not be reached: {ex.Message}", ex);
        }
        if (response.StopReason == "refusal")
        {
            throw new AiException("Claude declined to answer this request.");
        }
        var text = string.Concat(response.Content.Select(b => b.Value).OfType<TextBlock>().Select(t => t.Text));
        var input = response.Usage.InputTokens;
        var output = response.Usage.OutputTokens;
        return new AiAnswer(text, AiModels.NameOf(model), input, output, AiModels.Cost(model, input, output));
    }

    /// <summary>The picture first, then the text (Claude reads a picture better before the question about it).</summary>
    private static List<ContentBlockParam> WithImage(string text, byte[] image, string mediaType) =>
    [
        new ImageBlockParam
        {
            Source = new Base64ImageSource
            {
                Data = Convert.ToBase64String(image),
                MediaType = mediaType == "image/jpeg" ? MediaType.ImageJpeg : MediaType.ImagePng,
            },
        },
        new TextBlockParam { Text = text },
    ];

    public async Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken)
    {
        var client = http is null ? new AnthropicClient { ApiKey = apiKey } : new AnthropicClient { ApiKey = apiKey, HttpClient = http };
        try
        {
            var page = await client.Models.List(new Anthropic.Models.Models.ModelListParams { Limit = 1000 }, cancellationToken).ConfigureAwait(false);
            return [.. page.Items.Select(m => m.ID).Order(StringComparer.OrdinalIgnoreCase)];
        }
        catch (AnthropicApiException ex)
        {
            throw new AiException("Claude: " + ex.Message, ex);
        }
        catch (HttpRequestException ex)
        {
            throw new AiException($"Claude could not be reached: {ex.Message}", ex);
        }
    }

    private static Dictionary<string, JsonElement> Properties(JsonElement schema) =>
        schema.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone());
}
