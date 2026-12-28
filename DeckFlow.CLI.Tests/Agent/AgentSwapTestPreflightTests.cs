using DeckFlow.CLI.Agent;
using DeckFlow.Core.Agent;

namespace DeckFlow.Core.Tests.Agent;

public sealed class AgentSwapTestPreflightTests
{
    [Theory]
    [InlineData(AgentMode.Trim, AgentPoolMode.OriginalOnly, 1, false, false, AgentErrorCode.ObservationUnsupported,
        "Swap tests are supported only in Tune and Analyze runs.")]
    [InlineData(AgentMode.Build, AgentPoolMode.AllLegal, 3, true, true, AgentErrorCode.ObservationUnsupported,
        "Swap tests are supported only in Tune and Analyze runs.")]
    [InlineData(AgentMode.Tune, AgentPoolMode.OriginalOnly, 1, false, false, AgentErrorCode.UnsupportedPool,
        "Swap tests are unsupported for original-pool-only runs.")]
    [InlineData(AgentMode.Tune, AgentPoolMode.AllLegal, 1, false, false, AgentErrorCode.ObservationUnsupported,
        "Swap tests cover brackets 3 to 5. This run uses bracket 1.")]
    [InlineData(AgentMode.Analyze, AgentPoolMode.OriginalOnly, 2, false, false, AgentErrorCode.ObservationUnsupported,
        "Swap tests cover brackets 3 to 5. This run uses bracket 2.")]
    [InlineData(AgentMode.Tune, AgentPoolMode.AllLegal, 3, false, true, AgentErrorCode.UnsupportedProvider,
        "Swap tests need card-name permission for Scryfall.")]
    [InlineData(AgentMode.Tune, AgentPoolMode.AllLegal, 3, true, false, AgentErrorCode.UnsupportedProvider,
        "Swap tests need card-name permission for Commander Spellbook.")]
    [InlineData(AgentMode.Tune, AgentPoolMode.AllLegal, 3, false, false, AgentErrorCode.UnsupportedProvider,
        "Swap tests need card-name permission for Scryfall and Commander Spellbook.")]
    public void CheckRun_RefusesWithFirstMatchingCodeAndMessage(
        AgentMode mode, AgentPoolMode pool, int bracket, bool scryfall, bool spellbook,
        AgentErrorCode code, string message)
    {
        var error = Assert.Throws<AgentCommandException>(() =>
            AgentSwapTestPreflight.CheckRun(State(mode, pool, bracket, scryfall, spellbook)));
        Assert.Equal(code, error.Code);
        Assert.Equal(message, error.Message);
    }

