using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Goldfish.Swaps;
using Xunit;

namespace DeckFlow.Core.Tests.Goldfish.Swaps;

public sealed class SwapVerdictRulesTests
{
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

    [Fact]
    public void Rule1UnconfirmedOverridesUnread()
    {
        var evidence = Evidence([Card("Mystery") with { Reading = GoldfishCardStatus.None }], [Card("New")]);
        Assert.Equal(SwapVerdict.NotConfirmed, SwapVerdictRules.Decide(evidence with { Measured = null }).Verdict);
    }

    [Theory]
    [InlineData(false, SwapVerdict.Change)]
    [InlineData(true, SwapVerdict.CannotTell)]
    public void TutorOutsideTheComboDependsOnUnsupportedCombo(bool unsupported, SwapVerdict expected)
    {
        var evidence = Evidence([Card("Old")], [Card("Tutor") with { IsTutor = true }], Measurement(.02));
        Assert.Equal(expected, SwapVerdictRules.Decide(evidence with { UnsupportedComboBefore = unsupported }).Verdict);
        Assert.Equal(expected, SwapVerdictRules.Decide(evidence with { UnsupportedComboAfter = unsupported }).Verdict);
    }

    [Fact]
    public void Rule2UnsupportedComboPieceIsEnoughWithoutTutor()
    {
        var evidence = Evidence([Card("Piece") with { IsUnsupportedComboPiece = true }], [Card("New")], Measurement(.02));
        Assert.Equal(SwapVerdict.CannotTell, SwapVerdictRules.Decide(evidence).Verdict);
    }

    [Theory]
    [InlineData(false, SwapVerdict.CannotTell)]
    [InlineData(true, SwapVerdict.Change)]
    public void Rule3NothingReadOnlyBlocksNonlandNonInteraction(bool land, SwapVerdict expected)
    {
        var evidence = Evidence([Card("Old")], [Card("New") with { IsLand = land, Reading = GoldfishCardStatus.None }], Measurement(.02));
        Assert.Equal(expected, SwapVerdictRules.Decide(evidence).Verdict);
    }

    [Fact]
    public void Rule3InteractionWithNothingReadCanStillBeCompared()
    {
        var evidence = Evidence([Removal("Old")], [Removal("New") with { Reading = GoldfishCardStatus.None }]);
        Assert.Equal(SwapVerdict.Change, SwapVerdictRules.Decide(evidence).Verdict);
    }

    [Fact]
    public void Rule4HeadlineChangeInRecommendationIsCannotTell()
    {
        var evidence = Evidence([Card("Old")], [Card("New")], Measurement(.02)) with { Unfavourable = Measurement() };
        var answer = SwapVerdictRules.Decide(evidence);
        Assert.Equal(SwapVerdict.CannotTell, answer.Verdict);
        Assert.Contains("less favourable", answer.Reasons[0]);
    }

    [Fact]
    public void UnfavourableOpponentLossIsCannotTell()
    {
        var measured = Measurement(.02);
        var unfavourable = measured with { Opponents = [(1, new SwapDifference(0, .01)), (2, new SwapDifference(-.005, .001))] };
        var evidence = Evidence([Card("Old")], [Card("New")], measured);
        Assert.Equal(SwapVerdict.CannotTell, SwapVerdictRules.Decide(evidence with { Unfavourable = unfavourable }).Verdict);
        Assert.Equal(SwapVerdict.Change, SwapVerdictRules.Decide(evidence with { Unfavourable = measured with { Headline = new(.03, .001) } }).Verdict);
    }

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

    [Fact]
    public void Rule5HeadlineLossTakesPriorityOverFullCoverage()
    {
        var evidence = Evidence([Removal("Old")], [Removal("New")], Measurement(-.02));
        Assert.Equal(SwapVerdict.YourCall, SwapVerdictRules.Decide(evidence).Verdict);
    }

