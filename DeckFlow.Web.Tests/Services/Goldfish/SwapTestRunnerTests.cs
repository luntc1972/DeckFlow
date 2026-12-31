using DeckFlow.Core.CutLab;
using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Goldfish.Swaps;
using DeckFlow.Core.Manabase;
using DeckFlow.Web.Services.Goldfish;
using Xunit;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Web.Tests.Services.Goldfish;

/// <summary>Verifies prepared swap execution, paired results, and how supporting evidence affects recommendations.</summary>
public sealed class SwapTestRunnerTests
{
    private const int Bracket = 3;
    private const int Seed = 71;
    // The simulator needs at least 100 games, and a run always has 20 batches.
    private const int GamesPerBatch = 5;
    private const int EquivalenceGamesPerBatch = 30;
    private const string Removal = "Exile target creature. Its controller gains life equal to its power.";
    private static readonly GoldfishCard Blank = new() { Name = "Blank" };
    private static readonly GoldfishCard Commander = new() { Name = "Commander" };
    private static readonly SwapTestRunner Runner = new(new SwapInteractionService(new FloorResolver()));

    /// <summary>Checks that a complete five-piece combination affects the recommendation and appears in its odds.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Review06CompleteFivePieceComboAffectsVerdictAndShowsOdds(bool add)
    {
        var piece = new GoldfishCard { Name = "Piece" };
        var otherPieces = new GoldfishCard[] { new() { Name = "A" }, new() { Name = "B" }, new() { Name = "C" } };
        var names = new[] { Commander.Name, piece.Name, "A", "B", "C" };
        var without = List("Without", Blank, add ? null : new CardSwap(piece.Name, Blank.Name));
        var withPiece = List("With", piece, add ? new CardSwap(Blank.Name, piece.Name) : null);
        withPiece = withPiece with
        {
            Deck = new GoldfishDeck([Commander], [.. otherPieces, .. withPiece.Deck.Library.Skip(3)], []),
            SkippedCombos = [new GoldfishSkippedCombo(names, "more than four cards") { NoSupportedPayoff = true }],
        };

        var report = Assert.Single(Run(add ? without : withPiece, [add ? withPiece : without]).Variants);

        Assert.Equal(SwapVerdict.CannotTell, report.Answer.Verdict);
        var odds = Assert.IsType<SwapComboOdds>(report.ComboOdds);
        Assert.Equal(names, Assert.Single(add ? odds.CombosAdded : odds.CombosRemoved));
        Assert.Contains((add ? odds.After : odds.Before).Rows, row => row.Natural > 0);
        Assert.All((add ? odds.Before : odds.After).Rows, row => Assert.Equal(0d, row.Natural));
    }

    /// <summary>Checks that incomplete or unnamed combinations do not influence the recommendation.</summary>
    [Theory]
    [InlineData("more than four cards")]
    [InlineData("needs a card that is not named")]
    public void IncompleteOrUnnamedComboDoesNotAffectVerdict(string reason)
    {
        var piece = new GoldfishCard { Name = "Piece" };
        var current = List("Current", Blank);
        GoldfishCard[] pieces = [piece, new() { Name = "A" }, new() { Name = "B" }, new() { Name = "C" }];
        var present = reason == "more than four cards" ? pieces[..^1] : pieces;
        var variant = List("Swap", piece, new CardSwap(Blank.Name, piece.Name)) with
        {
            SkippedCombos = [new GoldfishSkippedCombo([Commander.Name, .. pieces.Select(card => card.Name)], reason)],
            Deck = new GoldfishDeck([Commander], [.. present, .. Enumerable.Repeat(Blank, 60 - present.Length)], []),
        };

        var report = Assert.Single(Run(current, [variant], confirmationGamesPerBatch: EquivalenceGamesPerBatch).Variants);

        Assert.NotEqual(SwapVerdict.CannotTell, report.Answer.Verdict);
        Assert.Null(report.ComboOdds);
    }

    /// <summary>Checks that counterspell coverage by itself does not produce a recommendation to change the deck.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Review02CounterspellCoverageAloneDoesNotRecommendSwap(bool upgrade)
    {
        var counterspell = new GoldfishCard { Name = "Counterspell" };
        var negate = new GoldfishCard { Name = "Negate" };
        var unrestricted = "Counter target spell.";
        var restricted = "Counter target noncreature spell.";
        var outgoing = upgrade ? negate : counterspell;
        var incoming = upgrade ? counterspell : negate;
        var current = List("Current", outgoing, oracle: upgrade ? restricted : unrestricted);
        var variant = List("Swap", incoming, new CardSwap(outgoing.Name, incoming.Name),
            upgrade ? unrestricted : restricted);

        Assert.Equal(SwapVerdict.YourCall, Assert.Single(Run(current, [variant]).Variants).Answer.Verdict);
    }

