using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Goldfish.Swaps;
using Xunit;
using static DeckFlow.Core.Tests.Goldfish.Swaps.SwapVerdictRulesTests;

namespace DeckFlow.Core.Tests.Goldfish.Swaps;

/// <summary>Verifies which measured differences and tradeoffs appear in swap explanations.</summary>
public sealed class SwapReasonTests
{
    /// <summary>Checks that the contribution reason describes the paired incoming and outgoing measurements.</summary>
    [Theory]
    [InlineData(-0.001, 0.003, 0.018, 0.003, "City added no measurable speed. Sleuth adds about 1.8 points.")]
    [InlineData(-0.01, 0, 0.002, 0.003, "City slowed the deck by about 1 point. Sleuth adds no measurable speed.")]
    [InlineData(0.01, 0, -0.02, 0, "City added about 1 point. Sleuth slows the deck by about 2 points.")]
    public void ContributionDescribesPairedDifferences(double outgoing, double outgoingMargin, double incoming,
        double incomingMargin, string expected)
    {
        Assert.Equal(expected, SwapReason.Contribution(["City"], ["Sleuth"],
            new(new(outgoing, outgoingMargin), new(incoming, incomingMargin))));
    }

    /// <summary>Checks that several changed cards are explained as one swap set.</summary>
    [Fact]
    public void ContributionDescribesEachSwapSetTogether()
    {
        Assert.Equal("City and Forest together added about 2 points. Sleuth and Guide together add about 1 point.",
            SwapReason.Contribution(["City", "Forest"], ["Sleuth", "Guide"], new(new(0.02, 0), new(0.01, 0))));
    }

    /// <summary>Verifies that a newly missed interaction floor leads the reasons.</summary>
    [Fact]
    public void NewlyMissedFloorIsListedFirst()
    {
        var removed = Removal("Old") with { TypeLine = "Legendary Artifact", UnreadLines = ["Draw a card."] };
        var floors = new Dictionary<string, int> { ["interaction-targeted"] = 1, ["protection"] = 1 };
        var before = Summary() with
        {
            Cards = [removed.Interaction!],
            Floors = floors,
            Answers = new Dictionary<InteractionTarget, int> { [InteractionTarget.Artifact] = 1, [InteractionTarget.Creature] = 1 }
        };
        var after = Summary() with
        {
            Floors = floors,
            Answers = new Dictionary<InteractionTarget, int> { [InteractionTarget.Creature] = 1 }
        };
        var evidence = Evidence([removed], [Card("New")], Measurement(.02)) with
        {
            Before = before,
            After = after,
            CommanderTexts = ["Whenever you cast a HISTORIC spell, draw a card."]
        };

        var answer = SwapVerdictRules.Decide(evidence);
        Assert.Equal(SwapVerdict.FasterYourCall, answer.Verdict);
        Assert.Collection(answer.GivesUp,
            floor => Assert.Contains("targeted interaction", floor),
            answerLost => Assert.Contains("artifact removal", answerLost),
            uncovered => Assert.Equal("Artifact removal from Old.", uncovered),
            unread => Assert.Contains("Not read on Old: Draw a card.", unread),
            historic => Assert.Contains("historic", historic));
    }

    /// <summary>Checks that shared legendary and historic themes are reported as preserved.</summary>
    [Fact]
    public void LegendaryAndHistoricAreKeptWhenReplacementHasThem()
    {
        var outgoing = Card("Old") with { TypeLine = "Legendary Artifact" };
        var incoming = Card("New") with { TypeLine = "Legendary Creature" };
        var evidence = Evidence([outgoing], [incoming], Measurement(.02)) with
        {
            CommanderTexts = ["Legendary and historic spells you cast cost less."]
        };
        Assert.Empty(SwapVerdictRules.Decide(evidence).GivesUp);
        Assert.Collection(SwapVerdictRules.Decide(evidence with { In = [Card("New")] }).GivesUp,
            historic => Assert.Contains("historic", historic),
            legendary => Assert.Contains("legendary", legendary));
    }

