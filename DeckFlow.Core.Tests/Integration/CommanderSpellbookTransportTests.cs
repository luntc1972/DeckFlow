using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DeckFlow.Core.Integration;
using Microsoft.Extensions.DependencyInjection;
using Polly.Registry;
using Xunit;

namespace DeckFlow.Core.Tests.Integration;

/// <summary>
/// Verifies the Core Spellbook POST end to end against an in-memory handler and the real
/// registered <c>spellbook</c> resilience pipeline. No live network is used.
/// </summary>
public sealed class CommanderSpellbookTransportTests
{
    private const string RequestBody = "{\"main\":[{\"card\":\"Sol Ring\",\"quantity\":1}],\"commanders\":[]}";
    private const string ResponsePayload = "{\"results\":{\"included\":[],\"almostIncluded\":[]}}";

    [Fact]
    public async Task PostJsonAsync_RegisteredPipeline_PostsJsonToFindMyCombosAndReturnsContent()
    {
        var handler = new RecordingHandler(HttpStatusCode.OK, ResponsePayload);
        using var httpClient = new HttpClient(handler);
        CommanderSpellbookTransport.ConfigureHttpClient(httpClient);
        using var provider = BuildProvider();
        var transport = new CommanderSpellbookTransport(
            () => httpClient,
            provider.GetRequiredService<ResiliencePipelineProvider<string>>());

        var content = await transport.PostJsonAsync(RequestBody, CancellationToken.None);

        Assert.Equal(ResponsePayload, content);
        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("https://backend.commanderspellbook.com/find-my-combos", request.Uri.ToString());
        Assert.Equal(RequestBody, request.Body);
        Assert.Equal("application/json", request.MediaType);
    }

    private static ServiceProvider BuildProvider()
    {
        var services = new ServiceCollection();
        services.AddDeckFlowResiliencePipelines();
        return services.BuildServiceProvider();
    }

    private sealed record RecordedRequest(HttpMethod Method, Uri Uri, string Body, string? MediaType);

    private sealed class RecordingHandler(HttpStatusCode status, string responseBody) : HttpMessageHandler
    {
        public List<RecordedRequest> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var body = request.Content is null
                ? string.Empty
                : await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            Requests.Add(new RecordedRequest(
                request.Method,
                request.RequestUri!,
                body,
                request.Content?.Headers.ContentType?.MediaType));
            return new HttpResponseMessage(status)
            {
                Content = new StringContent(responseBody, Encoding.UTF8, "application/json"),
            };
        }
    }
}
