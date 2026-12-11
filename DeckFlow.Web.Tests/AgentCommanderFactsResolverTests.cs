using System.Net;
using System.Text.Json;
using DeckFlow.Core.Agent;
using DeckFlow.Web.Extensions;
using DeckFlow.Web.Services;
using DeckFlow.Web.Services.Http;
using DeckFlow.Web.Services.Modular;
using DeckFlow.Web.Services.Scryfall;
using Microsoft.Extensions.DependencyInjection;
using RestSharp;
using Xunit;

namespace DeckFlow.Web.Tests;

public sealed class AgentCommanderFactsResolverTests
{
    private static readonly Guid CommanderId = new("00000000-0000-0000-0000-000000000001");
    private static readonly Guid OtherId = new("00000000-0000-0000-0000-000000000002");

    [Fact]
    public async Task Resolve_CommanderSlot_ReturnsTypeOracleKeywords()
    {
        var card = Card(CommanderId);
        var doubleFaced = Card(OtherId) with
        {
            TypeLine = "Legendary Creature — Human // Legendary Creature — Spirit",
            OracleText = null,
            CardFaces =
            [
                new("Front", null, "Legendary Creature — Human", "Partner", null, null),
                new("Back", null, "Legendary Creature — Spirit", "Flying", null, null)
            ]
        };
        var resolver = new AgentCommanderFactsResolver(new FakeResolver([card, doubleFaced]));

        await resolver.LoadAsync([CommanderId, OtherId]);

        var facts = Assert.IsType<AgentCommanderFacts>(resolver.GetFacts(CommanderId));
        Assert.Equal(card.TypeLine, facts.TypeLine);
        Assert.Equal(card.OracleText, facts.OracleText);
        Assert.Equal(new[] { "Partner" }, facts.Keywords);
        Assert.Empty(facts.FaceTexts!);
        var faceFacts = Assert.IsType<AgentCommanderFacts>(resolver.GetFacts(OtherId));
        Assert.Equal(doubleFaced.TypeLine, faceFacts.TypeLine);
        Assert.Equal(string.Empty, faceFacts.OracleText);
        Assert.Equal(new[] { "Partner", "Flying" }, faceFacts.FaceTexts);
    }

    [Fact]
    public async Task Resolve_MissingFact_EligibilityUnknown()
    {
        var card = Card(CommanderId);
        ScryfallCard[] incompleteCards =
        [
            card with { TypeLine = null! },
            card with { OracleText = null },
            card with { Keywords = null },
            card with
            {
                Layout = "transform",
                CardFaces = null
            },
            card with
            {
                CardFaces =
                [
                    new("Front", null, card.TypeLine, card.OracleText, null, null),
                    new("Back", null, "Creature — Spirit", null, null, null)
                ]
            },
            card with
            {
                CardFaces =
                [
                    new("Front", null, card.TypeLine, card.OracleText, null, null),
                    new("Back", null, null, "Flying", null, null)
                ]
            }
        ];
        var missingResolver = new AgentCommanderFactsResolver(new FakeResolver([Card(OtherId)]));
        Assert.Null(missingResolver.GetFacts(CommanderId));
        await missingResolver.LoadAsync([CommanderId]);
        Assert.Null(missingResolver.GetFacts(CommanderId));
        Assert.Null(missingResolver.GetFacts(OtherId));
        AssertEligibilityUnknown(missingResolver);

        foreach (var incomplete in incompleteCards)
        {
            var resolver = new AgentCommanderFactsResolver(new FakeResolver([incomplete]));
            await resolver.LoadAsync([CommanderId]);
            AssertEligibilityUnknown(resolver);
        }

        var emptyCard = card with
        {
            OracleText = "",
            Keywords = []
        };
        var emptyFactsResolver = new AgentCommanderFactsResolver(new FakeResolver([emptyCard]));
        await emptyFactsResolver.LoadAsync([CommanderId]);
        var known = Assert.IsType<AgentCommanderFacts>(emptyFactsResolver.GetFacts(CommanderId));
        Assert.Equal(string.Empty, known.OracleText);
        Assert.Empty(known.Keywords!);
    }