    /// <summary>Checks that reasons omit metrics with no measurement.</summary>
    [Fact]
    public void ReasonsNeverMentionAnUnmeasuredValue()
    {
        var health = Health(.2, null, 12);
        var measured = Measurement(.02) with { Before = health, After = Health(.1, .4, null) };
        var evidence = Evidence([Card("Old")], [Card("New")], measured) with
        {
            Unfavourable = measured with { Before = Health(.5, .2, 12), After = Health(.01, .01, 13) }
        };
        var reasons = SwapVerdictRules.Decide(evidence).Reasons;
        Assert.Contains(reasons, reason => reason.Contains("20% to 10%"));
        Assert.DoesNotContain(reasons, reason => reason.Contains("wrong colors") || reason.Contains("Cards seen"));
        Assert.DoesNotContain(SwapVerdictRules.Decide(evidence with { Measured = measured with { Before = null } }).Reasons,
            reason => reason.Contains("low mana") || reason.Contains("wrong colors") || reason.Contains("Cards seen"));
    }

    /// <summary>Verifies that measured access, color, and win-type changes appear and mana value is presented with its qualification.</summary>
    [Fact]
    public void ReasonsShowMeasuredCardsColorsAndWinTypesAndQualifyManaValue()
    {
        var measured = Measurement(.02) with
        {
            Before = Health(null, .25, 12),
            After = Health(null, .15, 13),
            SoloBefore = new(100, [], (10, 0, 0, 0)),
            SoloAfter = new(200, [], (30, 0, 0, 0))
        };
        var evidence = Evidence([Card("Old")], [Card("New") with { ManaValue = 1 }], measured);
        var reasons = SwapVerdictRules.Decide(evidence).Reasons;
        Assert.Contains("Cards seen by turn 5 rose from 12 to 13.", reasons);
        Assert.Contains(reasons, reason => reason.Contains("wrong colors") && reason.Contains("25% to 15%"));
        Assert.Contains(reasons, reason => reason.Contains("Combo wins") && reason.Contains("10% to 15%"));
        Assert.Contains(reasons, reason => reason.StartsWith("Likely") && reason.Contains("mana value"));
    }

    /// <summary>Checks that a share change below one percentage point does not get its own reason.</summary>
    [Theory]
    [InlineData(9, false)]
    [InlineData(10, true)]
    public void ShareReasonsRequireAtLeastOnePoint(int change, bool shown)
    {
        double after = (300 - change) / 1000.0;
        var measured = Measurement() with
        {
            Before = Health(.30, .30, null),
            After = Health(after, after, null),
            SoloBefore = new(1000, [], (300, 300, 300, 300)),
            SoloAfter = new(1000, [], (300 + change, 300 + change, 300 + change, 300 + change))
        };
        var reasons = SwapVerdictRules.Decide(Evidence([Card("Old")], [Card("New")], measured)).Reasons;
        string[] labels = ["Games with low mana", "Games stuck with the wrong colors",
            "Combo wins", "Combat wins", "Commander damage wins", "Drain wins"];
        foreach (var label in labels)
            Assert.Equal(shown, reasons.Any(reason => reason.StartsWith(label, StringComparison.Ordinal)));
    }

    /// <summary>Checks that the access comparison uses the headline turn and requires a tenth of a card.</summary>
    [Theory]
    [InlineData(12.09, false)]
    [InlineData(12.1, true)]
    [InlineData(null, false)]
    public void CardsSeenOnlyComparesHeadlineTurnAndRequiresATenth(double? after, bool shown)
    {
        var beforeHealth = Health(null, null, 12);
        var afterHealth = Health(null, null, after);
        var measured = Measurement() with
        {
            Before = beforeHealth with { Turns = [beforeHealth.Turns[0] with { Turn = 1, MeanCardsSeen = 6 }, .. beforeHealth.Turns] },
            After = afterHealth with { Turns = [afterHealth.Turns[0] with { Turn = 1, MeanCardsSeen = 7 }, .. afterHealth.Turns] }
        };
        var reasons = SwapVerdictRules.Decide(Evidence([Card("Old")], [Card("New")], measured)).Reasons;
        Assert.DoesNotContain("Cards seen by turn 1 rose from 6 to 7.", reasons);
        Assert.Equal(shown, reasons.Contains("Cards seen by turn 5 rose from 12 to 12.1."));
        if (!shown)
            Assert.DoesNotContain(reasons, reason => reason.StartsWith("Cards seen", StringComparison.Ordinal));
    }