    /// <summary>Checks that a self-swap leaves the verdict, evidence, and estimates unchanged.</summary>
    [Fact]
    public void Review07SelfPairDoesNotChangeVerdictEvidenceOrEstimates()
    {
        var self = new GoldfishCard
        {
            Name = "Self",
            IsModelled = true,
            Lines = [new("Make something.", GoldfishLineStatus.Approximate)],
            Effects = [new(EffectKind.Draw, Trigger.Resolution, 1) { Approximation = new(1, null, 0, 1, 0, 2) }]
        };
        var incoming = new GoldfishCard { Name = "Incoming" };
        var current = WithSelf(List("Current", Blank));
        var variant = WithSelf(List("Swap", incoming, new CardSwap(Blank.Name, incoming.Name)));
        var withSelfPair = variant with
        {
            Swaps = [new CardSwap(self.Name, self.Name), .. variant.Swaps]
        };

        var plainRun = Run(current, [variant]);
        var plain = Assert.Single(plainRun.Variants);
        var mixed = Assert.Single(Run(current, [withSelfPair]).Variants);
        var result = new SwapTestResult(plainRun.HeadlineTurn, plainRun.OpponentDelay,
            new Dictionary<string, SwapDifference>(), new Dictionary<string, SwapMeasurement>());

        Assert.Equal(withSelfPair.Swaps, mixed.Swaps);
        Assert.Equal(plain.Answer.Verdict, mixed.Answer.Verdict);
        Assert.Equal(plain.Answer.Reasons, mixed.Answer.Reasons);
        Assert.Equal(plain.Answer.GivesUp, mixed.Answer.GivesUp);
        Assert.Equal(plain.Answer.Notes, mixed.Answer.Notes);
        Assert.Equal(plain.Screened, mixed.Screened);
        Assert.Null(SwapTestRunner.ConfirmUnfavourable(current.Deck, withSelfPair, result,
            Bracket, Seed, GamesPerBatch, default));

        // Adds the self-swap control to the comparison fixture.
        PreparedVariant WithSelf(PreparedVariant list) => list with
        {
            Deck = new GoldfishDeck([Commander], [self, .. list.Deck.Library.Skip(1)], []),
            Entries = [.. list.Entries, new() { Card = new() { Name = self.Name, TypeLine = "Sorcery" }, Quantity = 1 }]
        };
    }

    /// <summary>Checks that the runner uses verified replacement slot identities for card-access evidence.</summary>
    [Fact]
    public void Run_UsesVerifiedPreparedSlotsForAccessEvidence()
    {
        var incoming = Blank with { Name = "Incoming" };
        var current = List("Current", Blank);
        var unaligned = List("Unaligned", incoming, new CardSwap(Blank.Name, incoming.Name));
        var aligned = unaligned with
        {
            Id = "Aligned",
            Deck = new GoldfishDeck(current.Deck.Commanders, [incoming, .. current.Deck.Library.Skip(1)], []),
            Entries = [current.Entries[0], current.Entries[1] with { Quantity = 59 }, unaligned.Entries[1] with { Quantity = 1 }],
        };

        var result = Run(current, [aligned, unaligned]);

        var alignedEvidence = Assert.IsType<PairedWinEvidence>(result.Variants[0].Measurement?.PairedHeadline);
        Assert.InRange(Assert.IsType<int>(alignedEvidence.AccessedEither), 1, alignedEvidence.Counts.Games - 1);
        Assert.Null(Assert.IsType<PairedWinEvidence>(result.Variants[1].Measurement?.PairedHeadline).AccessedEither);
    }

    /// <summary>Checks that exchanging a card for itself yields zero measured difference.</summary>
    [Fact]
    public void SelfSwapHasZeroDifference()
    {
        var current = List("Current", Blank) with
        {
            SkippedCombos = [new GoldfishSkippedCombo([Blank.Name], "No supported payoff") { NoSupportedPayoff = true }]
        };
        var variant = current with { Id = "Self", Swaps = [new CardSwap(Blank.Name, Blank.Name)] };

        var report = Assert.Single(Run(current, [variant]).Variants);

        Assert.Equal(SwapVerdict.NoRealDifference, report.Answer.Verdict);
        Assert.Equal("All differences are zero.", Assert.Single(report.Answer.Reasons));
        Assert.Equal(0d, report.Screened.Mean);
        Assert.Equal(0d, Assert.IsType<SwapMeasurement>(report.Measurement).Headline.Mean);
        Assert.Equal(variant.Swaps, report.Swaps);
        Assert.Null(report.ComboOdds);
    }