    [Theory]
    [InlineData("{}", "Supply 1 to 20 variants, each with at least one swap.")]
    [InlineData("""{"variants":null}""", "Supply 1 to 20 variants, each with at least one swap.")]
    [InlineData("""{"variants":[]}""", "Supply 1 to 20 variants, each with at least one swap.")]
    [InlineData("""{"variants":[null]}""", "Supply 1 to 20 variants, each with at least one swap.")]
    [InlineData("""{"variants":[{}]}""", "Supply 1 to 20 variants, each with at least one swap.")]
    [InlineData("""{"variants":[{"swaps":null}]}""", "Supply 1 to 20 variants, each with at least one swap.")]
    [InlineData("""{"variants":[{"swaps":[]}]}""", "Supply 1 to 20 variants, each with at least one swap.")]
    [InlineData("""{"swaps":[null]}""", "Every swap needs a card out and a card in.")]
    [InlineData("""{"swaps":[{"in":"Incoming"}]}""", "Every swap needs a card out and a card in.")]
    [InlineData("""{"swaps":[{"out":"Cut"}]}""", "Every swap needs a card out and a card in.")]
    [InlineData("""{"swaps":[{"out":null,"in":"Incoming"}]}""", "Every swap needs a card out and a card in.")]
    [InlineData("""{"swaps":[{"out":"Cut","in":null}]}""", "Every swap needs a card out and a card in.")]
    [InlineData("""{"swaps":[{"out":" ","in":"Incoming"}]}""", "Every swap needs a card out and a card in.")]
    [InlineData("""{"swaps":[{"out":"Cut","in":" "}]}""", "Every swap needs a card out and a card in.")]
    [InlineData("""{"swaps":[{"out":" Missing ","in":"Incoming"}]}""", "'Missing' is not in the deck.")]
    [InlineData("""{"swaps":[{"out":"Commander","in":"Incoming"}]}""", "'Commander' is a commander.")]
    [InlineData("""{"swaps":[{"out":"Locked","in":"Incoming"}]}""", "'Locked' is on the keep list.")]
    [InlineData("""{"swaps":[{"out":"Package","in":"Incoming"}]}""", "'Package' is on the keep list.")]
    [InlineData("""{"swaps":[{"out":"Cut","in":" cUt "}]}""", "'Cut' is swapped for itself.")]
    [InlineData("""{"swaps":[{"out":"Cut","in":"Incoming"},{"out":" cUt ","in":"Other"}]}""", "'cUt' is removed twice in one variant.")]
    [InlineData("""{"swaps":[{"out":"Cut","in":" Commander "}]}""", "'Commander' is already in the deck.")]
    [InlineData("""{"swaps":[{"out":"Cut","in":"Incoming"},{"out":"Island","in":" incoming "}]}""", "'incoming' is added twice in one variant.")]
    [InlineData("""{"swaps":[{"out":"Cut","in":" Other "}]}""", "'Other' is not in the run's allowed cards.", AgentPoolMode.ApprovedList)]
    [InlineData("""{"swaps":[{"out":"Cut","in":"Incoming"}]},{"swaps":[{"out":"cut","in":"incoming"}]}""",
        "The swap 'Cut > Incoming' is listed twice.")]
    [InlineData("""{"swaps":[{"out":"Cut","in":"Incoming"},{"out":"Island","in":"Other"}]},{"swaps":[{"out":"Island","in":"Other"},{"out":"Cut","in":"Incoming"}]}""",
        "The swap 'Cut > Incoming, Island > Other' is listed twice.")]
    [InlineData("""{"swaps":[{"out":"Commander","in":"Incoming"}]},{"swaps":[{"out":"Missing","in":"Other"}]}""",
        "'Missing' is not in the deck.")]
    [InlineData("""{"swaps":[{"out":"Missing","in":"Incoming"}]},{"swaps":[null]}""",
        "Every swap needs a card out and a card in.")]
    [InlineData("""{"swaps":[{"out":"Missing","in":"Incoming"},{"out":"Commander","in":"Other"}]}""", "'Missing' is not in the deck.")]
    [InlineData("""{"swaps":[{"out":"Commander","in":"Incoming"}]}""", "'Commander' is a commander.", AgentPoolMode.AllLegal, true)]
    [InlineData("""{"swaps":[{"out":"Locked","in":"Locked"}]}""", "'Locked' is on the keep list.")]
    [InlineData("""{"swaps":[{"out":"Cut","in":"Cut"},{"out":"Cut","in":"Incoming"}]}""", "'Cut' is swapped for itself.")]
    [InlineData("""{"swaps":[{"out":"Cut","in":"Commander"},{"out":"Cut","in":"Incoming"}]}""", "'Cut' is removed twice in one variant.")]
    [InlineData("""{"swaps":[{"out":"Cut","in":"Commander"},{"out":"Island","in":"Commander"}]}""", "'Commander' is already in the deck.")]
    [InlineData("""{"swaps":[{"out":"Cut","in":"Other"},{"out":"Island","in":"Other"}]}""", "'Other' is added twice in one variant.", AgentPoolMode.ApprovedList)]
    [InlineData("""{"swaps":[{"out":"Cut","in":"Other"}]},{"swaps":[{"out":"Cut","in":"Other"}]}""",
        "'Other' is not in the run's allowed cards.", AgentPoolMode.ApprovedList)]
    public void Check_RefusesWithFirstMatchingCodeAndMessage(
        string json, string message, AgentPoolMode pool = AgentPoolMode.AllLegal, bool lockCommander = false)
    {
        AgentSwapTestInput input = json.StartsWith("{\"swaps\"", StringComparison.Ordinal)
            ? Parse("{\"variants\":[" + json + "]}")
            : Parse(json);
        AssertInvalid(input, State(pool: pool, lockCommander: lockCommander), message);
    }

