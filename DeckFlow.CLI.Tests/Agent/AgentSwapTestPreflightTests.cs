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
