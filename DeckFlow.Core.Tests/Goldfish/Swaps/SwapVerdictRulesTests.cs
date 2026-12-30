using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Goldfish.Swaps;
using Xunit;

namespace DeckFlow.Core.Tests.Goldfish.Swaps;

/// <summary>Verifies recommendation precedence, interaction coverage, and paired speed thresholds.</summary>
public sealed class SwapVerdictRulesTests
{
    /// <summary>Checks that lost interaction without clear speed improvement leaves the decision to the owner.</summary>
    [Theory]
    [InlineData(false, "creature removal from Swords to Plowshares")]
    [InlineData(true, "creature removal from Swords to Plowshares and protection from B")]
    public void Review01LostInteractionWithoutClearSpeedGainIsYourCall(bool multiple, string lost)
    {
        var removal = Removal("Swords to Plowshares", InteractionTarget.Creature);
        var protection = Card("B") with
        {
            Interaction = new("B", InteractionJob.ProtectOwn, InteractionTarget.None, 2, false, true, false, FromOwner: false)
        };
        var evidence = Evidence(multiple ? [removal, protection] : [removal], [Card("New")]);
        var answer = SwapVerdictRules.Decide(evidence);

        Assert.Equal(SwapVerdict.YourCall, answer.Verdict);
        Assert.Equal($"The deck loses {lost}, with no clear speed gain.",
            answer.Reasons[0]);
    }

    /// <summary>Checks that lost interaction does not erase an existing clear speed result or an unread-card warning.</summary>
    [Theory]
    [InlineData(.02, false, SwapVerdict.FasterYourCall)]
    [InlineData(-.02, false, SwapVerdict.Worse)]
    [InlineData(0, true, SwapVerdict.CannotTell)]
    public void LostInteractionPreservesClearSpeedAndUnreadVerdicts(double gain, bool unread, SwapVerdict expected)
    {
        var incoming = unread ? Unread("New") : Card("New");
        var evidence = Evidence([Removal("Swords to Plowshares", InteractionTarget.Creature)], [incoming], Measurement(gain));

        Assert.Equal(expected, SwapVerdictRules.Decide(evidence).Verdict);
    }

    /// <summary>Checks that a self-swap verdict takes priority over confirmation status and interaction evidence.</summary>
    [Fact]
    public void Rule0SelfSwapOverridesConfirmationAndInteraction()
    {
        var card = Removal("Disenchant");
        var answer = SwapVerdictRules.Decide(Evidence([card], [card with { Name = "disenchant" }]) with { Measured = null });
        Assert.Equal(SwapVerdict.NoRealDifference, answer.Verdict);
        Assert.Equal("All differences are zero.", Assert.Single(answer.Reasons));
        Assert.Empty(answer.GivesUp);
        Assert.Empty(answer.Notes);
    }

    /// <summary>Checks that an unconfirmed comparison remains unconfirmed even when card text is unread.</summary>
    [Fact]
    public void Rule1UnconfirmedOverridesUnread()
    {
        var evidence = Evidence([Card("Mystery") with { Reading = GoldfishCardStatus.None }], [Card("New")]);
        Assert.Equal(SwapVerdict.NotConfirmed, SwapVerdictRules.Decide(evidence with { Measured = null }).Verdict);
    }

    /// <summary>Checks that an outside tutor can affect the verdict through an unsupported combo it finds.</summary>
    [Theory]
    [InlineData(false, SwapVerdict.Change)]
    [InlineData(true, SwapVerdict.CannotTell)]
    public void TutorOutsideTheComboDependsOnUnsupportedCombo(bool unsupported, SwapVerdict expected)
    {
        var evidence = Evidence([Card("Old")], [Card("Tutor") with { IsTutor = true }], Measurement(.02));
        Assert.Equal(expected, SwapVerdictRules.Decide(evidence with { HasUnsupportedCombo = unsupported }).Verdict);
    }

    /// <summary>Checks that changing a required unsupported combo piece is sufficient without a tutor change.</summary>
    [Fact]
    public void Rule2UnsupportedComboPieceIsEnoughWithoutTutor()
    {
        var evidence = Evidence([Card("Piece") with { IsUnsupportedComboPiece = true }], [Card("New")], Measurement(.02));
        Assert.Equal(SwapVerdict.CannotTell, SwapVerdictRules.Decide(evidence).Verdict);
    }