    /// <summary>Checks that reports keep the supplied variant order and preserve each variant's distinct interaction counts.</summary>
    [Fact]
    public void VariantsRetainInputOrderAndTheirOwnInteractionCounts()
    {
        var current = List("Current", Blank);
        var removal = List("Z", new GoldfishCard { Name = "Removal" }, new CardSwap(Blank.Name, "Removal"), Removal);
        var counter = List("A", new GoldfishCard { Name = "Counter" }, new CardSwap(Blank.Name, "Counter"), "Counter target spell.");

        var report = Run(current, [removal, counter]);

        Assert.Empty(report.Interaction.Cards);
        Assert.Equal(new[] { "Z", "A" }, report.Variants.Select(variant => variant.Id));
        Assert.Equal(60, report.Variants[0].Interaction.Counts.GetValueOrDefault(InteractionJob.RemoveOne));
        Assert.Equal(0, report.Variants[0].Interaction.Counts.GetValueOrDefault(InteractionJob.StopSpell));
        Assert.Equal(60, report.Variants[1].Interaction.Counts.GetValueOrDefault(InteractionJob.StopSpell));
        Assert.Equal(0, report.Variants[1].Interaction.Counts.GetValueOrDefault(InteractionJob.RemoveOne));
    }

    /// <summary>Checks that confirmation incorporates role coverage and explicit owner corrections.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ConfirmationUsesInteractionCoverageAndOwnerCorrections(bool removeInteraction)
    {
        var answer = new GoldfishCard { Name = "Answer" };
        var replacement = new GoldfishCard { Name = "Replacement" };
        var current = List("Current", answer, oracle: Removal);
        PreparedVariant[] variants =
        [
            List("Cut 1", Blank, new CardSwap("answer", Blank.Name)),
            List("Cut 2", Blank, new CardSwap(answer.Name, Blank.Name)),
            List("Cut 3", Blank, new CardSwap(answer.Name, Blank.Name)),
            List("Covered", replacement, new CardSwap(answer.Name, "replacement"), Removal),
            List("Self 1", answer, new CardSwap(answer.Name, "answer"), Removal),
            List("Self 2", answer, new CardSwap(answer.Name, answer.Name), Removal),
        ];
        var corrections = removeInteraction
            ? new Dictionary<string, (InteractionJob, InteractionTarget)> { ["answer"] = (InteractionJob.None, InteractionTarget.None) }
            : null;

        var report = Run(current, variants, corrections);

        Assert.Equal(removeInteraction ? "Self 2" : "Cut 3",
            Assert.Single(report.Variants, variant => variant.Measurement is null).Id);
    }

    /// <summary>Verifies that a correction affects the interaction evidence used to choose a verdict.</summary>
    [Fact]
    public void OwnerCorrectionChangesInteractionUsedByVerdict()
    {
        var current = List("Current", Blank);
        var incoming = List("Swap", new GoldfishCard { Name = "Incoming" }, new CardSwap(Blank.Name, "Incoming"));

        var uncorrected = Assert.Single(Run(current, [incoming], confirmationGamesPerBatch: EquivalenceGamesPerBatch).Variants);
        var corrected = Assert.Single(Run(current, [incoming], new Dictionary<string, (InteractionJob, InteractionTarget)>
        {
            ["incoming"] = (InteractionJob.RemoveOne, InteractionTarget.Creature)
        }, confirmationGamesPerBatch: EquivalenceGamesPerBatch).Variants);

        Assert.Equal(SwapVerdict.NoRealDifference, uncorrected.Answer.Verdict);
        Assert.Equal(SwapVerdict.YourCall, corrected.Answer.Verdict);
        Assert.Equal(60, corrected.Interaction.Cards.Count);
        Assert.All(corrected.Interaction.Cards, card => Assert.True(card.FromOwner));
    }