    [Fact]
    public void Check_OverTwentyVariants_RefusedBeforeCheckingNames()
    {
        string variants = string.Join(",", Enumerable.Repeat("""{"swaps":[null]}""", 21));
        AssertInvalid(Parse("{\"variants\":[" + variants + "]}"), State(),
            "Supply at most 20 variants. This file has 21.");
    }

    /// <summary>Checks overlapping structural refusals before later validation.</summary>
    [Theory]
    [InlineData(21, """{"swaps":[]}""", "Supply 1 to 20 variants, each with at least one swap.")]
    [InlineData(1, """{"swaps":[{"out":"Missing","in":""}]}""", "Every swap needs a card out and a card in.")]
    public void Check_OverlappingStructuralRefusals_ReportsEarlier(int count, string variant, string message)
    {
        string variants = string.Join(",", Enumerable.Repeat(variant, count));
        AssertInvalid(Parse("{\"variants\":[" + variants + "]}"), State(), message);
    }

    [Fact]
    public void Parse_UnknownMember_Rejected()
    {
        Assert.Throws<AgentCommandException>(() => Parse("""{"variants":[],"bracket":5}"""));
        Assert.Throws<AgentCommandException>(() => Parse("""{"variants":[{"swaps":[{"out":"Cut","in":"Incoming","other":true}]}]}"""));
    }

