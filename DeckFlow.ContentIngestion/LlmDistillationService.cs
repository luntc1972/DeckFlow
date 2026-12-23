using System.ClientModel;
using System.ClientModel.Primitives;
using System.Text.Json;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Knowledge;
using OpenAI;
using OpenAI.Chat;

namespace DeckFlow.ContentIngestion;

/// <summary>
/// Pure OpenAI chat adapter for transcript summary, clip, and tag distillation.
/// </summary>
public sealed class LlmDistillationService : ILlmDistillationService
{
    private const string Model = "gpt-4o-mini";
    private const string OpenAiApiKeyEnvironmentKey = "OPENAI_API_KEY";

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true,
    };

    private readonly Func<ChatMessage[], ChatCompletionOptions, CancellationToken, Task<ChatCompletion>> _completeChatAsync;

    /// <summary>
    /// Initializes a distillation service with production OpenAI chat completion.
    /// </summary>
    /// <param name="httpClient">HTTP client used by the OpenAI SDK transport.</param>
    public LlmDistillationService(HttpClient httpClient)
        : this(httpClient, completeChatAsyncOverride: null)
    {
    }

    internal LlmDistillationService(
        HttpClient httpClient,
        Func<ChatMessage[], ChatCompletionOptions, CancellationToken, Task<ChatCompletion>>? completeChatAsyncOverride)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        _completeChatAsync = completeChatAsyncOverride ?? CreateProductionCompleter(httpClient);
    }

    /// <inheritdoc />
    public async Task<SummaryResult> SummarizeAsync(
        string transcript,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(transcript);

        var extracted = await ExtractJsonAsync<SummaryPayload>(
            transcript,
            DistillationSchemas.SummarySystemPrompt,
            "summary",
            DistillationSchemas.SummarySchema,
            DistillationValidation.SummaryMaxOutputTokens,
            cancellationToken).ConfigureAwait(false);

        return new SummaryResult(
            DistillationValidation.TruncateSummary(extracted.Payload.Summary),
            extracted.Usage);
    }

    /// <inheritdoc />
    public async Task<ClipsResult> ExtractClipsAsync(
        string transcript,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(transcript);

        var extracted = await ExtractJsonAsync<ClipsPayload>(
            transcript,
            DistillationSchemas.ClipsSystemPrompt,
            "clips",
            DistillationSchemas.ClipsSchema,
            DistillationValidation.ClipsMaxOutputTokens,
            cancellationToken).ConfigureAwait(false);

        return new ClipsResult(
            DistillationValidation.SanitizeClips(extracted.Payload.Clips),
            extracted.Usage);
    }

    /// <inheritdoc />
    public async Task<PrinciplesResult> ExtractPrinciplesAsync(
        string transcript,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(transcript);

        var extracted = await ExtractJsonAsync<PrinciplesPayload>(
            transcript,
            DistillationSchemas.PrinciplesSystemPrompt,
            "principles",
            DistillationSchemas.PrinciplesSchema,
            DistillationValidation.PrinciplesMaxOutputTokens,
            cancellationToken).ConfigureAwait(false);

        return new PrinciplesResult(
            DistillationValidation.SanitizePrinciples(extracted.Payload.Principles),
            extracted.Usage);
    }

    /// <inheritdoc />
    public async Task<CombinedExtractionResult> ExtractCombinedAsync(
        string transcript,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(transcript);

        var summary = await SummarizeAsync(transcript, cancellationToken).ConfigureAwait(false);
        var principles = await ExtractPrinciplesAsync(transcript, cancellationToken).ConfigureAwait(false);
        var clips = await ExtractClipsAsync(transcript, cancellationToken).ConfigureAwait(false);
        var tags = await InferTagsAsync(transcript, cancellationToken).ConfigureAwait(false);

        return new CombinedExtractionResult(
            summary.Summary,
            clips.Clips,
            tags.Archetype,
            tags.Bracket,
            tags.CardCategory,
            new TokenUsage(
                summary.Usage.InputTokens + principles.Usage.InputTokens + clips.Usage.InputTokens + tags.Usage.InputTokens,
                summary.Usage.OutputTokens + principles.Usage.OutputTokens + clips.Usage.OutputTokens + tags.Usage.OutputTokens))
        {
            Principles = principles.Principles,
        };
    }

    /// <inheritdoc />
    public async Task<TagsResult> InferTagsAsync(
        string transcript,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(transcript);

        var extracted = await ExtractJsonAsync<TagsPayload>(
            transcript,
            DistillationSchemas.TagsSystemPrompt,
            "tags",
            DistillationSchemas.TagsSchema,
            DistillationValidation.TagsMaxOutputTokens,
            cancellationToken).ConfigureAwait(false);
        var sanitized = DistillationValidation.SanitizeTags(extracted.Payload);

        return new TagsResult(
            sanitized.Archetype,
            sanitized.Bracket,
            sanitized.CardCategory,
            extracted.Usage);
    }

    private async Task<(T Payload, TokenUsage Usage)> ExtractJsonAsync<T>(
        string transcript,
        string systemPrompt,
        string schemaName,
        string jsonSchema,
        int maxOutputTokens,
        CancellationToken cancellationToken)
    {
        var options = new ChatCompletionOptions
        {
            Temperature = 0f,
            MaxOutputTokenCount = maxOutputTokens,
            ResponseFormat = ChatResponseFormat.CreateJsonSchemaFormat(
                jsonSchemaFormatName: schemaName,
                jsonSchema: BinaryData.FromString(jsonSchema),
                jsonSchemaIsStrict: true),
        };
        ChatMessage[] messages = [new SystemChatMessage(systemPrompt), new UserChatMessage(transcript)];
        var completion = await _completeChatAsync(messages, options, cancellationToken).ConfigureAwait(false);
        var json = ReadJsonContent(completion);
        var payload = JsonSerializer.Deserialize<T>(json, JsonOpts)
            ?? throw new InvalidOperationException($"{schemaName} JSON deserialized to null.");

        return (payload, ReadUsage(completion));
    }

    private static string ReadJsonContent(ChatCompletion completion)
    {
        ArgumentNullException.ThrowIfNull(completion);

        if (!string.IsNullOrEmpty(completion.Refusal))
        {
            throw new InvalidOperationException($"Model refused: {completion.Refusal}");
        }

        if (completion.FinishReason == ChatFinishReason.Length)
        {
            throw new InvalidOperationException("Output truncated because MaxOutputTokenCount was reached.");
        }

        if (completion.FinishReason != ChatFinishReason.Stop)
        {
            throw new InvalidOperationException($"Unexpected finish reason: {completion.FinishReason}.");
        }

        if (completion.Content.Count == 0)
        {
            throw new InvalidOperationException("Model returned no JSON content.");
        }

        var text = completion.Content[0].Text;
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new InvalidOperationException("Model returned empty JSON content.");
        }

        return text;
    }

    private static TokenUsage ReadUsage(ChatCompletion completion)
    {
        var usage = completion.Usage
            ?? throw new InvalidOperationException("Completion did not include token usage.");
        return new TokenUsage(usage.InputTokenCount, usage.OutputTokenCount);
    }

    private static Func<ChatMessage[], ChatCompletionOptions, CancellationToken, Task<ChatCompletion>> CreateProductionCompleter(
        HttpClient httpClient)
        => async (messages, options, cancellationToken) =>
        {
            var chatClient = CreateChatClient(httpClient, ReadApiKey());
            ClientResult<ChatCompletion> result = await chatClient
                .CompleteChatAsync(messages, options, cancellationToken)
                .ConfigureAwait(false);
            return result.Value;
        };

    private static ChatClient CreateChatClient(HttpClient httpClient, string apiKey)
    {
        var options = new OpenAIClientOptions
        {
            Transport = new HttpClientPipelineTransport(httpClient),
            RetryPolicy = new ClientRetryPolicy(maxRetries: 0),
            NetworkTimeout = Timeout.InfiniteTimeSpan,
        };

        return new ChatClient(Model, new ApiKeyCredential(apiKey), options);
    }

    private static string ReadApiKey()
    {
        var apiKey = Environment.GetEnvironmentVariable(OpenAiApiKeyEnvironmentKey);
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new InvalidOperationException($"{OpenAiApiKeyEnvironmentKey} is not set.");
        }

        return apiKey;
    }

}
