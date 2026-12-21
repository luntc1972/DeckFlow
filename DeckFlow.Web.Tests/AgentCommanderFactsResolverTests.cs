using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Integration.Scryfall;
using DeckFlow.Core.Modular;
using DeckFlow.Hosting.Http;
using DeckFlow.Web.Extensions;
using DeckFlow.Web.Services;
using DeckFlow.Core.Integration;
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
    public async Task Resolve_FromProductionComposition_Registered()
    {
        const string comment = "Production rulings fixture.";
        using var handler = new StubHttpMessageHandler();
        handler.Enqueue(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(new
            {
                data = new[] { new { published_at = "2026-01-01", source = "wotc", comment } },
            }), Encoding.UTF8, "application/json"),
        });

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMemoryCache();
        services.AddOptions();
        services.AddHttpClient();
        services.AddDeckFlowResiliencePipelines();
        services.AddDeckFlowHttpClients();
        services.AddDeckFlowScryfallServices();
        services.AddHttpClient("scryfall-rest").ConfigurePrimaryHttpMessageHandler(() => handler);

        using var provider = services.BuildServiceProvider();
        var concrete = provider.GetRequiredService<AgentCommanderFactsResolver>();
        var port = Assert.IsType<AgentCommanderFactsResolver>(provider.GetRequiredService<IAgentCommanderFacts>());
        Assert.NotSame(concrete, port);
        Assert.NotSame(port, provider.GetRequiredService<IAgentCommanderFacts>());

        var rulingsSource = provider.GetRequiredService<IScryfallRulingsSource>();
        Assert.Same(provider.GetRequiredService<ICardLookupService>(), rulingsSource);

        var rulings = Assert.IsType<AgentCardRulings>(await concrete.GetRulingsAsync(CommanderId));
        Assert.Equal(comment, Assert.Single(rulings.Items).Comment);
        var cached = await rulingsSource.GetRulingsAsync(CommanderId.ToString("D"));
        Assert.Equal(comment, Assert.Single(cached.Rulings).Comment);
        var request = Assert.Single(handler.RecordedRequests);
        Assert.Equal("GET", request.Method);
        Assert.Equal($"/cards/{CommanderId:D}/rulings", request.RequestUri!.AbsolutePath);
    }

    [Fact]
    public async Task Resolve_AnyCard_FlavorTextNeverReturned()
    {
        const string flavor = "Secret flavor line";
        const string oracle = "Draw one card.\nFlashback {2}{U}";
        var card = Card(OtherId) with
        {
            Name = "Test Spell // Test Land",
            Layout = "modal_dfc",
            ProducedMana = ["U"],
            ManaCost = "{U}",
            TypeLine = "Instant // Land",
            OracleText = null,
            Keywords = ["Flashback"],
            ColorIdentity = ["U"],
            Legalities = new Dictionary<string, string> { ["commander"] = "legal", ["standard"] = "not_legal" },
            CardFaces =
            [
                new ScryfallCardFace("Test Spell", "{U}", "Instant", oracle, null, null),
                new ScryfallCardFace("Test Land", "", "Land", "{T}: Add {U}.", null, null),
            ],
        };
        var raw = JsonSerializer.Serialize(new
        {
            data = new[]
            {
                new
                {
                    id = OtherId,
                    colors = new[] { "U" },
                    flavor_text = flavor,
                    card_faces = new[]
                    {
                        new { colors = new[] { "U" }, flavor_text = flavor },
                        new { colors = Array.Empty<string>(), flavor_text = flavor },
                    },
                },
            },
        });
        var collection = new FakeResolver([Card(CommanderId), card], raw);
        var rulingSource = new FakeRulingsSource("Draw one card.");
        var resolver = new AgentCommanderFactsResolver(collection, rulingSource);

        var facts = Assert.Single((await resolver.ResolveAsync([OtherId]))!);

        Assert.Equal(new[] { OtherId }, Assert.Single(collection.Requests));
        Assert.Equal(OtherId, facts.CardId);
        Assert.Equal(card.Name, facts.Name);
        Assert.Equal(card.TypeLine, facts.TypeLine);
        Assert.Equal("{U}", facts.ManaCost);
        Assert.Equal("modal_dfc", facts.Layout);
        Assert.Equal(new[] { "U" }, facts.ProducedMana);
        Assert.Equal(new[] { "U" }, facts.Colors);
        Assert.Equal(new[] { "U" }, facts.ColorIdentity);
        Assert.Equal(new[] { "Flashback" }, facts.Keywords);
        Assert.Equal("legal", facts.Legalities!["commander"]);
        Assert.Equal("not_legal", facts.Legalities["standard"]);
        Assert.Collection(facts.Faces!,
            face =>
            {
                Assert.Equal(oracle, face.OracleText);
                Assert.Equal(new[] { "U" }, face.Colors);
                Assert.Equal("Flashback {2}{U}", Assert.Single(face.AlternateCostEvidence));
            },
            face => Assert.Empty(face.Colors!));
        Assert.DoesNotContain(flavor, JsonSerializer.Serialize(facts));
        Assert.Empty(rulingSource.RequestedIds);

        const string alternateCost = "You may exile a blue card from your hand rather than pay this spell's mana cost.";
        var forceOfWill = Card(CommanderId) with
        {
            Name = "Force of Will",
            TypeLine = "Instant",
            ManaCost = "{3}{U}{U}",
            OracleText = "Counter target spell.\n" + alternateCost,
        };
        var missingFaces = card with { Layout = "modal_dfc", CardFaces = null };
        var additionalResolver = new AgentCommanderFactsResolver(new FakeResolver([forceOfWill, missingFaces]));

        var additionalFacts = await additionalResolver.ResolveAsync([CommanderId, OtherId]);
        Assert.Collection(additionalFacts!,
            spell =>
            {
                Assert.Equal(CommanderId, spell.CardId);
                Assert.Equal(alternateCost, Assert.Single(spell.AlternateCostEvidence));
            },
            multiface =>
            {
                Assert.Equal(OtherId, multiface.CardId);
                Assert.Null(multiface.OracleText);
                Assert.Null(multiface.Faces);
            });
    }

    [Theory]
    [InlineData("Mana Crypt", "legal", "banned")]
    [InlineData("Griselbrand", "banned", "legal")]
    [InlineData("Island", "not_legal", "banned")]
    [InlineData("Island", "legal", "legal")]
    public async Task ResolveAsync_UpstreamCommanderStatus_MatchesValidatorAndPreservesOtherFormats(
        string name, string upstreamStatus, string expectedStatus)
    {
        var card = Card(OtherId) with
        {
            Name = name,
            Legalities = new Dictionary<string, string>
            {
                ["commander"] = upstreamStatus,
                ["legacy"] = "legal",
                ["modern"] = "not_legal",
            },
        };
        var resolver = new AgentCommanderFactsResolver(new FakeResolver([card]));

        var facts = Assert.Single((await resolver.ResolveAsync([OtherId]))!);
        var legalities = Assert.IsAssignableFrom<IReadOnlyDictionary<string, string>>(facts.Legalities);
        var validatorFacts = ModularCardLegalityRules.CreateFacts(card.Name, card.TypeLine, [card.OracleText],
            card.ColorIdentity ?? [], card.Legalities);
        Assert.NotNull(validatorFacts);
        Assert.Equal(expectedStatus, validatorFacts.IsBanned ? "banned" : "legal");
        Assert.Equal(expectedStatus, legalities["commander"]);
        Assert.Equal("legal", legalities["legacy"]);
        Assert.Equal("not_legal", legalities["modern"]);
    }

    [Fact]
    public async Task Resolve_TextLengthCap_Truncates()
    {
        const int cap = 4096;
        var oracle = new string('o', cap + 17);
        var faceOracle = new string('f', cap - 1) + "\U0001F600";
        var comment = new string('r', cap + 11);
        var card = Card(OtherId) with
        {
            OracleText = oracle,
            CardFaces = [new ScryfallCardFace("First", "{U}", "Instant", faceOracle, null, null)],
        };
        var rulingSource = new FakeRulingsSource(comment, count: 21);
        var resolver = new AgentCommanderFactsResolver(new FakeResolver([card]), rulingSource);

        var facts = Assert.Single((await resolver.ResolveAsync([OtherId]))!);
        var rulings = Assert.IsType<AgentCardRulings>(await resolver.GetRulingsAsync(facts.CardId));

        Assert.Equal(oracle[..cap], facts.OracleText);
        Assert.Equal(faceOracle[..(cap - 1)], Assert.Single(facts.Faces!).OracleText);
        Assert.True(facts.Truncated);
        Assert.Equal(OtherId.ToString("D"), Assert.Single(rulingSource.RequestedIds));
        Assert.Equal(20, rulings.Items.Count);
        Assert.All(rulings.Items, item => Assert.Equal(comment[..cap], item.Comment));
        Assert.True(rulings.Truncated);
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

    private sealed class FakeRulingsSource(string comment, int count = 1) : IScryfallRulingsSource
    {
        public List<string> RequestedIds { get; } = [];

        public Task<ScryfallRulingsResult> GetRulingsAsync(string scryfallId, CancellationToken cancellationToken = default)
        {
            RequestedIds.Add(scryfallId);
            var rulings = Enumerable.Repeat(new ScryfallRuling("2026-01-01", "wotc", comment), count).ToArray();
            return Task.FromResult(new ScryfallRulingsResult(true, rulings));
        }
    }

    private sealed class FakeResolver(IReadOnlyList<ScryfallCard> cards, string? content = null) : IScryfallCardResolver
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
                Content = content,
                Data = new ScryfallCollectionResponse(cards.ToList(), [])
            });
        }

        public Task<ScryfallCard?> SearchFallbackCardAsync(string cardName, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<ScryfallCard?> SearchPrintingFallbackCardAsync(string cardName, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<ScryfallCard?> ResolveSingleAsync(string cardName, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
