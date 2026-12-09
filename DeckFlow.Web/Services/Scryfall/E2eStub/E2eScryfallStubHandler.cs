using System.Collections.ObjectModel;
using System.Net;
using System.Text;
using System.Text.Json;

namespace DeckFlow.Web.Services.Scryfall.E2eStub;

internal sealed class E2eScryfallStubHandler : HttpMessageHandler
{
    internal const string OutageSentinelPrefix = "E2E Outage Sentinel";
    internal const string FixtureResourcePrefix = "DeckFlow.Web.E2eScryfallStub.Fixtures.";

    private static readonly Lazy<IReadOnlyDictionary<string, JsonElement>> FixtureCards = new(ReadFixtures);
    private readonly ILogger<E2eScryfallStubHandler> _logger;

    internal E2eScryfallStubHandler(ILogger<E2eScryfallStubHandler> logger)
    {
        _logger = logger;
    }

    internal static IReadOnlyDictionary<string, JsonElement> LoadFixtureCards() => FixtureCards.Value;

    private static IReadOnlyDictionary<string, JsonElement> ReadFixtures()
    {
        var assembly = typeof(E2eScryfallStubHandler).Assembly;
        var cards = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
        foreach (var resource in assembly.GetManifestResourceNames().Where(name => name.StartsWith(FixtureResourcePrefix, StringComparison.Ordinal)))
        {
            using var stream = assembly.GetManifestResourceStream(resource)!;
            using var document = JsonDocument.Parse(stream);
            foreach (var card in document.RootElement.GetProperty("data").EnumerateArray())
            {
                cards.Add(card.GetProperty("name").GetString()!, card.Clone());
            }
        }

        return new ReadOnlyDictionary<string, JsonElement>(cards);
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.Method != HttpMethod.Post || request.RequestUri?.AbsolutePath != "/cards/collection")
        {
            _logger.LogError("E2E Scryfall stub rejected {Method} {Path}", request.Method, request.RequestUri?.AbsolutePath);
            return BadRequest("expected POST /cards/collection");
        }

        var names = new List<string>();
        try
        {
            using var document = JsonDocument.Parse(request.Content is null
                ? string.Empty
                : await request.Content.ReadAsStringAsync(cancellationToken));
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("identifiers", out var identifiers) ||
                identifiers.ValueKind != JsonValueKind.Array ||
                identifiers.GetArrayLength() == 0)
            {
                return RejectBody();
            }

            foreach (var identifier in identifiers.EnumerateArray())
            {
                if (identifier.ValueKind != JsonValueKind.Object ||
                    !identifier.TryGetProperty("name", out var name) ||
                    name.ValueKind != JsonValueKind.String)
                {
                    return RejectBody();
                }

                names.Add(name.GetString()!);
            }
        }
        catch (JsonException)
        {
            return RejectBody();
        }

        if (names.Any(name => name.Trim().StartsWith(OutageSentinelPrefix, StringComparison.OrdinalIgnoreCase)))
        {
            _logger.LogWarning("E2E Scryfall stub simulating a Scryfall outage for {NameCount} names", names.Count);
            // Why: 05-03's throw-versus-503 table chooses status 0: no Polly retry, but the resolver sets its outage gate.
            throw new HttpRequestException("Scryfall e2e outage simulation.");
        }

        var cards = LoadFixtureCards();
        var unknown = names.Where(name => !cards.ContainsKey(name)).ToArray();
        if (unknown.Length > 0)
        {
            _logger.LogError("E2E Scryfall stub rejected unknown card names {Names}", string.Join(", ", unknown));
            return BadRequest("unknown card names: " + string.Join(", ", unknown));
        }

        return JsonResponse(HttpStatusCode.OK, new
        {
            @object = "list",
            not_found = Array.Empty<object>(),
            data = names.Select(name => cards[name]).ToArray(),
        });
    }

    private HttpResponseMessage RejectBody()
    {
        _logger.LogError("E2E Scryfall stub rejected malformed collection body");
        return BadRequest("expected non-empty identifiers array with string names");
    }

    // Why: 400 is neither retried nor classified as an upstream failure by the resolver's outage gate.
    private static HttpResponseMessage BadRequest(string reason) => JsonResponse(HttpStatusCode.BadRequest, new
    {
        @object = "error",
        code = "bad_request",
        status = 400,
        details = "E2E Scryfall stub: " + reason,
    });

    private static HttpResponseMessage JsonResponse(HttpStatusCode status, object body) => new(status)
    {
        Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json"),
    };
}