    /// <summary>Verifies that the explanation does not duplicate the headline result.</summary>
    [Theory]
    [InlineData(.02)]
    [InlineData(0)]
    public void HeadlineIsNotRepeatedInReasons(double mean)
    {
        var evidence = Evidence([Card("Old")], [Card("New")], Measurement(mean, .004)) with { HeadlineTurn = 8 };
        Assert.DoesNotContain(SwapVerdictRules.Decide(evidence).Reasons,
            reason => reason.StartsWith("Wins by turn", StringComparison.Ordinal));
    }

    /// <summary>Checks that both uncertainty intervals appear when adverse readings also show normal-pace regression.</summary>
    [Fact]
    public void AdverseReadingNormalPaceRegressionShowsBothIntervals()
    {
        var measured = Measurement(.03) with
        {
            PairedHeadline = new(new(20, 0, 3, 77), new(.02, .04)),
            PairedNormalPace = new(new(10, 0, 3, 87), new(.02, .04))
        };
        var evidence = Evidence([Removal("Old")], [Removal("New")], measured) with
        {
            Unfavourable = measured with
            {
                PairedNormalPace = new(new(10, 4, 0, 86), new(-.06, -.02))
            }
        };

        var answer = SwapVerdictRules.Decide(evidence);

        Assert.Equal(SwapVerdict.CannotTell, answer.Verdict);
        Assert.Contains("The primary reading's normal-pace opponent win-rate interval was +2 to +4 percentage points.", answer.Reasons);
        Assert.Contains("The adverse reading's normal-pace opponent win-rate interval was -6 to -2 percentage points.", answer.Reasons);
    }

    /// <summary>Checks that the normal-pace loss reason identifies its uncertainty interval.</summary>
    [Fact]
    public void NormalPaceLossNamesIntervalInReasons()
    {
        var measured = Measurement() with { Opponents = [(0, new(-.02, .004))] };
        var evidence = Evidence([Card("Old")], [Card("New")], measured);
        var answer = SwapVerdictRules.Decide(evidence);
        Assert.Equal(SwapVerdict.Worse, answer.Verdict);
        Assert.Equal("The swap won less often against opponents at normal pace.", answer.Reasons[0]);
        Assert.Contains("The normal-pace opponent win-rate difference was estimated at -2.4 to -1.6 percentage points.", answer.Reasons);

        var both = SwapVerdictRules.Decide(evidence with { Measured = measured with { Headline = new(-.03, .004) } });
        Assert.Equal("The swap won less often in solo games.", both.Reasons[0]);
    }

    /// <summary>Checks that a loss against delayed opponents is presented as sensitivity evidence.</summary>
    [Theory]
    [InlineData(1, "1 turn")]
    [InlineData(2, "2 turns")]
    public void DelayedOpponentLossAppearsOnlyAsSensitivity(int delay, string delayLabel)
    {
        var measured = Measurement(.02) with { Opponents = [(delay, new(-.02, .004))] };
        var answer = SwapVerdictRules.Decide(Evidence([Card("Old")], [Card("New")], measured));

        Assert.Equal(SwapVerdict.Change, answer.Verdict);
        Assert.Contains($"With opponents delayed by {delayLabel} as a sensitivity scenario, the win-rate difference was estimated at -2.4 to -1.6 percentage points.",
            answer.Notes);
    }

    /// <summary>Combines several lost removal capabilities into one give-up reason.</summary>
    [Fact]
    public void GivesUpJoinsSeveralKindsOfRemoval()
    {
        var removed = Removal("Kellan, Inquisitive Prodigy",
            InteractionTarget.Creature | InteractionTarget.Artifact | InteractionTarget.Enchantment);
        var answer = SwapVerdictRules.Decide(Evidence([removed], [Card("New")], Measurement(.02)));

        Assert.Equal("Creature removal, artifact removal and enchantment removal from Kellan, Inquisitive Prodigy.",
            Assert.Single(answer.GivesUp));
    }