    /// <summary>Checks that the unread-card restriction applies to ordinary nonland cards without a known interaction role.</summary>
    [Theory]
    [InlineData(false, SwapVerdict.CannotTell)]
    [InlineData(true, SwapVerdict.Change)]
    public void Rule3NothingReadOnlyBlocksNonlandNonInteraction(bool land, SwapVerdict expected)
    {
        var evidence = Evidence([Card("Old")], [Card("New") with { IsLand = land, Reading = GoldfishCardStatus.None }], Measurement(.02));
        Assert.Equal(expected, SwapVerdictRules.Decide(evidence).Verdict);
    }

    /// <summary>Checks that unresolved incoming interaction prevents an unconditional verdict on a measured gain.</summary>
    [Fact]
    public void PairedGainWithUnresolvedIncomingInteractionTextIsInconclusive()
    {
        var measured = Measurement(.03) with
        {
            PairedHeadline = new(new(20, 0, 3, 77), new(.02, .04))
        };
        var incoming = Removal("New") with
        {
            Reading = GoldfishCardStatus.Partial,
            UnreadLines = ["Its controller draws a card."]
        };

        var answer = SwapVerdictRules.Decide(Evidence([Removal("Old")], [incoming], measured));

        Assert.Equal(SwapVerdict.CannotTell, answer.Verdict);
        Assert.Contains("Unread gameplay text on New could change the measured gain.", answer.Reasons);
        Assert.Contains("Not read on New: Its controller draws a card.", answer.Notes);
    }

    /// <summary>Uses known interaction metadata to compare cards whose other text is unread.</summary>
    [Fact]
    public void Rule3InteractionWithNothingReadCanStillBeCompared()
    {
        var evidence = Evidence([Removal("Old")], [Removal("New") with { Reading = GoldfishCardStatus.None }], Measurement(.02));
        Assert.Equal(SwapVerdict.Change, SwapVerdictRules.Decide(evidence).Verdict);
    }

    /// <summary>Checks that changing the headline turn leaves the recommendation inconclusive.</summary>
    [Fact]
    public void Rule4HeadlineChangeInRecommendationIsCannotTell()
    {
        var evidence = Evidence([Card("Old")], [Card("New")], Measurement(.02)) with { Unfavourable = Measurement() };
        var answer = SwapVerdictRules.Decide(evidence);
        Assert.Equal(SwapVerdict.CannotTell, answer.Verdict);
        Assert.Contains("less favourable", answer.Reasons[0]);
    }

    /// <summary>Checks that the adverse interval is still reported when the comparison keeps its tradeoff verdict.</summary>
    [Fact]
    public void AdverseIntervalRemainsVisibleWhenTheTradeoffVerdictIsUnchanged()
    {
        var measured = Measurement(.03) with
        {
            PairedNormalPace = new(new(10, 0, 3, 87), new(.02, .04))
        };
        var adverse = measured with
        {
            PairedNormalPace = new(new(10, 4, 0, 86), new(-.06, -.02))
        };
        var evidence = Evidence(
            [Removal("Old", InteractionTarget.Artifact)],
            [Removal("New", InteractionTarget.Creature)], measured) with
        {
            Unfavourable = adverse
        };

        var answer = SwapVerdictRules.Decide(evidence);

        Assert.Equal(SwapVerdict.YourCall, answer.Verdict);
        Assert.Contains(answer.Reasons, reason => reason.Contains("adverse reading") && reason.Contains("-6 to -2 percentage points"));
    }

    /// <summary>Checks that adverse opponent evidence can make the recommendation inconclusive.</summary>
    [Fact]
    public void UnfavourableOpponentLossIsCannotTell()
    {
        var measured = Measurement(.02);
        var unfavourable = measured with
        {
            PairedNormalPace = new(new(10, 4, 0, 86), new(-.06, -.02))
        };
        var evidence = Evidence([Card("Old")], [Card("New")], measured);
        Assert.Equal(SwapVerdict.CannotTell, SwapVerdictRules.Decide(evidence with { Unfavourable = unfavourable }).Verdict);
        Assert.Equal(SwapVerdict.Change, SwapVerdictRules.Decide(evidence with { Unfavourable = measured with { Headline = new(.03, .001) } }).Verdict);
    }