    [Fact]
    public void Rule5CountsOpponentLossAtAnyDelayWithoutHeadlineLoss()
    {
        var measured = Measurement() with { Opponents = [(0, new(0, .01)), (3, new(-.005, .001))] };
        var evidence = Evidence([Card("Old")], [Card("New")], measured);
        Assert.Equal(SwapVerdict.Worse, SwapVerdictRules.Decide(evidence).Verdict);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Rule6FindsOneToOneCoverageInEitherIncomingOrder(bool broadFirst)
    {
        var creature = Removal("New creature", InteractionTarget.Creature);
        var broad = Removal("New broad", InteractionTarget.Creature | InteractionTarget.Artifact);
        var evidence = Evidence([Removal("Old creature", InteractionTarget.Creature), Removal("Old artifact")],
            broadFirst ? [broad, creature] : [creature, broad]);
        Assert.Equal(SwapVerdict.Change, SwapVerdictRules.Decide(evidence).Verdict);
    }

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

    [Fact]
    public void Rule7InteractionComesInWithoutSpeedGain()
    {
        var evidence = Evidence([Card("Old")], [Removal("New")]);
        Assert.Equal(SwapVerdict.YourCall, SwapVerdictRules.Decide(evidence).Verdict);
    }

    [Fact]
    public void InteractionSwapIgnoresOpponentLoss()
    {
        var measured = Measurement() with { Opponents = [(2, new(-.03, .001))] };
        var outgoing = Removal("Old");
        var evidence = Evidence([outgoing], [Removal("New")], measured);
        var answer = SwapVerdictRules.Decide(evidence);
        Assert.Equal(SwapVerdict.Change, answer.Verdict);
        Assert.Equal("Against opponents slowed by 2 turns, the win rate changed by -3 points (margin 0.1).", Assert.Single(answer.Notes));
        Assert.Empty(SwapVerdictRules.Decide(evidence with
        {
            Out = [outgoing with { Reading = GoldfishCardStatus.Partial, UnreadLines = ["Unknown text"] }]
        }).Notes);
    }

    [Fact]
    public void Rule8GainWithUnreadOutgoingTextIsFasterYourCall()
    {
        var evidence = Evidence([Unread("Old")], [Card("New")], Measurement(.02));
        Assert.Equal(SwapVerdict.FasterYourCall, SwapVerdictRules.Decide(evidence).Verdict);
    }

    [Theory]
    [InlineData(false, SwapVerdict.Change)]
    [InlineData(true, SwapVerdict.FasterYourCall)]
    public void GainWithUnreadIncomingTextCarriesTheNote(bool unreadOutgoing, SwapVerdict expected)
    {
        var outgoing = unreadOutgoing ? Unread("Old") : Card("Old");
        var evidence = Evidence([outgoing], [Unread("New")], Measurement(.02));
        var answer = SwapVerdictRules.Decide(evidence);
        Assert.Equal(expected, answer.Verdict);
        Assert.Contains("Not read on New: Draw an extra card.", answer.Notes);
    }

    [Theory]
    [InlineData(false, SwapVerdict.Change)]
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

    [Fact]
    public void KellanStyleSwapIsFasterYourCallAndNamesArtifactRemoval()
    {
        var evidence = Evidence([Removal("Kellan")], [Card("New")], Measurement(.02));
        var answer = SwapVerdictRules.Decide(evidence);
        Assert.Equal(SwapVerdict.FasterYourCall, answer.Verdict);
        Assert.Contains("Artifact removal from Kellan.", answer.GivesUp);
    }

    [Theory]
    [InlineData(.0099, .001, SwapVerdict.NoRealDifference)]
    [InlineData(.01, .001, SwapVerdict.Change)]
    [InlineData(.00999999999999998, .001, SwapVerdict.Change)]
    [InlineData(.01, .01, SwapVerdict.NoRealDifference)]
    [InlineData(-.0099, .001, SwapVerdict.NoRealDifference)]
    [InlineData(-.01, .001, SwapVerdict.Worse)]
    [InlineData(-.00999999999999998, .001, SwapVerdict.Worse)]
    [InlineData(-.01, .01, SwapVerdict.NoRealDifference)]
    public void MinimumDifferenceAndMarginBoundaries(double mean, double margin, SwapVerdict expected)
    {
        var evidence = Evidence([Card("Old")], [Card("New")], Measurement(mean, margin));
        Assert.Equal(expected, SwapVerdictRules.Decide(evidence).Verdict);
    }

    [Fact]
    public void Rule9FlatWithUnreadNonInteractionIsCannotTell()
    {
        var evidence = Evidence([Card("Old")], [Unread("New")]);
        Assert.Equal(SwapVerdict.CannotTell, SwapVerdictRules.Decide(evidence).Verdict);
        var clear = SwapVerdictRules.Decide(evidence with { In = [Card("New")] });
        Assert.Equal(SwapVerdict.NoRealDifference, clear.Verdict);
        Assert.Contains("Opponents: not measurable for this deck.", clear.Notes);
    }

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

    internal static SwapEvidence Evidence(SwapCardFacts[] outgoing, SwapCardFacts[] incoming, SwapMeasurement? measurement = null) =>
        new(outgoing, incoming, measurement ?? Measurement(), null, Summary(), Summary(), false, false, [], HeadlineTurn: 5);

    internal static InteractionSummary Summary() => new([], new Dictionary<InteractionJob, int>(),
        new Dictionary<InteractionTarget, int>(), 0, 0, new Dictionary<string, int>(), []);

    internal static SwapMeasurement Measurement(double mean = 0, double margin = .001)
    {
        var totals = new SwapTotals(100, [], (0, 0, 0, 0));
        return new(new(mean, margin), new(0, .001), [], null, null, totals, totals);
    }

    internal static SwapCardFacts Card(string name) => new(name, GoldfishCardStatus.Full, [], false, false, null, false, 2, "Sorcery");

    internal static SwapCardFacts Unread(string name) =>
        Card(name) with { Reading = GoldfishCardStatus.Partial, UnreadLines = ["Draw an extra card."] };

    internal static SwapCardFacts Removal(string name, InteractionTarget hits = InteractionTarget.Artifact) =>
        Card(name) with { Interaction = new(name, InteractionJob.RemoveOne, hits, 2, false, true, false, FromOwner: false) };
}