    /// <summary>Checks that the give-up reason excludes outgoing removal that has matching replacement coverage.</summary>
    [Fact]
    public void GivesUpNamesOnlyTheRemovalWithoutItsOwnReplacement()
    {
        var broad = Removal("New broad", InteractionTarget.Artifact | InteractionTarget.Creature);
        var evidence = Evidence([Removal("Old artifact"), Removal("Old creature", InteractionTarget.Creature)], [broad, Card("New")]);
        var answer = SwapVerdictRules.Decide(evidence);
        Assert.Equal(SwapVerdict.YourCall, answer.Verdict);
        Assert.Equal("Creature removal from Old creature.", Assert.Single(answer.GivesUp));
    }

    /// <summary>Checks that Saga and legendary investigate effects are recognized as commander plan support.</summary>
    [Fact]
    public void SagaAndLegendaryInvestigatorSupportTheCommandersPlan()
    {
        var evidence = Evidence(
            [Card("City of Death") with { TypeLine = "Enchantment — Saga" }],
            [Card("Morska, Undersea Sleuth") with { TypeLine = "Legendary Creature", OracleText = "Investigate." }],
            Measurement(.02)) with
        {
            CommanderTexts = ["Whenever you cast a historic spell, create a Food token.", "Investigate."]
        };
        var answer = SwapVerdictRules.Decide(evidence);
        Assert.Equal(SwapVerdict.Change, answer.Verdict);
        Assert.Equal(["City of Death: historic.", "Morska, Undersea Sleuth: historic, Clues."], answer.FitsYourPlan);
        Assert.Empty(answer.GivesUp);
    }

    /// <summary>Limits the plan-fit list to four cards and names each missing theme once.</summary>
    [Fact]
    public void PlanFitListsFourCardsAndEachLostThemeOnce()
    {
        const string tokenText = "Create a Food token. Investigate. Create a Treasure token.";
        var old = Card("Old one") with { TypeLine = "Legendary Artifact", OracleText = tokenText };
        var evidence = Evidence([old, old with { Name = "Old two" }], [Card("Beast Within"), Card("New two")]) with
        {
            CommanderTexts = ["Historic and legendary spells cost less.", tokenText]
        };
        var answer = SwapVerdictRules.Decide(evidence);
        Assert.Equal(
            ["Old one: historic, legendary, Food, Clues, Treasure.", "Old two: historic, legendary, Food, Clues, Treasure.",
                "Beast Within: none.", "New two: none."],
            answer.FitsYourPlan);
        Assert.Equal(
            [
                "The swap leaves fewer historic cards for your commander.",
                "The swap leaves fewer legendary cards for your commander.",
                "The swap leaves fewer Food cards for your commander.",
                "The swap leaves fewer Clue cards for your commander.",
                "The swap leaves fewer Treasure cards for your commander."
            ],
            answer.GivesUp);
    }

    /// <summary>Checks that unknown commander themes do not produce a plan-fit judgment.</summary>
    [Fact]
    public void PlanFitIsNotCheckedWhenCommandersImplyNoKnownThemes()
    {
        var answer = SwapVerdictRules.Decide(Evidence([Card("Old")], [Card("New")]));
        Assert.Equal("not checked. Your commanders' text names none of the themes this test knows (historic, legendary, Food, Clues, Treasure).",
            Assert.Single(answer.FitsYourPlan));
    }

    /// <summary>Builds the available health metrics used by the reason formatter fixtures.</summary>
    private static GoldfishHealth Health(double? lowMana, double? wrongColors, double? cardsSeen) =>
        new(100, 5, 100, [new(5, 100, null, null, null, null, null, cardsSeen, null, null)],
            lowMana, null, wrongColors, null, null, null, null, null, null, [], [], 0, false);
}