    /// <summary>Checks that the loss rules account for incoming interaction and unread effects.</summary>
    [Theory]
    [InlineData(false, false, SwapVerdict.Worse)]
    [InlineData(true, false, SwapVerdict.YourCall)]
    [InlineData(true, true, SwapVerdict.CannotTell)]
    [InlineData(false, true, SwapVerdict.CannotTell)]
    public void Rule5LossUsesIncomingInteractionAndUnreadText(bool interaction, bool unread, SwapVerdict expected)
    {
        var incoming = interaction ? Removal("New") : Card("New");
        SwapCardFacts[] added = unread ? [incoming, Unread("Mystery")] : [incoming];
        var evidence = Evidence(added.Select((_, index) => Card($"Old {index}")).ToArray(), added, Measurement(-.02));
        Assert.Equal(expected, SwapVerdictRules.Decide(evidence).Verdict);
    }

    /// <summary>Checks that full interaction coverage does not override a clear headline speed loss.</summary>
    [Fact]
    public void Rule5HeadlineLossTakesPriorityOverFullCoverage()
    {
        var evidence = Evidence([Removal("Old")], [Removal("New")], Measurement(-.02));
        Assert.Equal(SwapVerdict.Worse, SwapVerdictRules.Decide(evidence).Verdict);
    }

    /// <summary>Reports a loss against delayed opponents as sensitivity without changing an equivalent headline verdict.</summary>
    [Fact]
    public void DelayedLossAddsSensitivityWithoutOverridingEquivalentHeadline()
    {
        var measured = Measurement() with { Opponents = [(0, new(0, .01)), (3, new(-.005, .001))] };
        var answer = SwapVerdictRules.Decide(Evidence([Card("Old")], [Card("New")], measured));

        Assert.Equal(SwapVerdict.NoRealDifference, answer.Verdict);
        Assert.Contains(answer.Notes, note => note.Contains("delayed by 3 turns as a sensitivity scenario"));
    }

    /// <summary>Checks that distinct replacement interactions cover the outgoing roles regardless of their input order.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Rule6FindsOneToOneCoverageInEitherIncomingOrder(bool broadFirst)
    {
        var creature = Removal("New creature", InteractionTarget.Creature);
        var broad = Removal("New broad", InteractionTarget.Creature | InteractionTarget.Artifact);
        var evidence = Evidence([Removal("Old creature", InteractionTarget.Creature), Removal("Old artifact")],
            broadFirst ? [broad, creature] : [creature, broad], Measurement(.02));
        Assert.Equal(SwapVerdict.Change, SwapVerdictRules.Decide(evidence).Verdict);
    }

    /// <summary>Checks that one replacement cannot cover several cuts and unread outgoing effects remain visible.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Rule7DoesNotReuseCoverageOrOverlookUnreadOutgoingText(bool unread)
    {
        var broad = Removal("New broad", InteractionTarget.Creature | InteractionTarget.Artifact);
        var outgoing = unread ? Unread("Mystery") : Removal("Old artifact");
        var evidence = Evidence([Removal("Old creature", InteractionTarget.Creature), outgoing], [broad, Card("New")], Measurement(.02));
        Assert.Equal(SwapVerdict.YourCall, SwapVerdictRules.Decide(evidence).Verdict);
    }

    /// <summary>Checks the verdict for added interaction without a clear speed improvement.</summary>
    [Fact]
    public void Rule7InteractionComesInWithoutSpeedGain()
    {
        var evidence = Evidence([Card("Old")], [Removal("New")]);
        Assert.Equal(SwapVerdict.YourCall, SwapVerdictRules.Decide(evidence).Verdict);
    }

