using System.Text.Json;
using DeckFlow.CLI.Agent;
using DeckFlow.Core.Agent;

namespace DeckFlow.Core.Tests.Agent;

public sealed class AgentSwapTestPreflightTests
{
    private static readonly Guid Commander = Guid.Parse("00000000-0000-0000-0000-000000000001");
    private static readonly Guid Sword = Guid.Parse("00000000-0000-0000-0000-000000000002");
    private static readonly Guid Forest = Guid.Parse("00000000-0000-0000-0000-000000000003");
    private static readonly Guid Signet = Guid.Parse("00000000-0000-0000-0000-000000000004");
    private static readonly Guid Idol = Guid.Parse("00000000-0000-0000-0000-000000000005");
    private static readonly AgentCommandCardCatalog Catalog = new(new Dictionary<Guid, AgentRunCatalogCard>
    {
        [Commander] = new() { Name = "Test Commander", TypeLine = "Legendary Creature" },
        [Sword] = new() { Name = "Épée", TypeLine = "Artifact" },
        [Forest] = new() { Name = "Forest", TypeLine = "Basic Land — Forest" },
        [Signet] = new() { Name = "Arcane Signet", TypeLine = "Artifact" },
        [Idol] = new() { Name = "Old Idol", TypeLine = "Artifact" },
    });
    private static readonly AgentDeckRevision Deck = new()
    {
        Entries =
        [
            new() { CardId = Commander, Zone = AgentZone.CommandZone, Quantity = 1 },
            new() { CardId = Sword, Quantity = 1 },
            new() { CardId = Forest, Quantity = 30 },
            new() { CardId = Idol, Quantity = 1 },
        ],
    };

    [Theory]
    [InlineData(AgentMode.Trim, AgentPoolMode.ApprovedList, 4, true, true, AgentErrorCode.ObservationUnsupported)]
    [InlineData(AgentMode.Build, AgentPoolMode.ApprovedList, 4, true, true, AgentErrorCode.ObservationUnsupported)]
    [InlineData(AgentMode.Tune, AgentPoolMode.OriginalOnly, 4, true, true, AgentErrorCode.UnsupportedPool)]
    [InlineData(AgentMode.Analyze, AgentPoolMode.OriginalOnly, 1, true, true, AgentErrorCode.ObservationUnsupported)]
    [InlineData(AgentMode.Analyze, AgentPoolMode.ApprovedList, 2, true, true, AgentErrorCode.ObservationUnsupported)]
    [InlineData(AgentMode.Tune, AgentPoolMode.ApprovedList, 4, false, true, AgentErrorCode.UnsupportedProvider)]
    [InlineData(AgentMode.Tune, AgentPoolMode.ApprovedList, 4, true, false, AgentErrorCode.UnsupportedProvider)]
    [InlineData(AgentMode.Tune, AgentPoolMode.ApprovedList, 4, false, false, AgentErrorCode.UnsupportedProvider)]
    public void CheckRun_DisallowedSettings_RefusesBeforePreparation(
        AgentMode mode, AgentPoolMode pool, int bracket, bool scryfall, bool spellbook, AgentErrorCode expected)
    {
        Assert.Equal(expected, Assert.Throws<AgentCommandException>(
            () => AgentSwapTestPreflight.CheckRun(State(mode, pool, bracket, scryfall, spellbook))).Code);
    }

    [Theory]
    [InlineData("{}", "Supply 1 to 20 variants, each with at least one swap.")]
    [InlineData("""{"variants":[null]}""", "Supply 1 to 20 variants, each with at least one swap.")]
    [InlineData("""{"variants":[{"swaps":[]}]}""", "Supply 1 to 20 variants, each with at least one swap.")]
    [InlineData("""{"variants":[{"swaps":[null]}]}""", "Every swap needs a card out and a card in.")]
    [InlineData("""{"variants":[{"swaps":[{"out":"Épée","in":" "}]}]}""", "Every swap needs a card out and a card in.")]
    [InlineData("""{"variants":[{"swaps":[{"out":"Missing","in":"Arcane Signet"}]}]}""", "'Missing' is not in the deck.")]
    [InlineData("""{"variants":[{"swaps":[{"out":"Test Commander","in":"Arcane Signet"}]}]}""", "'Test Commander' is a commander.")]
    [InlineData("""{"variants":[{"swaps":[{"out":"Épée","in":"Epee"}]}]}""", "'Épée' is swapped for itself.")]
    [InlineData("""{"variants":[{"swaps":[{"out":"Forest","in":"Épée"}]}]}""", "'Épée' is already in the deck.")]
    [InlineData("""{"variants":[{"swaps":[{"out":"Épée","in":"Arcane Signet"},{"out":"Epee","in":"Island"}]}]}""", "'Epee' is removed twice in one variant.")]
    [InlineData("""{"variants":[{"swaps":[{"out":"Épée","in":"Arcane Signet"},{"out":"Forest","in":"Arcane Signet"}]}]}""", "'Arcane Signet' is added twice in one variant.")]
    [InlineData("""{"variants":[{"swaps":[{"out":"Épée","in":"Island"}]}]}""", "'Island' is not in the run's allowed cards.")]
    public void Check_UnusableVariant_IdentifiesExactInput(string json, string expected)
    {
        var input = JsonSerializer.Deserialize<AgentSwapTestInput>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        var error = Assert.Throws<AgentCommandException>(() => AgentSwapTestPreflight.Check(input, State(), Deck, Catalog));
        Assert.Equal(AgentErrorCode.InvalidRunInput, error.Code);
        Assert.Equal(expected, error.Message);
    }