    [Fact]
    public void Check_BasicLandCutTwice_Allowed()
    {
        var plan = Check(Parse("""{"variants":[{"swaps":[{"out":"Island","in":"Incoming"},{"out":"Island","in":"Other"}]}]}"""));
        Assert.Equal(2, Assert.Single(plan.Variants).Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Check_DifferentPairCounts_Allowed(bool largerFirst)
    {
        const string single = """{"swaps":[{"out":"Island","in":"Forest"}]}""";
        const string doubleSwap = """{"swaps":[{"out":"Island","in":"Forest"},{"out":"Island","in":"Forest"}]}""";
        var variants = largerFirst ? new[] { doubleSwap, single } : new[] { single, doubleSwap };
        var plan = Check(Parse("{\"variants\":[" + string.Join(",", variants) + "]}"));
        Assert.Equal(largerFirst ? new[] { 2, 1 } : new[] { 1, 2 }, plan.Variants.Select(variant => variant.Count));
    }

    [Fact]
    public void Check_SamePairCounts_Refused()
    {
        const string variant = """{"swaps":[{"out":"Island","in":"Forest"},{"out":"Island","in":"Forest"}]}""";
        AssertInvalid(Parse("{\"variants\":[" + variant + "," + variant + "]}"), State(),
            "The swap 'Island > Forest, Island > Forest' is listed twice.");
    }

    [Fact]
    public void Check_UnknownTypeCutTwice_LeftToPreparation()
    {
        var plan = Check(Parse("""{"variants":[{"swaps":[{"out":"Unknown","in":"Incoming"},{"out":"Unknown","in":"Other"}]}]}"""));
        Assert.Equal(2, Assert.Single(plan.Variants).Count);
    }

    [Fact]
    public void Check_FrontFaceAndAccentNames_Match()
    {
        var plan = Check(Parse("""{"variants":[{"swaps":[{"out":" Etude ","in":" incoming "}]}]}"""));
        var swap = Assert.Single(Assert.Single(plan.Variants));
        Assert.Equal("Étude // Encore", swap.Out);
        Assert.Equal("incoming", swap.In);
    }

    [Fact]
    public void Check_PackageCardNotInVersion_LeftOutOfKeep()
    {
        var plan = Check(Parse("""{"variants":[{"swaps":[{"out":"Cut","in":"Other"}]}]}"""));
        Assert.Equal(new[] { "Locked", "Package" }, plan.Keep);
    }

    [Fact]
    public void Check_BasicLandAlreadyInDeck_Allowed()
    {
        var plan = Check(Parse("""{"variants":[{"swaps":[{"out":"Cut","in":"Island"},{"out":"Unknown","in":"Island"}]}]}"""));
        Assert.Equal(2, Assert.Single(plan.Variants).Count);
    }

    [Fact]
    public void Check_AnalyzeOriginalOnly_AnyCardAllowed()
    {
        var state = State(AgentMode.Analyze, AgentPoolMode.OriginalOnly);
        AgentSwapTestPreflight.CheckRun(state);
        var plan = Check(Parse("""{"variants":[{"swaps":[{"out":"Cut","in":"Unlisted"}]}]}"""), state);
        Assert.Equal("Unlisted", Assert.Single(Assert.Single(plan.Variants)).In);
    }

    [Fact]
    public void Check_MissingBracket_UsesFourAndFlagsIt()
    {
        var plan = Check(Parse("""{"variants":[{"swaps":[{"out":"Cut","in":"Incoming"}]}]}"""), State(bracket: null));
        Assert.Equal(4, plan.Bracket);
        Assert.True(plan.BracketDefaulted);
    }

    /// <summary>Checks that preflight preserves an explicit bracket.</summary>
    [Fact]
    public void Check_ExplicitBracket_PreservesFiveWithoutDefaulting()
    {
        var plan = Check(Parse("""{"variants":[{"swaps":[{"out":"Cut","in":"Incoming"}]}]}"""), State(bracket: 5));
        Assert.Equal(5, plan.Bracket);
        Assert.False(plan.BracketDefaulted);
    }

    private static AgentSwapTestInput Parse(string json) => AgentCommandJson.Parse<AgentSwapTestInput>(
        System.Text.Encoding.UTF8.GetBytes(json), "swap test");

    private static void AssertInvalid(AgentSwapTestInput input, AgentRunState state, string message)
    {
        var error = Assert.Throws<AgentCommandException>(() => Check(input, state));
        Assert.Equal(AgentErrorCode.InvalidRunInput, error.Code);
        Assert.Equal(message, error.Message);
    }

    private static AgentSwapTestPlan Check(AgentSwapTestInput input, AgentRunState? state = null) =>
        AgentSwapTestPreflight.Check(input, state ?? State(), Revision, Catalog);

    private static readonly AgentCommandCardCatalog Catalog = new(new Dictionary<Guid, AgentRunCatalogCard>
    {
        [Id(1)] = new() { Name = "Cut", TypeLine = "Artifact" },
        [Id(2)] = new() { Name = "Commander", TypeLine = "Legendary Creature" },
        [Id(3)] = new() { Name = "Locked", TypeLine = "Artifact" },
        [Id(4)] = new() { Name = "Package", TypeLine = "Artifact" },
        [Id(5)] = new() { Name = "Island", TypeLine = "Basic Land — Island" },
        [Id(6)] = new() { Name = "Unknown" },
        [Id(7)] = new() { Name = "Étude // Encore", TypeLine = "Sorcery" },
        [Id(8)] = new() { Name = "Incoming", TypeLine = "Creature" },
        [Id(9)] = new() { Name = "Other", TypeLine = "Creature" }
    });

    private static readonly AgentDeckRevision Revision = new()
    {
        Entries = [Entry(1), Entry(2) with { Zone = AgentZone.CommandZone }, Entry(3), Entry(4),
            Entry(5) with { Quantity = 2 }, Entry(6), Entry(7)]
    };

    private static AgentRunState State(AgentMode mode = AgentMode.Tune, AgentPoolMode pool = AgentPoolMode.AllLegal,
        int? bracket = 5, bool scryfall = true, bool spellbook = true, bool lockCommander = false) => new()
        {
            RunId = Guid.Empty,
            CurrentRevisionId = Revision.RevisionId,
            RunSpec = new()
            {
                Mode = mode,
                Pool = new() { Mode = pool, Entries = [Entry(8)] },
                ToolSettings = new() { Bracket = bracket },
                Constraints = new()
                {
                    LockedCards = lockCommander ? [Entry(2), Entry(3)] : [Entry(3)],
                    RequiredPackages = [new() { Cards = [Entry(4), Entry(9)] }]
                },
                Authorization = new()
                {
                    Providers =
                [
                    new() { Provider = AgentProvider.Scryfall, AllowedData = scryfall ? [AgentProviderData.CardName] : [] },
                    new() { Provider = AgentProvider.Spellbook, AllowedData = spellbook ? [AgentProviderData.CardName] : [] }
                ]
                }
            }
        };

    private static AgentCardQuantity Entry(int id) => new() { CardId = Id(id), Quantity = 1 };
    private static Guid Id(int id) => new(id, 0, 0, new byte[8]);
}