    /// <summary>Checks that the tutor comparison accounts for unsupported combos in either deck list.</summary>
    [Theory]
    [InlineData(true, false, SwapVerdict.CannotTell)]
    [InlineData(false, true, SwapVerdict.CannotTell)]
    [InlineData(false, false, SwapVerdict.NoRealDifference)]
    public void TutorSwapConsidersUnsupportedCombosOnEitherList(bool before, bool after, SwapVerdict expected)
    {
        var current = List("Current", Blank);
        var tutor = new GoldfishCard { Name = "Tutor" };
        var variant = List("Swap", tutor, new CardSwap(Blank.Name, tutor.Name),
            "Search your library for a card, put it into your hand, then shuffle.");
        var combo = new GoldfishSkippedCombo([Commander.Name], "No supported payoff") { NoSupportedPayoff = true };

        var report = Assert.Single(Run(current with { SkippedCombos = before ? [combo] : [] },
            [variant with { SkippedCombos = after ? [combo] : [] }], confirmationGamesPerBatch: EquivalenceGamesPerBatch).Variants);

        Assert.Equal(expected, report.Answer.Verdict);
        if (expected == SwapVerdict.CannotTell)
        {
            var odds = Assert.IsType<SwapComboOdds>(report.ComboOdds);
            Assert.All(odds.Before.Rows, row => Assert.Equal(before ? 1d : 0d, row.Natural));
            Assert.All(odds.After.Rows, row => Assert.Equal(after ? 1d : 0d, row.Natural));
        }
        else
        {
            Assert.Null(report.ComboOdds);
        }
    }

    /// <summary>Checks that supported combos with a recognized payoff stay out of the unsupported-combo list.</summary>
    [Fact]
    public void CombosWithAPayoffAreNotListed()
    {
        var current = List("Current", Blank);
        var incoming = new GoldfishCard { Name = "New Piece" };
        var supported = new GoldfishSkippedCombo([Commander.Name], "Has a payoff");
        var unsupported = new GoldfishSkippedCombo([Commander.Name, incoming.Name], "No supported payoff")
        {
            NoSupportedPayoff = true,
        };
        var variant = List("Swap", incoming, new CardSwap(Blank.Name, incoming.Name)) with
        {
            SkippedCombos = [supported, unsupported],
        };

        var report = Assert.Single(Run(current, [variant]).Variants);

        Assert.Equal(SwapVerdict.CannotTell, report.Answer.Verdict);
        var odds = Assert.IsType<SwapComboOdds>(report.ComboOdds);
        Assert.Equal(unsupported.CardNames, Assert.Single(odds.CombosAdded));
        Assert.Empty(odds.CombosRemoved);
        Assert.All(odds.Before.Rows, row => Assert.Equal(0d, row.Natural));
        Assert.All(odds.After.Rows, row => Assert.Equal(1d, row.Natural));
    }

    /// <summary>Checks that owner-supplied target information supplies tutor evidence missing from automatic detection.</summary>
    [Fact]
    public void OwnerTargetsCountAnUndetectedTutor()
    {
        var current = List("Current", Blank);
        var piece = new GoldfishCard { Name = "Piece" };
        var variant = List("Swap", piece, new CardSwap(Blank.Name, piece.Name)) with
        {
            SkippedCombos = [new GoldfishSkippedCombo([piece.Name], "No supported payoff") { NoSupportedPayoff = true }],
        };
        var targets = new Dictionary<string, IReadOnlyList<string>> { [Commander.Name] = [piece.Name] };

        var report = Assert.Single(Run(current, [variant], tutorTargets: targets).Variants);

        var odds = Assert.IsType<SwapComboOdds>(report.ComboOdds);
        Assert.Equal(Commander.Name, Assert.Single(odds.After.TutorsCounted));
    }

    /// <summary>Checks that adding an owner-identified tutor links the variant to the unsupported combo it finds.</summary>
    [Fact]
    public void SwappingInAnOwnerListedTutorInvolvesTheUnsupportedCombo()
    {
        var combo = new GoldfishSkippedCombo([Commander.Name], "No supported payoff") { NoSupportedPayoff = true };
        var current = List("Current", Blank) with { SkippedCombos = [combo] };
        var tutor = new GoldfishCard { Name = "Arcum Dagsson" };
        var variant = List("Swap", tutor, new CardSwap(Blank.Name, tutor.Name)) with { SkippedCombos = [combo] };

        var withoutTargets = Assert.Single(Run(current, [variant], confirmationGamesPerBatch: EquivalenceGamesPerBatch).Variants);
        Assert.NotEqual(SwapVerdict.CannotTell, withoutTargets.Answer.Verdict);
        Assert.Null(withoutTargets.ComboOdds);

        var targets = new Dictionary<string, IReadOnlyList<string>> { [tutor.Name] = [Commander.Name] };
        var withTargets = Assert.Single(Run(current, [variant], tutorTargets: targets, confirmationGamesPerBatch: EquivalenceGamesPerBatch).Variants);
        Assert.Equal(SwapVerdict.CannotTell, withTargets.Answer.Verdict);
        var odds = Assert.IsType<SwapComboOdds>(withTargets.ComboOdds);
        Assert.Contains(tutor.Name, odds.After.TutorsCounted);
    }

