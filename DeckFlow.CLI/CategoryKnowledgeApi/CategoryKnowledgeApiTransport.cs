using System.Net;
using DeckFlow.Core.Integration.CategoryKnowledgeApi;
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
            // Why: The owner key header must reach only the configured host.
            FollowRedirects = false,
            ConfigureMessageHandler = handler is null ? null : _ => handler,
        });

    /// <summary>Builds a request for <paramref name="route"/> carrying the owner key header.</summary>
    internal static RestRequest NewRequest(CategoryKnowledgeApiClientOptions options, string route, Method method)
        => new RestRequest(CategoryKnowledgeApiRoutes.Prefix + "/" + route, method)
            .AddHeader(CategoryKnowledgeApiProtocol.AgentKeyHeaderName, options.ApiKey);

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
        _ when (int)response.StatusCode is >= 300 and <= 399 => CategoryKnowledgeUnavailableReason.Redirected,
        _ when (int)response.StatusCode >= 500 => CategoryKnowledgeUnavailableReason.ServerError,
        _ => CategoryKnowledgeUnavailableReason.BadResponse,
    };

    /// <summary>Describes a redirect without exposing the raw Location header.</summary>
    internal static string DescribeRedirect(RestResponse response)
    {
        var location = response.Headers?
            .FirstOrDefault(header => string.Equals(header.Name, "Location", StringComparison.OrdinalIgnoreCase))?
            .Value?
            .ToString();
        if (location?.StartsWith("//", StringComparison.Ordinal) == true)
        {
            location = "https:" + location;
        }

        var host = Uri.TryCreate(location, UriKind.Absolute, out var target) && target.Host.Length <= 253
            ? string.Concat(target.Host.Where(character => !char.IsControl(character)))
            : string.Empty;
        var apiKey = response.Request?.Parameters
            .FirstOrDefault(parameter => parameter.Type == ParameterType.HttpHeader
                && string.Equals(parameter.Name, CategoryKnowledgeApiProtocol.AgentKeyHeaderName, StringComparison.OrdinalIgnoreCase))?
            .Value?.ToString();
        if (!string.IsNullOrEmpty(apiKey))
        {
            host = host.Replace(apiKey, "[redacted]", StringComparison.OrdinalIgnoreCase);
        }

        var destination = host.Length == 0 ? string.Empty : $" to {host}";
        return $"the base URL redirected{destination}. Set {CategoryKnowledgeApiClientOptions.UrlEnvVar} to the final address";
    }
}