    /// <summary>Checks that normal-pace loss prevents an unconditional recommendation when interaction coverage is partial.</summary>
    [Theory]
    [InlineData(0, SwapVerdict.Worse)]
    [InlineData(.02, SwapVerdict.YourCall)]
    public void NormalPaceLossBlocksUnconditionalChangeWithPartialInteraction(double soloMean, SwapVerdict expected)
    {
        var measured = Measurement(soloMean) with
        {
            PairedNormalPace = new(new(10, 3, 0, 87), new(-.04, -.02)),
            Opponents = [(0, new(.03, .002)), (2, new(.03, .001))]
        };
        var outgoing = Removal("Old") with { Reading = GoldfishCardStatus.Partial, UnreadLines = ["Unknown text"] };
        var incoming = Removal("New") with { Reading = GoldfishCardStatus.Partial, UnreadLines = ["Another effect"] };
        var answer = SwapVerdictRules.Decide(Evidence([outgoing], [incoming], measured));

        Assert.Equal(expected, answer.Verdict);
        Assert.Contains(answer.Reasons, reason => reason.Contains("normal-pace") && reason.Contains("-4 to -2 percentage points"));
        Assert.Contains(answer.Notes, note => note.Contains("sensitivity scenario") && note.Contains("+2.9 to +3.1 percentage points"));
    }

    /// <summary>Checks that normal-pace adverse evidence counts as a loss only beyond the stated interval threshold.</summary>
    [Theory]
    [InlineData(-.0101, SwapVerdict.YourCall)]
    [InlineData(-.01, SwapVerdict.Change)]
    public void NormalPaceAdverseIntervalMustClearTheLossThreshold(double upper, SwapVerdict expected)
    {
        var measured = Measurement(.02) with
        {
            PairedNormalPace = new(new(10, 3, 0, 87), new(-.04, upper))
        };
        var answer = SwapVerdictRules.Decide(Evidence([Card("Old")], [Card("New")], measured));

        Assert.Equal(expected, answer.Verdict);
    }

    /// <summary>Checks that equivalent coverage alone does not justify changing the deck.</summary>
    [Theory]
    [InlineData(.001, SwapVerdict.NoRealDifference)]
    [InlineData(.03, SwapVerdict.CannotTell)]
    public void CoveredInteractionWithoutHeadlineGainDoesNotRecommendChange(double margin, SwapVerdict expected)
    {
        var measured = Measurement(0, margin);
        var answer = SwapVerdictRules.Decide(Evidence([Removal("Old")], [Removal("New")], measured));

        Assert.Equal(expected, answer.Verdict);
    }

    /// <summary>Checks that an unread outgoing effect turns a measured speed gain into a faster tradeoff.</summary>
    [Fact]
    public void Rule8GainWithUnreadOutgoingTextIsFasterYourCall()
    {
        var evidence = Evidence([Unread("Old")], [Card("New")], Measurement(.02));
        Assert.Equal(SwapVerdict.FasterYourCall, SwapVerdictRules.Decide(evidence).Verdict);
    }

    /// <summary>Checks that a measured gain includes the warning for unread incoming text.</summary>
    [Theory]
    [InlineData(false, SwapVerdict.CannotTell)]
    [InlineData(true, SwapVerdict.FasterYourCall)]
    public void GainWithUnreadIncomingTextCarriesTheNote(bool unreadOutgoing, SwapVerdict expected)
    {
        var outgoing = unreadOutgoing ? Unread("Old") : Card("Old");
        var evidence = Evidence([outgoing], [Unread("New")], Measurement(.02));
        var answer = SwapVerdictRules.Decide(evidence);
        Assert.Equal(expected, answer.Verdict);
        Assert.Contains("Not read on New: Draw an extra card.", answer.Notes);
    }

    /// <summary>Checks ordering of notes and confirms that adding estimate notes leaves the verdict intact.</summary>
    [Theory]
    [InlineData(false, SwapVerdict.CannotTell)]
    [InlineData(true, SwapVerdict.FasterYourCall)]
    public void EstimateNotesFollowExistingNotesInSwapOrderWithoutChangingTheAnswer(bool unreadOutgoing, SwapVerdict expected)
    {
        var outgoing = unreadOutgoing ? Unread("Old") : Card("Old");
        var incoming = Unread("New");
        var measurement = Measurement(.02);
        var baseline = SwapVerdictRules.Decide(Evidence([outgoing], [incoming], measurement));
        const string outgoingEstimate = "Estimate for Old";
        const string incomingEstimate = "Estimate for New";
        var answer = SwapVerdictRules.Decide(Evidence(
            [outgoing with { Estimates = [outgoingEstimate] }],
            [incoming with { Estimates = [outgoingEstimate, incomingEstimate] }], measurement));

        Assert.Equal(expected, answer.Verdict);
        Assert.Equal(baseline.Verdict, answer.Verdict);
        Assert.Equal(baseline.Reasons.ToArray(), answer.Reasons.ToArray());
        Assert.Equal(baseline.GivesUp.ToArray(), answer.GivesUp.ToArray());
        Assert.Equal(baseline.Notes.Concat([outgoingEstimate, incomingEstimate]).ToArray(), answer.Notes.ToArray());
    }