    /// <summary>Uses the reading search for tutor evidence and applies both filters in combo odds.</summary>
    [Theory]
    [InlineData(false, CardType.Artifact, 3, true)]
    [InlineData(false, CardType.Creature, 3, false)]
    [InlineData(false, CardType.Artifact, 4, false)]
    [InlineData(true, CardType.Artifact, 3, true)]
    public void ReadingTutorCountsAndComboOddsUseSearchLimits(bool shipped, CardType pieceType, int manaValue, bool canFind)
    {
        const string name = "Reading Tutor";
        const string line = "Choose a color.";
        const string json = """
            [{"card":"Reading Tutor","line":"Choose a color.","outcome":"effects",
              "effects":[{"kind":"search","trigger":"resolution","types":["artifact"],"maxManaValue":3,"to":"hand"}]}]
            """;
        DeckCardEntry[] entries =
        [
            new() { Card = new() { Name = name, TypeLine = "Sorcery", OracleText = line }, Quantity = 1 },
            new() { Card = new() { Name = Commander.Name, TypeLine = "Legendary Creature" }, Quantity = 1, IsCommander = true },
            new() { Card = new() { Name = "Forest", TypeLine = "Basic Land — Forest", OracleText = "({T}: Add {G}.)" }, Quantity = 59 },
        ];
        GoldfishDeck profiled = shipped ? GoldfishCardProfiler.Profile(entries, combos: null, ruleText: json)
            : GoldfishReadingApplicator.Apply(GoldfishCardProfiler.Profile(entries), GoldfishReadingReader.Read(json)).Deck;
        GoldfishCard tutor = Assert.Single(profiled.Library, card => card.Name == name) with { CastingCost = new Cost { IsPayable = false } };
        Assert.True(tutor.SearchFromReading);
        Assert.Equal(GoldfishCardStatus.Full, tutor.ReadingStatus);

        var piece = new GoldfishCard
        {
            Name = "Piece",
            Types = pieceType,
            ManaValue = manaValue,
            CastingCost = new Cost { IsPayable = false },
        };
        var pieceEntry = new DeckCardEntry { Card = new() { Name = piece.Name }, Quantity = 1 };
        var combo = new GoldfishSkippedCombo([piece.Name], "No supported payoff") { NoSupportedPayoff = true };
        var current = List("Current", Blank);
        var variant = List("Swap", tutor, new CardSwap(Blank.Name, tutor.Name), line);
        current = current with
        {
            Entries = [current.Entries[0], current.Entries[1] with { Quantity = 59 }, pieceEntry],
            Deck = new GoldfishDeck([Commander], [.. Enumerable.Repeat(Blank, 59), piece], []),
            SkippedCombos = [combo],
        };
        variant = variant with
        {
            Entries = [variant.Entries[0], variant.Entries[1] with { Quantity = 1 }, current.Entries[1] with { Quantity = 58 }, pieceEntry],
            Deck = new GoldfishDeck([Commander], [tutor, .. Enumerable.Repeat(Blank, 58), piece], []),
            SkippedCombos = [combo],
        };

        var report = Assert.Single(Run(current, [variant], confirmationGamesPerBatch: EquivalenceGamesPerBatch).Variants);

        Assert.Equal(SwapVerdict.CannotTell, report.Answer.Verdict);
        var odds = Assert.IsType<SwapComboOdds>(report.ComboOdds);
        Assert.Equal(name, Assert.Single(odds.After.TutorsCounted));
        Assert.Equal(canFind, odds.After.Rows.Any(row => row.WithTutors > row.Natural));
    }

    /// <summary>Preserves Oracle detection for a native search.</summary>
    [Fact]
    public void NativeTutorStillCountsThroughOracleText()
    {
        const string line = "Search your library for a card, put it into your hand, then shuffle.";
        var tutor = new GoldfishCard
        {
            Name = "Native Tutor",
            Search = new Tutor(CardType.None, null, Destination.Hand),
        };
        var combo = new GoldfishSkippedCombo([Commander.Name], "No supported payoff") { NoSupportedPayoff = true };
        var current = List("Current", Blank) with { SkippedCombos = [combo] };
        var variant = List("Swap", tutor, new CardSwap(Blank.Name, tutor.Name), line) with { SkippedCombos = [combo] };

        var report = Assert.Single(Run(current, [variant], confirmationGamesPerBatch: EquivalenceGamesPerBatch).Variants);

        Assert.Equal(SwapVerdict.CannotTell, report.Answer.Verdict);
        var odds = Assert.IsType<SwapComboOdds>(report.ComboOdds);
        Assert.Equal(tutor.Name, Assert.Single(odds.After.TutorsCounted));
    }

