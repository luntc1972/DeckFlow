using System.Net;
using System.Text.Json;
using DeckFlow.Core.Integration.Scryfall;
using DeckFlow.Web.Services;
using RestSharp;
using Xunit;

namespace DeckFlow.Web.Tests;

internal sealed class FakeScryfallLegalityResolver : IScryfallCardResolver
{
    private readonly List<string[]> _requests = new();

    public IReadOnlyList<string[]> Requests
    {
        get
        {
            lock (_requests)
            {
                return _requests.ToArray();
            }
        }
    }

    public Func<RestRequest, string[], int, Task<RestResponse<ScryfallCollectionResponse>>>? Respond { get; init; }

    public bool AnswerEverything { get; init; } = true;

    public IReadOnlyDictionary<string, ScryfallCard> Overrides { get; init; } = new Dictionary<string, ScryfallCard>(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<string> NotFound { get; init; } = [];

    public bool WaitForCancellation { get; init; }

    public int? WaitForCancellationOnCall { get; init; }

    public bool WaitBeforeAdmission { get; init; }

    public int AdmittedRequests { get; private set; }

    /// <summary>Optional test hook raised at the same point the request is admitted upstream.</summary>
    public Action? OnRequestAdmitted { get; init; }

    public async Task<RestResponse<ScryfallCollectionResponse>> ExecuteCollectionAsync(RestRequest request, CancellationToken cancellationToken, Action? onRequestAdmitted = null)
    {
        Assert.Equal(Method.Post, request.Method);
        Assert.Equal("cards/collection", request.Resource);
        var body = request.Parameters.Single(parameter => parameter.Type == ParameterType.RequestBody);
        var names = JsonSerializer.SerializeToElement(body.Value).GetProperty("identifiers")
            .EnumerateArray().Select(identifier => identifier.GetProperty("name").GetString()!).ToArray();
        int call;
        lock (_requests)
        {
            _requests.Add(names);
            call = _requests.Count;
        }

        if (!WaitBeforeAdmission || !(WaitForCancellation || WaitForCancellationOnCall == call))
        {
            AdmittedRequests++;
            onRequestAdmitted?.Invoke();
            OnRequestAdmitted?.Invoke();
        }

        if (WaitForCancellation || WaitForCancellationOnCall == call)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
        }

        if (Respond is not null)
        {
            return await Respond(request, names, call);
        }

        if (!AnswerEverything)
        {
            return Response(request, [CreateCard("Alt A Card", "Creature — Test", "banned"), CreateCard("Command Card", "Legendary Creature — Test", "legal")]);
        }

        return Response(request,
            names.Where(name => !NotFound.Contains(name, StringComparer.OrdinalIgnoreCase))
                .Select(name => Overrides.TryGetValue(name, out var card) ? card : CreateCard(name)).ToList(),
            names.Where(name => NotFound.Contains(name, StringComparer.OrdinalIgnoreCase))
                .Select(ScryfallCollectionNameIdentifier.ForName).ToList());
    }

    public Task<ScryfallCard?> SearchFallbackCardAsync(string cardName, CancellationToken cancellationToken)
        => throw new NotSupportedException();

    public Task<ScryfallCard?> SearchPrintingFallbackCardAsync(string cardName, CancellationToken cancellationToken)
        => throw new NotSupportedException();

    public Task<ScryfallCard?> ResolveSingleAsync(string cardName, CancellationToken cancellationToken)
        => throw new NotSupportedException();

    public static RestResponse<ScryfallCollectionResponse> LegalResponse(RestRequest request, string[] names)
        => new(request)
        {
            StatusCode = HttpStatusCode.OK,
            Data = new ScryfallCollectionResponse(names.Select(name => CreateCard(name, "Legendary Creature — Test", "legal")).ToList(), []),
        };

    public static ScryfallCard CreateCard(string name, string typeLine = "Artifact", string status = "legal", string? oracleText = null, IReadOnlyList<string>? colorIdentity = null)
        => new(name, null, typeLine, oracleText, null, null, null, colorIdentity ?? [], null, null, null,
            Legalities: new Dictionary<string, string> { ["commander"] = status });

    private static RestResponse<ScryfallCollectionResponse> Response(
        RestRequest request, List<ScryfallCard> cards, List<ScryfallCollectionNameIdentifier>? notFound = null)
        => new(request)
        {
            StatusCode = HttpStatusCode.OK,
            Data = new ScryfallCollectionResponse(cards, notFound ?? []),
        };

}