    /// <summary>Checks that the example faster swap reports a tradeoff and names the artifact removal it loses.</summary>
    [Fact]
    public void KellanStyleSwapIsFasterYourCallAndNamesArtifactRemoval()
    {
        var evidence = Evidence([Removal("Kellan")], [Card("New")], Measurement(.02));
        var answer = SwapVerdictRules.Decide(evidence);
        Assert.Equal(SwapVerdict.FasterYourCall, answer.Verdict);
        Assert.Contains("Artifact removal from Kellan.", answer.GivesUp);
    }

    /// <summary>Checks that a meaningful difference is determined by the paired interval endpoints.</summary>
    [Theory]
    [InlineData(.0101, .03, SwapVerdict.Change)]
    [InlineData(.01, .03, SwapVerdict.CannotTell)]
    [InlineData(-.03, -.0101, SwapVerdict.Worse)]
    [InlineData(-.03, -.01, SwapVerdict.CannotTell)]
    [InlineData(-.01, .01, SwapVerdict.NoRealDifference)]
    [InlineData(-.009, .0101, SwapVerdict.CannotTell)]
    [InlineData(-.03, .03, SwapVerdict.CannotTell)]
    public void PairedIntervalEndpointsDetermineMeaningfulHeadlineDifference(double lower, double upper, SwapVerdict expected)
    {
        var measured = Measurement(.04) with
        {
            PairedHeadline = new(new(20, 3, 3, 74), new(lower, upper))
        };
        Assert.Equal(expected, SwapVerdictRules.Decide(Evidence([Card("Old")], [Card("New")], measured)).Verdict);
    }

    /// <summary>Checks that a zero legacy margin is not treated as a measured uncertainty interval.</summary>
    [Fact]
    public void LegacyFlatZeroMarginSuppliesNoUsableInterval()
    {
        var answer = SwapVerdictRules.Decide(Evidence([Card("Old")], [Card("New")], Measurement(0, 0)));

        Assert.Equal(SwapVerdict.CannotTell, answer.Verdict);
        Assert.Contains(answer.Reasons, reason => reason.Contains("usable win-rate interval"));
    }

    /// <summary>Checks that perfect paired agreement still needs an interval narrow enough for equivalence.</summary>
    [Theory]
    [InlineData(100, SwapVerdict.CannotTell)]
    [InlineData(10000, SwapVerdict.NoRealDifference)]
    public void ZeroDiscordanceStillRequiresAnIntervalWithinTolerance(int games, SwapVerdict expected)
    {
        var counts = new PairedWinCounts(20, 0, 0, games - 20);
        var interval = PairedWinInterval.FromCounts(counts);
        var measured = Measurement(0, 0) with { PairedHeadline = new(counts, interval) };
        var answer = SwapVerdictRules.Decide(Evidence([Card("Old")], [Card("New")], measured));

        Assert.True(interval.Lower < 0 && interval.Upper > 0);
        Assert.Equal(expected, answer.Verdict);
        if (expected == SwapVerdict.CannotTell)
            Assert.Contains($"0 of {games} matched games differed at the tested turn.", answer.Notes);
    }

    /// <summary>Checks that an otherwise flat result remains inconclusive when ordinary effects are unread.</summary>
    [Fact]
    public void Rule9FlatWithUnreadNonInteractionIsCannotTell()
    {
        var evidence = Evidence([Card("Old")], [Unread("New")]);
        Assert.Equal(SwapVerdict.CannotTell, SwapVerdictRules.Decide(evidence).Verdict);
        var clear = SwapVerdictRules.Decide(evidence with { In = [Card("New")] });
        Assert.Equal(SwapVerdict.NoRealDifference, clear.Verdict);
        Assert.Contains("Opponents: not measurable for this deck.", clear.Notes);
    }