    [Fact]
    public void Check_ImmutableDeckNamesAndKeepList_BuildsCanonicalPlan()
    {
        var state = State();
        state = state with
        {
            RunSpec = state.RunSpec with
            {
                Constraints = new()
                {
                    LockedCards = [new() { CardId = Idol, Quantity = 1 }],
                    RequiredPackages = [new() { Cards = [new() { CardId = Forest, Quantity = 1 }] }],
                },
            },
        };
        var plan = AgentSwapTestPreflight.Check(new([new([new("  Epee  ", "Arcane Signet")])]), state, Deck, Catalog);

        Assert.Equal(4, plan.Bracket);
        Assert.True(plan.BracketDefaulted);
        Assert.Equal(["Forest", "Old Idol"], plan.Keep);
        Assert.Equal("Épée", Assert.Single(Assert.Single(plan.Variants)).Out);
    }

    [Fact]
    public void Check_ReorderedAccentEquivalentPairs_RejectsDuplicateVariant()
    {
        var input = new AgentSwapTestInput(
        [
            new([new("Epee", "Arcane Signet"), new("Forest", "Island")]),
            new([new("Forest", "Island"), new("Épée", "Arcane Signet")]),
        ]);
        var error = Assert.Throws<AgentCommandException>(
            () => AgentSwapTestPreflight.Check(input, State(AgentMode.Analyze), Deck, Catalog));

        Assert.Equal("The swap 'Epee > Arcane Signet, Forest > Island' is listed twice.", error.Message);
    }

    [Fact]
    public void Check_RequiredPackageCard_ProtectsCurrentDeckEntry()
    {
        var state = State();
        state = state with
        {
            RunSpec = state.RunSpec with
            {
                Constraints = new() { RequiredPackages = [new() { Cards = [new() { CardId = Sword, Quantity = 1 }] }] },
            },
        };
        var error = Assert.Throws<AgentCommandException>(() =>
            AgentSwapTestPreflight.Check(new([new([new("Epee", "Arcane Signet")])]), state, Deck, Catalog));

        Assert.Equal("'Epee' is on the keep list.", error.Message);
    }

    [Fact]
    public void Check_MoreThanTwentyVariants_RefusesScreen()
    {
        var input = new AgentSwapTestInput(Enumerable.Repeat(new AgentSwapTestVariant([new("Forest", "Arcane Signet")]), 21).ToArray());
        var error = Assert.Throws<AgentCommandException>(() => AgentSwapTestPreflight.Check(input, State(), Deck, Catalog));

        Assert.Equal("Supply at most 20 variants. This file has 21.", error.Message);
    }

    [Theory]
    [InlineData("Basic Land", 1, false)]
    [InlineData(null, 1, false)]
    [InlineData("Basic Land", 2, true)]
    public void Check_RepeatCuts_BoundsKnownAndUnknownTypesByPinnedQuantity(string? typeLine, int quantity, bool valid)
    {
        var deck = Deck with
        {
            Entries = Deck.Entries.Select(card => card.CardId == Forest ? card with { Quantity = quantity } : card).ToArray(),
        };
        var cards = new Dictionary<Guid, AgentRunCatalogCard>(Catalog.Cards)
        {
            [Forest] = Catalog.Cards[Forest] with { TypeLine = typeLine },
        };
        var catalog = new AgentCommandCardCatalog(cards);
        var input = new AgentSwapTestInput([new([new("Forest", "Arcane Signet"), new("forest", "Island")])]);
        var state = State(AgentMode.Analyze);
        if (valid)
        {
            Assert.Equal(2, Assert.Single(AgentSwapTestPreflight.Check(input, state, deck, catalog).Variants).Count);
            return;
        }

        var error = Assert.Throws<AgentCommandException>(() => AgentSwapTestPreflight.Check(input, state, deck, catalog));
        Assert.Equal(AgentErrorCode.InvalidRunInput, error.Code);
        Assert.Equal("'forest' is removed twice in one variant.", error.Message);
    }

    [Theory]
    [InlineData("Arcane Signet // Unrelated", "Arcane Signet")]
    [InlineData("Epee", "Épée")]
    public void Check_ApprovedAlias_UsesCanonicalCatalogName(string incoming, string expected)
    {
        var input = new AgentSwapTestInput([new([new("Forest", incoming)])]);
        var deck = Deck with { Entries = Deck.Entries.Where(card => card.CardId != Sword).ToArray() };
        var state = State();
        state = state with
        {
            RunSpec = state.RunSpec with
            {
                Pool = state.RunSpec.Pool with
                {
                    Entries = [.. state.RunSpec.Pool.Entries, new() { CardId = Sword, Quantity = 1 }],
                },
            },
        };

        Assert.Equal(expected, Assert.Single(Assert.Single(AgentSwapTestPreflight.Check(input, state, deck, Catalog).Variants)).In);
    }