    /// <summary>Counts a search without tutor Oracle text only when it came from a reading.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SearchWithoutTutorOracleTextCountsOnlyWhenRead(bool searchFromReading)
    {
        var card = new GoldfishCard
        {
            Name = "Search profile",
            Search = new Tutor(CardType.None, null, Destination.Hand),
            SearchFromReading = searchFromReading,
        };
        var current = List("Current", Blank);
        var variant = List("Swap", card, new CardSwap(Blank.Name, card.Name), "Choose a color.") with
        {
            SkippedCombos = [new GoldfishSkippedCombo([Commander.Name, card.Name], "No supported payoff") { NoSupportedPayoff = true }],
        };

        var report = Assert.Single(Run(current, [variant], confirmationGamesPerBatch: EquivalenceGamesPerBatch).Variants);

        var odds = Assert.IsType<SwapComboOdds>(report.ComboOdds);
        if (searchFromReading)
        {
            Assert.Equal(card.Name, Assert.Single(odds.After.TutorsCounted));
        }
        else
        {
            Assert.Empty(odds.After.TutorsCounted);
        }
    }

    /// <summary>Checks that land search for ramp does not become combo-tutor evidence.</summary>
    [Fact]
    public void LandSearchRampDoesNotCountAsTutor()
    {
        var current = List("Current", Blank) with
        {
            SkippedCombos = [new GoldfishSkippedCombo([Commander.Name], "No supported payoff") { NoSupportedPayoff = true }]
        };
        var ramp = new GoldfishCard { Name = "Ramp" };
        var variant = List("Swap", ramp, new CardSwap(Blank.Name, ramp.Name),
            "Search your library for a Forest card, put that card onto the battlefield, then shuffle.");

        Assert.Equal(SwapVerdict.NoRealDifference, Assert.Single(Run(current, [variant], confirmationGamesPerBatch: EquivalenceGamesPerBatch).Variants).Answer.Verdict);
    }

    /// <summary>Checks that approximate cards expose their unresolved lines in the answer.</summary>
    [Fact]
    public void ApproximateCardsContributeUnreadLinesToAnswer()
    {
        var approximate = new GoldfishCard
        {
            Name = "Approximate",
            Lines = [new("Draw cards.", GoldfishLineStatus.Approximate), new("Unread gameplay text.", GoldfishLineStatus.Unread)]
        };
        var current = List("Current", approximate);
        var variant = List("Swap", Blank, new CardSwap(approximate.Name, Blank.Name));

        var answer = Assert.Single(Run(current, [variant]).Variants).Answer;

        Assert.Contains("Not read on Approximate: Unread gameplay text.", answer.GivesUp);
    }

    /// <summary>Checks that approximate swaps run unfavorable sensitivity and exact swaps avoid that extra run.</summary>
    [Fact]
    public void ApproximateSwapChecksUnfavourableRangeWhileExactSwapSkipsIt()
    {
        var drain = new GoldfishCard
        {
            Name = "Drain",
            IsModelled = true,
            Effects = [new(EffectKind.OpponentLifeLoss, Trigger.Resolution, 10)]
        };
        var approximate = drain with
        {
            Lines = [new("Each opponent loses life.", GoldfishLineStatus.Approximate)],
            Effects = [drain.Effects[0] with { Approximation = new(10, null, 0, 1, 0, 10) }]
        };
        var current = List("Current", Blank);
        var exactVariant = List("Exact", drain, new CardSwap(Blank.Name, drain.Name));
        var approximateVariant = List("Approximate", approximate, new CardSwap(Blank.Name, drain.Name));

        var report = Run(current, [exactVariant, approximateVariant]);

        Assert.Equal(SwapVerdict.Change, report.Variants[0].Answer.Verdict);
        Assert.Equal(SwapVerdict.CannotTell, report.Variants[1].Answer.Verdict);
        Assert.Contains(report.Variants[1].Answer.Reasons, reason => reason.Contains("less favourable", StringComparison.Ordinal));
        Assert.DoesNotContain(report.Variants[1].Answer.Reasons,
            reason => reason.StartsWith("Blank added no measurable speed.", StringComparison.Ordinal));
        var result = new SwapTestResult(report.HeadlineTurn, report.OpponentDelay,
            new Dictionary<string, SwapDifference>(), new Dictionary<string, SwapMeasurement>());
        Assert.Null(SwapTestRunner.ConfirmUnfavourable(current.Deck, exactVariant, result,
            Bracket, Seed, GamesPerBatch, default));
        var unfavourable = Assert.IsType<SwapMeasurement>(SwapTestRunner.ConfirmUnfavourable(
            current.Deck, approximateVariant, result, Bracket, Seed, GamesPerBatch, default));
        Assert.Null(unfavourable.Before);
        Assert.Null(unfavourable.After);
        Assert.All(report.Variants, variant => Assert.DoesNotContain(variant.Answer.Reasons,
            reason => reason.StartsWith("Wins by turn", StringComparison.Ordinal)));
    }

