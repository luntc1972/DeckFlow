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
    [InlineData(AgentMode.Tune, AgentPoolMode.AllLegal, 6, true, true, AgentErrorCode.ObservationUnsupported,
        "Swap tests cover brackets 3 to 5. This run uses bracket 6.")]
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
    [InlineData("""{"swaps":[{"out":"Étude / Wrong Face","in":"Incoming"}]}""", "'Étude / Wrong Face' is not in the deck.")]
    [InlineData("""{"swaps":[{"out":" Missing ","in":"Incoming"}]}""", "'Missing' is not in the deck.")]
    [InlineData("""{"swaps":[{"out":"Commander","in":"Incoming"}]}""", "'Commander' is a commander.")]
    [InlineData("""{"swaps":[{"out":"Locked","in":"Incoming"}]}""", "'Locked' is on the keep list.")]
    [InlineData("""{"swaps":[{"out":"Package","in":"Incoming"}]}""", "'Package' is on the keep list.")]
    [InlineData("""{"swaps":[{"out":"Cut","in":"Cut // Cut"}]}""", "'Cut' is swapped for itself.")]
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
        var revision = Revision with
        {
            Entries = Revision.Entries.Select(entry => entry.CardId == Id(6) ? entry with { Quantity = 2 } : entry).ToArray()
        };
        var input = Parse("""{"variants":[{"swaps":[{"out":"Unknown","in":"Incoming"},{"out":"Unknown","in":"Other"}]}]}""");
        var plan = AgentSwapTestPreflight.Check(input, State(), revision, Catalog);
        Assert.Equal(2, Assert.Single(plan.Variants).Count);
    }

    [Theory]
    [InlineData(" Etude ")]
    [InlineData("Etude / Encore")]
    public void Check_FrontFaceAndAccentNames_Match(string outgoing)
    {
        var plan = Check(new AgentSwapTestInput([new([new(outgoing, " incoming ")])]));
        var swap = Assert.Single(Assert.Single(plan.Variants));
        Assert.Equal("Étude // Encore", swap.Out);
        Assert.Equal("incoming", swap.In);
    }

    [Theory]
    [InlineData("Épée // Epee", null, "'Épée' is swapped for itself.")]
    [InlineData("Epee", null, "'Épée' is swapped for itself.")]
    [InlineData("Arcane Signet", "Epee", "'Epee' is removed twice in one variant.")]
    public void Check_AccentEquivalentNames_RefusesSelfSwapOrDuplicateCut(
        string incoming, string? secondOutgoing, string message)
    {
        var input = new AgentSwapTestInput(
            [new(secondOutgoing is null ? [new("Épée", incoming)] : [new("Épée", incoming), new(secondOutgoing, "Other")])]);

        var error = Assert.Throws<AgentCommandException>(() =>
            AgentSwapTestPreflight.Check(input, PinnedState(AgentMode.Analyze), Deck, PinnedCatalog));
        Assert.Equal(AgentErrorCode.InvalidRunInput, error.Code);
        Assert.Equal(message, error.Message);
    }

    [Fact]
    public void Check_RepeatedFaceOutgoing_UsesOfficialSingleFaceName()
    {
        var plan = Check(new AgentSwapTestInput([new([new("Cut // Cut", "Incoming")])]));

        var swap = Assert.Single(Assert.Single(plan.Variants));
        Assert.Equal("Cut", swap.Out);
    }

    [Theory]
    [InlineData("Fire // Ice", "Fire // Fire")]
    [InlineData("Fire // Ice", "Fire / Fire")]
    [InlineData("A", "A // A // B")]
    public void Check_OutgoingNameWithDifferentFaces_IsNotInDeck(string storedName, string outgoing)
    {
        var input = new AgentSwapTestInput([new([new(outgoing, "Island")])]);

        var error = Assert.Throws<AgentCommandException>(() =>
            AgentSwapTestPreflight.Check(input, PinnedState(AgentMode.Analyze), Deck, CatalogWithSwordName(storedName)));

        Assert.Equal(AgentErrorCode.InvalidRunInput, error.Code);
        Assert.Equal($"'{outgoing}' is not in the deck.", error.Message);
    }

    [Fact]
    public void Check_AnalyzeIncomingWithRepeatedFace_KeepsTypedNameWhenDeckBackFaceDiffers()
    {
        var input = new AgentSwapTestInput([new([new("Old Idol", "Fire // Fire")])]);

        var plan = AgentSwapTestPreflight.Check(input, PinnedState(AgentMode.Analyze), Deck,
            CatalogWithSwordName("Fire // Ice"));

        Assert.Equal("Fire // Fire", Assert.Single(Assert.Single(plan.Variants)).In);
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

    [Fact]
    public void Check_ImmutableDeckNamesAndKeepList_BuildsCanonicalPlan()
    {
        var state = PinnedState();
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
        var plan = AgentSwapTestPreflight.Check(new([new([new("  Epee  ", "Arcane Signet")])]), state, Deck, PinnedCatalog);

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
            () => AgentSwapTestPreflight.Check(input, PinnedState(AgentMode.Analyze), Deck, PinnedCatalog));

        Assert.Equal("The swap 'Epee > Arcane Signet, Forest > Island' is listed twice.", error.Message);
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
        var cards = new Dictionary<Guid, AgentRunCatalogCard>(PinnedCatalog.Cards)
        {
            [Forest] = PinnedCatalog.Cards[Forest] with { TypeLine = typeLine },
        };
        var catalog = new AgentCommandCardCatalog(cards);
        var input = new AgentSwapTestInput([new([new("Forest", "Arcane Signet"), new("forest", "Island")])]);
        var state = PinnedState(AgentMode.Analyze);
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
    [InlineData("Epee", "Épée")]
    public void Check_ApprovedAlias_UsesCanonicalCatalogName(string incoming, string expected)
    {
        var input = new AgentSwapTestInput([new([new("Forest", incoming)])]);
        var deck = Deck with { Entries = Deck.Entries.Where(card => card.CardId != Sword).ToArray() };
        var state = PinnedState();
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

        Assert.Equal(expected, Assert.Single(Assert.Single(AgentSwapTestPreflight.Check(input, state, deck, PinnedCatalog).Variants)).In);
    }

    [Theory]
    [InlineData("Split")]
    public void Check_AmbiguousApprovedAlias_RequiresAnExactCardName(string incoming)
    {
        var cards = new Dictionary<Guid, AgentRunCatalogCard>(PinnedCatalog.Cards)
        {
            [Signet] = PinnedCatalog.Cards[Signet] with { Name = "Split // First Side" },
            [Sword] = PinnedCatalog.Cards[Sword] with { Name = "Split // Second Side" },
        };
        var catalog = new AgentCommandCardCatalog(cards);
        var deck = Deck with { Entries = Deck.Entries.Where(card => card.CardId != Sword).ToArray() };
        var state = PinnedState();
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
            AgentSwapTestPreflight.Check(new([new([new("Forest", incoming)])]), state, deck, catalog));

        Assert.Equal($"'{incoming}' matches multiple allowed cards. Use the complete card name.", error.Message);
        var exact = AgentSwapTestPreflight.Check(new([new([new("Forest", "Split // Second Side")])]), state, deck, catalog);
        Assert.Equal("Split // Second Side", Assert.Single(Assert.Single(exact.Variants)).In);
    }

    [Theory]
    [InlineData("Split // Missing Side", "Split // First Side", false)]
    [InlineData("Split / Missing Side", "Split // First Side", false)]
    [InlineData("Split // Split", "Split // First Side", false)]
    [InlineData("Arcane Signet // Unrelated", "Arcane Signet", false)]
    [InlineData("Split // Third Side", "Split // First Side", true)]
    [InlineData("SP", "SP//dr, Piloted by Peni", false)]
    public void Check_ApprovedNameWithDifferentFaces_IsNotInAllowedCards(
        string incoming, string approvedName, bool approveSecondSide)
    {
        var catalog = approveSecondSide ? SplitCatalog() : CatalogWithSignetName(approvedName);
        var deck = Deck with { Entries = Deck.Entries.Where(card => card.CardId != Sword).ToArray() };
        var state = PinnedState();
        if (approveSecondSide)
        {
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
        }

        var input = new AgentSwapTestInput([new([new("Forest", incoming)])]);
        var error = Assert.Throws<AgentCommandException>(() =>
            AgentSwapTestPreflight.Check(input, state, deck, catalog));

        Assert.Equal(AgentErrorCode.InvalidRunInput, error.Code);
        Assert.Equal($"'{incoming}' is not in the run's allowed cards.", error.Message);
    }

    [Theory]
    [InlineData("Split//First Side", "Split // First Side")]
    [InlineData("Split", "Split // First Side")]
    [InlineData("SP//dr, Piloted by Peni", "SP//dr, Piloted by Peni")]
    public void Check_ApprovedName_UsesCanonicalCatalogName(string incoming, string approvedName)
    {
        var input = new AgentSwapTestInput([new([new("Forest", incoming)])]);

        var plan = AgentSwapTestPreflight.Check(input, PinnedState(), Deck, CatalogWithSignetName(approvedName));

        Assert.Equal(approvedName, Assert.Single(Assert.Single(plan.Variants)).In);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Check_ExplicitDistinctApprovedCardsWithSameFront_KeepsBothAlternatives(bool separateVariants)
    {
        var catalog = SplitCatalog();
        var deck = Deck with { Entries = Deck.Entries.Where(card => card.CardId != Sword).ToArray() };
        var state = PinnedState();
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
            PinnedState(AgentMode.Analyze), deck, SplitCatalog());

        Assert.Equal("Split // Second Side", Assert.Single(Assert.Single(plan.Variants)).Out);
        var error = Assert.Throws<AgentCommandException>(() =>
            AgentSwapTestPreflight.Check(new([new([new("Split", "Island")])]),
                PinnedState(AgentMode.Analyze), deck, SplitCatalog()));
        Assert.Contains("multiple cards in the deck", error.Message);
    }

    [Theory]
    [InlineData("Arcane Signet", true)]
    [InlineData("Unapproved Card", false)]
    public void Check_ApprovedCardMissingFromCatalog_EnforcesRemainingApprovedList(string incoming, bool approved)
    {
        var state = StateWithMissingApprovedCard();
        var input = new AgentSwapTestInput([new([new("Old Idol", incoming)])]);

        if (approved)
        {
            var plan = AgentSwapTestPreflight.Check(input, state, Deck, PinnedCatalog);
            var swap = Assert.Single(Assert.Single(plan.Variants));
            Assert.Equal("Old Idol", swap.Out);
            Assert.Equal("Arcane Signet", swap.In);
        }
        else
        {
            var error = Assert.Throws<AgentCommandException>(() =>
                AgentSwapTestPreflight.Check(input, state, Deck, PinnedCatalog));
            Assert.Equal(AgentErrorCode.InvalidRunInput, error.Code);
            Assert.Equal("'Unapproved Card' is not in the run's allowed cards.", error.Message);
        }
    }

    [Theory]
    [InlineData("Split // Missing Side")]
    [InlineData("Split")]
    public void Check_ApprovedCardMissingFromCatalog_RefusesFrontFaceOnlyMatch(string incoming)
    {
        var input = new AgentSwapTestInput([new([new("Old Idol", incoming)])]);
        var catalog = new AgentCommandCardCatalog(PinnedCatalog.Cards.ToDictionary(pair => pair.Key,
            pair => pair.Key == Signet ? pair.Value with { Name = "Split // First Side" } : pair.Value));

        var error = Assert.Throws<AgentCommandException>(() =>
            AgentSwapTestPreflight.Check(input, StateWithMissingApprovedCard(), Deck, catalog));

        Assert.Equal(AgentErrorCode.InvalidRunInput, error.Code);
        Assert.Equal($"'{incoming}' may be an allowed card whose details this run does not have. Use the complete card name.",
            error.Message);
    }

    [Theory]
    [InlineData("Split // First Side")]
    [InlineData("Split//First Side")]
    public void Check_ApprovedCardMissingFromCatalog_AcceptsCompleteStoredName(string incoming)
    {
        var input = new AgentSwapTestInput([new([new("Old Idol", incoming)])]);
        var catalog = CatalogWithSignetName("Split // First Side");

        var plan = AgentSwapTestPreflight.Check(input, StateWithMissingApprovedCard(), Deck, catalog);

        Assert.Equal("Split // First Side", Assert.Single(Assert.Single(plan.Variants)).In);
    }

    private static AgentRunState StateWithMissingApprovedCard()
    {
        var state = PinnedState();
        return state with
        {
            RunSpec = state.RunSpec with
            {
                Pool = state.RunSpec.Pool with
                {
                    Entries = [.. state.RunSpec.Pool.Entries, new() { CardId = Id(10), Quantity = 1 }],
                },
            },
        };
    }

    private static AgentCommandCardCatalog CatalogWithSwordName(string name) =>
        new(PinnedCatalog.Cards.ToDictionary(pair => pair.Key,
            pair => pair.Key == Sword ? pair.Value with { Name = name } : pair.Value));

    private static AgentCommandCardCatalog CatalogWithSignetName(string name) =>
        new(PinnedCatalog.Cards.ToDictionary(pair => pair.Key,
            pair => pair.Key == Signet ? pair.Value with { Name = name } : pair.Value));

    private static AgentCommandCardCatalog SplitCatalog() => new(new Dictionary<Guid, AgentRunCatalogCard>
    {
        [Commander] = PinnedCatalog.Cards[Commander],
        [Forest] = PinnedCatalog.Cards[Forest],
        [Idol] = PinnedCatalog.Cards[Idol],
        [Signet] = PinnedCatalog.Cards[Signet] with { Name = "Split // First Side" },
        [Sword] = PinnedCatalog.Cards[Sword] with { Name = "Split // Second Side" },
    });

    private static AgentRunState PinnedState(AgentMode mode = AgentMode.Tune)
    {
        return new()
        {
            RunId = Guid.Empty,
            CurrentRevisionId = Deck.RevisionId,
            RunSpec = new()
            {
                Mode = mode,
                Pool = new() { Mode = AgentPoolMode.ApprovedList, Entries = [new() { CardId = Signet, Quantity = 1 }] },
                Authorization = new()
                {
                    Providers =
                    [
                        new() { Provider = AgentProvider.Scryfall, AllowedData = [AgentProviderData.CardName] },
                        new() { Provider = AgentProvider.Spellbook, AllowedData = [AgentProviderData.CardName] },
                    ],
                },
            },
        };
    }

    private static readonly Guid Commander = Guid.Parse("00000000-0000-0000-0000-000000000001");
    private static readonly Guid Sword = Guid.Parse("00000000-0000-0000-0000-000000000002");
    private static readonly Guid Forest = Guid.Parse("00000000-0000-0000-0000-000000000003");
    private static readonly Guid Signet = Guid.Parse("00000000-0000-0000-0000-000000000004");
    private static readonly Guid Idol = Guid.Parse("00000000-0000-0000-0000-000000000005");
    private static readonly AgentCommandCardCatalog PinnedCatalog = new(new Dictionary<Guid, AgentRunCatalogCard>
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