    [Fact]
    public void Check_AmbiguousApprovedAlias_RequiresAnExactCardName()
    {
        var cards = new Dictionary<Guid, AgentRunCatalogCard>(Catalog.Cards)
        {
            [Signet] = Catalog.Cards[Signet] with { Name = "Split // First Side" },
            [Sword] = Catalog.Cards[Sword] with { Name = "Split // Second Side" },
        };
        var catalog = new AgentCommandCardCatalog(cards);
        var deck = Deck with { Entries = Deck.Entries.Where(card => card.CardId != Sword).ToArray() };
        var state = State();
        state = state with
        {
            RunSpec = state.RunSpec with
            {
                Pool = state.RunSpec.Pool with
                {
                    Entries = [.. state.RunSpec.Pool.Entries, new() { CardId = Sword, Quantity = 1 }],
                },
            },
        };
        var error = Assert.Throws<AgentCommandException>(() =>
            AgentSwapTestPreflight.Check(new([new([new("Forest", "Split")])]), state, deck, catalog));

        Assert.Equal("'Split' matches multiple allowed cards. Use the complete card name.", error.Message);
        var exact = AgentSwapTestPreflight.Check(new([new([new("Forest", "Split // Second Side")])]), state, deck, catalog);
        Assert.Equal("Split // Second Side", Assert.Single(Assert.Single(exact.Variants)).In);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Check_ExplicitDistinctApprovedCardsWithSameFront_KeepsBothAlternatives(bool separateVariants)
    {
        var catalog = SplitCatalog();
        var deck = Deck with { Entries = Deck.Entries.Where(card => card.CardId != Sword).ToArray() };
        var state = State();
        state = state with
        {
            RunSpec = state.RunSpec with
            {
                Pool = state.RunSpec.Pool with
                {
                    Entries = [.. state.RunSpec.Pool.Entries, new() { CardId = Sword, Quantity = 1 }],
                },
            },
        };
        var first = new AgentSwapTestPair("Forest", "Split // First Side");
        var second = new AgentSwapTestPair(separateVariants ? "Forest" : "Old Idol", "Split // Second Side");
        AgentSwapTestInput input = separateVariants ? new([new([first]), new([second])]) : new([new([first, second])]);

        var plan = AgentSwapTestPreflight.Check(input, state, deck, catalog);

        Assert.Equal(["Split // First Side", "Split // Second Side"], plan.Variants.SelectMany(variant => variant).Select(swap => swap.In));
    }

    [Fact]
    public void Check_ExplicitOutgoingNameWithSharedFront_UsesExactPinnedEntry()
    {
        var deck = Deck with { Entries = [new() { CardId = Signet, Quantity = 1 }, .. Deck.Entries] };
        var plan = AgentSwapTestPreflight.Check(new([new([new("Split // Second Side", "Island")])]),
            State(AgentMode.Analyze), deck, SplitCatalog());

        Assert.Equal("Split // Second Side", Assert.Single(Assert.Single(plan.Variants)).Out);
        var error = Assert.Throws<AgentCommandException>(() =>
            AgentSwapTestPreflight.Check(new([new([new("Split", "Island")])]),
                State(AgentMode.Analyze), deck, SplitCatalog()));
        Assert.Contains("multiple cards in the deck", error.Message);
    }

    private static AgentCommandCardCatalog SplitCatalog() => new(new Dictionary<Guid, AgentRunCatalogCard>
    {
        [Commander] = Catalog.Cards[Commander],
        [Forest] = Catalog.Cards[Forest],
        [Idol] = Catalog.Cards[Idol],
        [Signet] = Catalog.Cards[Signet] with { Name = "Split // First Side" },
        [Sword] = Catalog.Cards[Sword] with { Name = "Split // Second Side" },
    });

    private static AgentRunState State(
        AgentMode mode = AgentMode.Tune, AgentPoolMode pool = AgentPoolMode.ApprovedList,
        int? bracket = null, bool scryfall = true, bool spellbook = true)
    {
        return new()
        {
            RunId = Guid.Empty,
            CurrentRevisionId = Deck.RevisionId,
            RunSpec = new()
            {
                Mode = mode,
                ToolSettings = new() { Bracket = bracket },
                Pool = new() { Mode = pool, Entries = [new() { CardId = Signet, Quantity = 1 }] },
                Authorization = new()
                {
                    Providers =
                    [
                        new() { Provider = AgentProvider.Scryfall, AllowedData = scryfall ? [AgentProviderData.CardName] : [] },
                        new() { Provider = AgentProvider.Spellbook, AllowedData = spellbook ? [AgentProviderData.CardName] : [] },
                    ],
                },
            },
        };
    }
}