    /// <summary>Checks the position of the contribution reason and restricts it to the faster result.</summary>
    [Theory]
    [InlineData(false, SwapVerdict.Change)]
    [InlineData(true, SwapVerdict.Worse)]
    public void ContributionAppearsAsTheSecondReasonOnlyForTheFasterSwap(bool reverse, SwapVerdict verdict)
    {
        var drain = new GoldfishCard
        {
            Name = "Drain",
            IsModelled = true,
            Effects = [new(EffectKind.OpponentLifeLoss, Trigger.Resolution, 120)]
        };
        var blank = List("Blank", Blank);
        var faster = List("Faster", drain);
        faster = faster with
        {
            Entries = [blank.Entries[0], blank.Entries[1] with { Quantity = 59 }, faster.Entries[1] with { Quantity = 1 }],
            Deck = new GoldfishDeck(blank.Deck.Commanders, [.. blank.Deck.Library.Take(59), drain], [])
        };
        var (current, candidate) = reverse ? (faster, blank) : (blank, faster);
        var variant = candidate with { Swaps = [reverse ? new(drain.Name, Blank.Name) : new(Blank.Name, drain.Name)] };
        var report = Run(current, [variant]);
        var result = Assert.Single(report.Variants);
        var expected = SwapTester.Confirm(current.Deck, new SwapVariant(variant.Id, variant.Deck),
            report.HeadlineTurn, report.OpponentDelay, Bracket, Seed, GamesPerBatch, default);
        var actual = Assert.IsType<SwapMeasurement>(result.Measurement);

        Assert.Equal(verdict, result.Answer.Verdict);
        Assert.Equal(expected.Headline, actual.Headline);
        Assert.Equal(expected.CappedWinTurn, actual.CappedWinTurn);
        Assert.Equal(expected.Opponents, actual.Opponents);
        Assert.Equal(expected.SoloBefore.CumulativeWins, actual.SoloBefore.CumulativeWins);
        Assert.Equal(expected.SoloAfter.CumulativeWins, actual.SoloAfter.CumulativeWins);
        if (reverse)
        {
            Assert.DoesNotContain(result.Answer.Reasons, reason => reason.Contains("slowed the deck by", StringComparison.Ordinal)
                || reason.Contains("adds no measurable speed", StringComparison.Ordinal));
        }
        else
        {
            Assert.Equal("The swap wins sooner more often.", result.Answer.Reasons[0]);
            string points = FormattableString.Invariant($"{expected.Headline.Mean * 100:0.#}");
            Assert.Equal($"Blank added no measurable speed. Drain adds about {points} points.", result.Answer.Reasons[1]);
        }
    }

    /// <summary>Checks that estimate notes name changed cards whose approximations were actually applied.</summary>
    [Fact]
    public void SwapNotesShowAppliedEstimatesOnlyForSwappedCards()
    {
        var incoming = new GoldfishCard
        {
            Name = "Treasure Maker",
            Lines = [new("Make something.", GoldfishLineStatus.Unread)]
        };
        var commander = Commander with
        {
            Lines = [new("Draw something.", GoldfishLineStatus.Unread)]
        };
        var readings = GoldfishReadingReader.Read("""
            [
              {"card":"Treasure Maker","line":"Make something.","outcome":"approximate","reason":"Sometimes makes Treasure.",
               "effects":[{"kind":"treasure","trigger":"turnStart","amount":1,"chance":0.6}]},
              {"card":"Commander","line":"Draw something.","outcome":"approximate","reason":"Sometimes draws.",
               "effects":[{"kind":"draw","trigger":"spellCast","amount":1,"chance":0.4}]}
            ]
            """);
        Assert.Empty(readings.Errors);

        var current = List("Current", Blank);
        var variant = List("Variant", incoming, new CardSwap(Blank.Name, incoming.Name));
        var appliedCurrent = GoldfishReadingApplicator.Apply(new GoldfishDeck([commander], current.Deck.Library, []), readings);
        var appliedVariant = GoldfishReadingApplicator.Apply(new GoldfishDeck([commander], variant.Deck.Library, []), readings);
        Assert.Single(appliedCurrent.AppliedReadings);
        Assert.Equal(2, appliedVariant.AppliedReadings.Count);

        var report = Run(current with { Deck = appliedCurrent.Deck }, [variant with { Deck = appliedVariant.Deck }]);

        var notes = Assert.Single(report.Variants).Answer.Notes;
        Assert.Equal(
            "Estimate for Treasure Maker: “Make something.” is counted as: you create 0.6 Treasure at your upkeep. Sometimes makes Treasure.",
            Assert.Single(notes, note => note.StartsWith("Estimate for ", StringComparison.Ordinal)));
    }

