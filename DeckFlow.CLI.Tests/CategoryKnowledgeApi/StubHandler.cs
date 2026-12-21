using DeckFlow.Core.Integration.CategoryKnowledgeApi;

namespace DeckFlow.Core.Tests.CategoryKnowledgeApi;

/// <summary>
/// Records every request (method, path, query, agent key, body) and answers with a scripted response.
/// </summary>
internal sealed class StubHandler : HttpMessageHandler
{
    private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _respond;
    private readonly List<SentRequest> _requests = new();

    public StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond)
        : this((request, _) => Task.FromResult(respond(request)))
    {
    }

    public StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) => _respond = respond;

    public IReadOnlyList<SentRequest> Requests
    {
        get
        {
            lock (_requests)
            {
                return _requests.ToArray();
            }
        }
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var key = request.Headers.TryGetValues(CategoryKnowledgeApiProtocol.AgentKeyHeaderName, out var values) ? string.Join(",", values) : null;
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        lock (_requests)
        {
            _requests.Add(new SentRequest(request.Method.Method, request.RequestUri!.AbsolutePath, request.RequestUri.Query, key, body));
        }

        return await _respond(request, cancellationToken);
    }

    internal sealed record SentRequest(string Method, string Path, string Query, string? AgentKey, string? Body);
}
