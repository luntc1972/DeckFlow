using Polly;
using Polly.Registry;
using RestSharp;

namespace DeckFlow.Core.Integration;

/// <summary>
/// Posts a deck request to the Commander Spellbook <c>find-my-combos</c> endpoint through the
/// shared <c>spellbook</c> resilience pipeline. The host supplies the named <see cref="HttpClient"/>.
/// </summary>
public sealed class CommanderSpellbookTransport
{
    /// <summary>Name of the <see cref="HttpClient"/> registration the host must provide.</summary>
    public const string HttpClientName = "commander-spellbook";

    internal const string ApiUrl = "https://backend.commanderspellbook.com/find-my-combos";

    private readonly Func<HttpClient> _createHttpClient;
    private readonly ResiliencePipeline<RestResponse> _resiliencePipeline;

    /// <summary>Creates a transport that obtains its client per POST and resolves the pipeline once.</summary>
    /// <param name="createHttpClient">Returns the client configured by <see cref="ConfigureHttpClient"/>.</param>
    /// <param name="pipelineProvider">Provides the <c>spellbook</c> pipeline; an empty pipeline is used when absent.</param>
    public CommanderSpellbookTransport(
        Func<HttpClient> createHttpClient,
        ResiliencePipelineProvider<string> pipelineProvider)
    {
        ArgumentNullException.ThrowIfNull(createHttpClient);
        ArgumentNullException.ThrowIfNull(pipelineProvider);
        _createHttpClient = createHttpClient;
        _resiliencePipeline = pipelineProvider.GetPipeline<RestResponse>("spellbook") ?? ResiliencePipeline<RestResponse>.Empty;
    }

    /// <summary>Applies the base address and user agent the Spellbook client requires.</summary>
    /// <param name="client">The client to configure.</param>
    public static void ConfigureHttpClient(HttpClient client)
    {
        ArgumentNullException.ThrowIfNull(client);
        client.BaseAddress = new Uri("https://backend.commanderspellbook.com/");
        client.DefaultRequestHeaders.UserAgent.ParseAdd("DeckFlow/1.0");
    }

    /// <summary>Posts <paramref name="requestBody"/> as JSON and returns the response content.</summary>
    /// <param name="requestBody">The JSON request body.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The response content, or null when the response has none.</returns>
    /// <exception cref="HttpRequestException">Thrown when the response is not successful.</exception>
    public Task<string?> PostJsonAsync(string requestBody, CancellationToken cancellationToken) =>
        PostJsonCoreAsync(ApiUrl, requestBody, cancellationToken);

    internal Task<string?> PostPageJsonAsync(
        string requestBody, int limit, int offset, CancellationToken cancellationToken) =>
        PostJsonCoreAsync(FormattableString.Invariant($"{ApiUrl}?limit={limit}&offset={offset}"),
            requestBody, cancellationToken);

    private async Task<string?> PostJsonCoreAsync(string url, string requestBody, CancellationToken cancellationToken)
    {
        var httpClient = _createHttpClient();
        var restClient = new RestClient(httpClient);
        var request = new RestRequest(url, Method.Post);
        request.AddStringBody(requestBody, ContentType.Json);

        var response = await _resiliencePipeline.ExecuteAsync(
            async ct => await restClient.ExecuteAsync(request, ct).ConfigureAwait(false),
            cancellationToken).ConfigureAwait(false);

        if (!response.IsSuccessful)
        {
            throw new HttpRequestException(
                $"Spellbook POST failed: HTTP {(int)response.StatusCode}",
                inner: null,
                statusCode: response.StatusCode);
        }

        return response.Content;
    }
}