    /// <summary>Checks that losing historic support downgrades an unconditional change while preserving other verdicts.</summary>
    [Theory]
    [InlineData(.02, "historic", "Artifact", "Sorcery", SwapVerdict.FasterYourCall)]
    [InlineData(.02, "historic", "Artifact", "Legendary Creature", SwapVerdict.Change)]
    [InlineData(.02, "historic", "Sorcery", "Artifact", SwapVerdict.Change)]
    [InlineData(.02, "draw", "Artifact", "Sorcery", SwapVerdict.Change)]
    [InlineData(-.02, "historic", "Artifact", "Sorcery", SwapVerdict.Worse)]
    [InlineData(0, "historic", "Artifact", "Sorcery", SwapVerdict.NoRealDifference)]
    public void HistoricLossOnlyDowngradesChange(double gain, string commanderText, string outgoingType,
        string incomingType, SwapVerdict expected)
    {
        var evidence = Evidence([Card("Old") with { TypeLine = outgoingType }],
            [Card("New") with { TypeLine = incomingType }], Measurement(gain)) with
        {
            CommanderTexts = [commanderText]
        };
        var answer = SwapVerdictRules.Decide(evidence);
        Assert.Equal(expected, answer.Verdict);
        if (expected == SwapVerdict.FasterYourCall)
            Assert.Equal("The swap wins sooner more often, with a tradeoff.", answer.Reasons[0]);
    }

    /// <summary>Checks that a lost historic theme does not replace a stronger adverse result.</summary>
    [Fact]
    public void HistoricLossDoesNotOverrideUnfavourableComparison()
    {
        var evidence = Evidence([Card("Old") with { TypeLine = "Artifact" }], [Card("New")], Measurement(.02)) with
        {
            CommanderTexts = ["historic"],
            Unfavourable = Measurement()
        };
        Assert.Equal(SwapVerdict.CannotTell, SwapVerdictRules.Decide(evidence).Verdict);
    }

    /// <summary>Checks that full interaction coverage still leaves a historic tradeoff to the owner when speed is unchanged.</summary>
    [Fact]
    public void CoveredInteractionWithHistoricLossAndNoClearSpeedGainIsYourCall()
    {
        var evidence = Evidence([Removal("Old") with { TypeLine = "Artifact" }], [Removal("New")]) with
        {
            CommanderTexts = ["historic"]
        };
        var answer = SwapVerdictRules.Decide(evidence);
        Assert.Equal(SwapVerdict.YourCall, answer.Verdict);
        Assert.Equal("The incoming cards cover the interaction traded away, but the swap leaves fewer cards for your commander's plan.",
            answer.Reasons[0]);
    }

    /// <summary>Builds the verdict evidence for the supplied interaction roles and card readings.</summary>
    internal static SwapEvidence Evidence(SwapCardFacts[] outgoing, SwapCardFacts[] incoming, SwapMeasurement? measurement = null) =>
        new(outgoing, incoming, measurement ?? Measurement(), null, Summary(), Summary(), false, [], HeadlineTurn: 5);

    /// <summary>Creates the baseline or variant result summary used by verdict fixtures.</summary>
    internal static InteractionSummary Summary() => new([], new Dictionary<InteractionJob, int>(),
        new Dictionary<InteractionTarget, int>(), 0, 0, new Dictionary<string, int>(), []);

    /// <summary>Constructs a paired measurement with explicit estimates and uncertainty endpoints.</summary>
    internal static SwapMeasurement Measurement(double mean = 0, double margin = .001)
    {
        var totals = new SwapTotals(100, [], (0, 0, 0, 0));
        return new(new(mean, margin), new(0, .001), [], null, null, totals, totals);
    }

    /// <summary>Creates a named fixture card with the relevant interaction, type, or reading data.</summary>
    internal static SwapCardFacts Card(string name) => new(name, GoldfishCardStatus.Full, [], false, false, null, false, 2, "Sorcery");

    /// <summary>Creates a fixture card whose relevant behavior is unread.</summary>
    internal static SwapCardFacts Unread(string name) =>
        Card(name) with { Reading = GoldfishCardStatus.Partial, UnreadLines = ["Draw an extra card."] };

    /// <summary>Creates a removal interaction profile with the requested targets, cost, and timing.</summary>
    internal static SwapCardFacts Removal(string name, InteractionTarget hits = InteractionTarget.Artifact) =>
        Card(name) with { Interaction = new(name, InteractionJob.RemoveOne, hits, 2, false, true, false, FromOwner: false) };
}