    /// <summary>Checks that six distinct candidates leave one outside the five-variant confirmation budget.</summary>
    [Fact]
    public void SixDistinctSwapsLeaveExactlyOneUnconfirmed()
    {
        var current = List("Current", Blank);
        var variants = Enumerable.Range(1, 6).Select(index =>
            List($"Swap {index}", new GoldfishCard { Name = $"Card {index}" }, new CardSwap(Blank.Name, $"Card {index}")))
            .ToArray();

        var reports = Run(current, variants).Variants;

        Assert.Equal(6, reports.Count);
        var unconfirmed = Assert.Single(reports, report => report.Answer.Verdict == SwapVerdict.NotConfirmed);
        Assert.Null(unconfirmed.Measurement);
        Assert.Null(unconfirmed.ComboOdds);
        Assert.Equal(5, reports.Count(report => report.Measurement is not null));
    }

    /// <summary>Verifies that a cancelled run propagates cancellation.</summary>
    [Fact]
    public void CancelledRunThrows()
    {
        var current = List("Current", Blank);
        var variant = List("Swap", Blank, new CardSwap(Blank.Name, Blank.Name));

        Assert.ThrowsAny<OperationCanceledException>(() =>
            Runner.Run(new(current, [variant], []), Bracket, Seed, GamesPerBatch, GamesPerBatch, cancellationToken: new CancellationToken(true)));
    }

    /// <summary>Checks that plan-fit evidence reads Oracle text from both faces.</summary>
    [Fact]
    public void ThemeFitUsesOracleTextFromBothFaces()
    {
        var current = List("Current", Blank);
        current = current with
        {
            Entries =
            [
                current.Entries[0] with
                {
                    Card = current.Entries[0].Card with { OracleText = "Create a Food token. Investigate." }
                },
                current.Entries[1]
            ]
        };
        var incoming = new GoldfishCard { Name = "Two Faces" };
        var variant = List("Variant", incoming, new(Blank.Name, incoming.Name));
        variant = variant with
        {
            Entries =
            [
                current.Entries[0],
                variant.Entries[1] with
                {
                    Card = variant.Entries[1].Card with
                    {
                        CardFaces =
                        [
                            new() { Name = "Front", TypeLine = "Sorcery", OracleText = "Create a Food token." },
                            new() { Name = "Back", TypeLine = "Sorcery", OracleText = "Investigate." }
                        ]
                    }
                }
            ]
        };

        var result = Assert.Single(Run(current, [variant]).Variants);
        Assert.NotNull(result.Measurement);
        Assert.Equal(["Blank: none.", "Two Faces: Food, Clues."], result.Answer.FitsYourPlan);
    }

    /// <summary>Executes the real swap test runner using the prepared baseline, variants, and fixture overrides.</summary>
    private static SwapTestReport Run(PreparedVariant current, IReadOnlyList<PreparedVariant> variants,
        IReadOnlyDictionary<string, (InteractionJob Jobs, InteractionTarget Hits)>? corrections = null,
        IReadOnlyDictionary<string, IReadOnlyList<string>>? tutorTargets = null,
        int confirmationGamesPerBatch = GamesPerBatch) =>
        Runner.Run(new(current, variants, []), Bracket, Seed, GamesPerBatch, confirmationGamesPerBatch, corrections, tutorTargets);

    /// <summary>Builds a prepared variant with its fixture card, optional swap, and Oracle text.</summary>
    private static PreparedVariant List(string id, GoldfishCard card, CardSwap? swap = null, string oracle = "") =>
        new(id, swap is null ? [] : [swap],
            [
                new() { Card = new() { Name = Commander.Name, TypeLine = "Legendary Creature" }, Quantity = 1, IsCommander = true },
                new() { Card = new() { Name = card.Name, TypeLine = "Sorcery", OracleText = oracle }, Quantity = 60 }
            ],
            new GoldfishDeck([Commander], Enumerable.Repeat(card, 60).ToArray(), []), []);

    /// <summary>Supplies deterministic interaction floors to the swap runner.</summary>
    private sealed class FloorResolver : ICutLabFloorResolver
    {
        /// <summary>Returns the fixture's configured interaction floors.</summary>
        public IReadOnlyList<CutLabResolvedFloor> Resolve(CutLabState state, double commanderManaValue,
            IReadOnlyList<string> commanderNames) => [];
    }
}
