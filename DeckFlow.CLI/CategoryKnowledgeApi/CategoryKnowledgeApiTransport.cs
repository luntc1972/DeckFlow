using System.Net;
using DeckFlow.Web.Infrastructure;
using DeckFlow.Web.Services.CategoryKnowledgeApi;
using Polly;
using RestSharp;

namespace DeckFlow.CLI.CategoryKnowledgeApi;

/// <summary>
/// Request building, pipeline execution and failure classification shared by the reader and the preflight.
/// </summary>
internal static class CategoryKnowledgeApiTransport
{
    /// <summary>
    /// Builds the client for <see cref="CategoryKnowledgeApiClientOptions.BaseUrl"/>; a non-null
    /// <paramref name="handler"/> replaces the network stack (tests only).
    /// </summary>
    internal static RestClient NewClient(CategoryKnowledgeApiClientOptions options, HttpMessageHandler? handler)
        => new(new RestClientOptions
        {
            BaseUrl = options.BaseUrl,
            ConfigureMessageHandler = handler is null ? null : _ => handler,
        });

    /// <summary>Builds a request for <paramref name="route"/> carrying the owner key header.</summary>
    internal static RestRequest NewRequest(CategoryKnowledgeApiClientOptions options, string route, Method method)
        => new RestRequest(CategoryKnowledgeApiRoutes.Prefix + "/" + route, method)
            .AddHeader(AgentApiKeyGateAttribute.HeaderName, options.ApiKey);

    /// <summary>
    /// Runs one request through <paramref name="pipeline"/>. Throws <see cref="OperationCanceledException"/> when the
    /// caller cancels and Polly's <c>TimeoutRejectedException</c> when the pipeline times out.
    /// </summary>
    internal static ValueTask<RestResponse> ExecuteAsync(
        RestClient client,
        ResiliencePipeline<RestResponse> pipeline,
        Func<RestRequest> createRequest,
        CancellationToken cancellationToken)
        => pipeline.ExecuteAsync(
            async attemptToken =>
            {
                var result = await client.ExecuteAsync(createRequest(), attemptToken);

                // Why: RestSharp reports cancellation as an Aborted response; throwing lets Polly tell an
                // attempt timeout from caller cancellation.
                attemptToken.ThrowIfCancellationRequested();
                return result;
            },
            cancellationToken);

    /// <summary>Classifies a completed but unsuccessful response.</summary>
    internal static CategoryKnowledgeUnavailableReason Classify(RestResponse response) => response switch
    {
        // Why: RestSharp sets ResponseStatus.Error for HTTP error statuses too; status 0 means no response arrived.
        { StatusCode: 0 } => CategoryKnowledgeUnavailableReason.Unreachable,
        { StatusCode: HttpStatusCode.NotFound } => CategoryKnowledgeUnavailableReason.KeyRejectedOrDark,
        { StatusCode: HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests } => CategoryKnowledgeUnavailableReason.ServerError,
        _ when (int)response.StatusCode >= 500 => CategoryKnowledgeUnavailableReason.ServerError,
        _ => CategoryKnowledgeUnavailableReason.BadResponse,
    };
}