    [Fact]
    public async Task Resolve_UsesSharedCollectionResolver()
    {
        var ids = Enumerable.Range(1, ScryfallLimits.CollectionBatchSize + 1)
            .Select(value => new Guid(value, 0, 0, new byte[8])).ToArray();
        var fake = new FakeResolver([Card(ids[0]), Card(ids[^1]), Card(CommanderId)]);
        var resolver = new AgentCommanderFactsResolver(fake);
        using var cancellation = new CancellationTokenSource();

        await resolver.LoadAsync([.. ids, ids[0]], cancellation.Token);

        Assert.Equal(2, fake.Requests.Count);
        Assert.Equal(ids.Take(ScryfallLimits.CollectionBatchSize), fake.Requests[0]);
        Assert.Equal(new[] { ids[^1] }, fake.Requests[1]);
        Assert.All(fake.CancellationTokens, token => Assert.Equal(cancellation.Token, token));
        Assert.NotNull(resolver.GetFacts(ids[0]));
        Assert.NotNull(resolver.GetFacts(ids[^1]));
        Assert.Null(resolver.GetFacts(CommanderId));
        Assert.Null(resolver.GetFacts(ids[1]));
        Assert.Equal(2, fake.Requests.Count);

        await resolver.LoadAsync([ids[1]]);
        Assert.Null(resolver.GetFacts(ids[0]));
        Assert.Null(resolver.GetFacts(ids[1]));
    }

    [Fact]
    public void Resolve_FromProductionComposition_Registered()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMemoryCache();
        services.AddOptions();
        services.AddHttpClient();
        services.AddDeckFlowResiliencePipelines();
        services.AddDeckFlowHttpClients();
        services.AddDeckFlowScryfallServices();

        using var provider = services.BuildServiceProvider();
        var concrete = provider.GetRequiredService<AgentCommanderFactsResolver>();
        var port = Assert.IsType<AgentCommanderFactsResolver>(provider.GetRequiredService<IAgentCommanderFacts>());
        Assert.NotSame(concrete, port);
        Assert.NotSame(port, provider.GetRequiredService<IAgentCommanderFacts>());
    }

    private static void AssertEligibilityUnknown(IAgentCommanderFacts facts)
    {
        var deck = new AgentCardQuantity[]
        {
            new()
            {
                CardId = CommanderId,
                Quantity = 1,
                Zone = AgentZone.CommandZone
            }
        };
        var spec = new AgentRunSpec
        {
            Mode = AgentMode.Build,
            Commanders =
            [
                new AgentCommanderSlot
                {
                    CardId = CommanderId,
                    Slot = 1
                }
            ]
        };
        var names = new Dictionary<Guid, string> { [CommanderId] = "Commander" };
        var result = new AgentDeckValidator(facts, null).Validate(spec, deck, names, requireComplete: false);
        Assert.Equal(AgentDeckValidationStatus.BlockedUnknown, result.Status);
        Assert.Contains(result.Unknowns, issue => issue.Reason == AgentDeckValidationReason.CommanderEligibilityUnknown);
    }

    private static ScryfallCard Card(Guid id) => new(
        "Commander", null, "Legendary Creature — Human", "Partner", null, null, ["Partner"], [],
        null, null, null, Id: id.ToString());

    private sealed class FakeResolver(IReadOnlyList<ScryfallCard> cards) : IScryfallCardResolver
    {
        private readonly List<Guid[]> _requests = [];
        private readonly List<CancellationToken> _cancellationTokens = [];
        public IReadOnlyList<Guid[]> Requests => _requests;
        public IReadOnlyList<CancellationToken> CancellationTokens => _cancellationTokens;

        public Task<RestResponse<ScryfallCollectionResponse>> ExecuteCollectionAsync(
            RestRequest request, CancellationToken cancellationToken, Action? onRequestAdmitted)
        {
            Assert.Equal(Method.Post, request.Method);
            Assert.Equal("cards/collection", request.Resource);
            var body = request.Parameters.Single(parameter => parameter.Type == ParameterType.RequestBody);
            var identifiers = JsonSerializer.SerializeToElement(body.Value).GetProperty("identifiers");
            _requests.Add(identifiers.EnumerateArray().Select(identifier => identifier.GetProperty("id").GetGuid()).ToArray());
            _cancellationTokens.Add(cancellationToken);
            onRequestAdmitted?.Invoke();
            return Task.FromResult(new RestResponse<ScryfallCollectionResponse>(request)
            {
                StatusCode = HttpStatusCode.OK,
                Data = new ScryfallCollectionResponse(cards.ToList(), [])
            });
        }

        public Task<ScryfallCard?> SearchFallbackCardAsync(string cardName, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<ScryfallCard?> SearchPrintingFallbackCardAsync(string cardName, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<ScryfallCard?> ResolveSingleAsync(string cardName, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
