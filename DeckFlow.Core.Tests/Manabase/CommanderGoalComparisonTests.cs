using DeckFlow.Core.Manabase;
using Xunit;
using Xunit.Abstractions;

namespace DeckFlow.Core.Tests.Manabase;

public sealed class CommanderGoalComparisonTests(ITestOutputHelper output)
{
    [Fact]
    public void CompareCommanderGoal_ChangedSourceBucketAndRepeatedName_UsesOnlySelectedSlot()
    {
        CommanderGoalLibrarySlot[] slots =
        [
            Land("island-1", "Island"),
            new("answer", "Opt") { Spell = Answer() },
            Land("island-2", "Island"),
            Land("island-3", "Island"),
            new("filler-1", "Ordinary 1"),
            new("filler-2", "Ordinary 2"),
            new("filler-3", "Ordinary 3"),
        ];
        CommanderGoalLibrarySlot proposal = new("island-2", "Blue Rock")
        {
            Source = new ManaSource { Name = "Blue Rock", Produces = [ManaColor.Blue], IsLand = false, DeployCost = 0, ManaAmount = 2 },
        };
        CommanderGoalComparisonResult result = CastabilitySimulator.CompareCommanderGoal(
            new CommanderGoalComparisonRequest(slots, proposal, Commander(), DeadlineTurn: 2)
            {
                Answer = Answer(),
                UseManaQuantity = true,
                Trials = 64,
                Seed = 4,
            });

        Assert.Equal("island-2", result.SlotId);
        Assert.Equal("Island", result.BaselineCard);
        Assert.Equal("Blue Rock", result.ProposalCard);
        Assert.Equal(slots.Select(slot => slot.SlotId), result.SlotOrder);
        Assert.Equal([64, 0, 0, 0], result.Baseline.KeepsByAttempt);
        Assert.Equal([0, 0, 64, 0], result.Neutral.KeepsByAttempt);
        Assert.Equal([64, 0, 0, 0], result.Proposal.KeepsByAttempt);
        Assert.Equal(64, result.ProposalVsBaseline.CommanderCast.Trials);
        Assert.Equal(64, result.ProposalVsBaseline.AnswerHold!.LeftFailedRightSucceeded);
        output.WriteLine("Controlled trials {0}. Baseline, neutral, proposal first casts {1}/{2}/{3}, answer holds {4}/{5}/{6}.",
            result.Trials, result.Baseline.CommanderCastTrials, result.Neutral.CommanderCastTrials, result.Proposal.CommanderCastTrials,
            result.Baseline.AnswerHeldTrials, result.Neutral.AnswerHeldTrials, result.Proposal.AnswerHeldTrials);
        output.WriteLine("Right-minus-left hold points, neutral/baseline {0}, proposal/baseline {1}, proposal/neutral {2}.",
            result.NeutralVsBaseline.AnswerHold!.DifferenceLowerBoundPoints, result.ProposalVsBaseline.AnswerHold.DifferenceLowerBoundPoints,
            result.ProposalVsNeutral.AnswerHold!.DifferenceLowerBoundPoints);
    }

    [Fact]
    public void CompareCommanderGoal_EquivalentSourceAndActivation_JoinsIdenticalOutcomes()
    {
        CommanderGoalLibrarySlot cut = Land("cut", "Island") with { ActivationProbability = 0.55 };
        CommanderGoalLibrarySlot[] slots = [cut, Land("copy", "Island"), Land("third", "Island"), new("opt", "Opt") { Spell = Answer() },
            .. Enumerable.Range(0, 12).Select(index => new CommanderGoalLibrarySlot($"filler-{index}", "Ordinary"))];
        var request = new CommanderGoalComparisonRequest(slots, cut, Commander(), DeadlineTurn: 3)
        {
            Answer = Answer(),
            Trials = 257,
            Seed = 23,
        };

        CommanderGoalComparisonResult result = CastabilitySimulator.CompareCommanderGoal(request);

        Assert.Equal(result.Baseline.CommanderCastTrials, result.Proposal.CommanderCastTrials);
        Assert.Equal(result.Baseline.KeepsByAttempt, result.Proposal.KeepsByAttempt);
        Assert.Equal(0, result.ProposalVsBaseline.CommanderCast.LeftSucceededRightFailed);
        Assert.Equal(0, result.ProposalVsBaseline.CommanderCast.LeftFailedRightSucceeded);
        CommanderGoalPairedCounts hold = Assert.IsType<CommanderGoalPairedCounts>(result.ProposalVsBaseline.AnswerHold);
        Assert.Equal(result.Baseline.AnswerUnscoredTrials, hold.BothUnscored);
        Assert.Equal(0, hold.LeftSucceededRightFailed);
        Assert.Equal(0, hold.LeftFailedRightSucceeded);
        Assert.Equal(result.Trials, hold.BothSucceeded + hold.BothFailed + hold.BothUnscored);
    }

    [Fact]
    public void CompareCommanderGoal_ChangingAnUnusedActivationNeverShiftsOtherDraws()
    {
        CommanderGoalLibrarySlot cut = new("cut", "Slow Rock")
        {
            Source = new ManaSource { Name = "Slow Rock", Produces = [ManaColor.Blue], IsLand = false, DeployCost = 8 },
        };
        CommanderGoalLibrarySlot[] slots =
        [
            cut,
            Land("first-island", "Island"),
            Land("second-island", "Island"),
            Land("third-island", "Island"),
            // Every seven-card look has an always-active ramp card in either variant.
            // These rocks also cost too much to deploy during the tested deadline.
            .. Enumerable.Range(0, 15).Select(index => cut with { SlotId = $"slow-rock-{index}" }),
        ];
        var request = new CommanderGoalComparisonRequest(slots, cut with { ActivationProbability = 0.45 }, Commander(), DeadlineTurn: 2)
        {
            Seed = 82,
            Trials = 256,
        };

        CommanderGoalComparisonResult result = CastabilitySimulator.CompareCommanderGoal(request);
        CommanderGoalPairedCounts cast = result.ProposalVsBaseline.CommanderCast;

        Assert.InRange(result.Baseline.CommanderCastTrials, 1, result.Trials - 1);
        Assert.Equal(result.Baseline.KeepsByAttempt, result.Proposal.KeepsByAttempt);
        Assert.Equal(result.Trials, cast.BothSucceeded + cast.BothFailed);
        Assert.Equal(0, cast.DifferenceLowerBoundPoints);
        Assert.Equal(0, cast.DifferenceUpperBoundPoints);
    }

    [Fact]
    public void CompareCommanderGoal_MissingOrAmbiguousIdentityOrSyntheticSource_RejectsInput()
    {
        CommanderGoalLibrarySlot cut = Land("cut", "Island");
        var request = new CommanderGoalComparisonRequest([cut], cut, Commander(), DeadlineTurn: 1);
        Assert.Throws<ArgumentException>(() => CastabilitySimulator.CompareCommanderGoal(request with
        {
            Proposal = cut with { SlotId = "" },
        }));
        Assert.Throws<ArgumentException>(() => CastabilitySimulator.CompareCommanderGoal(request with
        {
            BaselineSlots = [cut, cut],
        }));
        Assert.Throws<ArgumentException>(() => CastabilitySimulator.CompareCommanderGoal(request with
        {
            Proposal = cut with { Source = cut.Source! with { IsConditional = true, Weight = 0.25 } },
        }));
    }

    [Fact]
    public void ManabaseGoalTrialSchedule_PreparesEachAddressIndependently()
    {
        var schedule = new ManabaseGoalTrialSchedule(17, 4, seed: 103);
        schedule.PrepareTrial(2);
        int[] firstAttempt = schedule.OrderAt(0).ToArray();
        int[] laterAttempt = schedule.OrderAt(2).ToArray();
        double slotOne = schedule.ActivationRollAt(1);
        double slotTwo = schedule.ActivationRollAt(2);
        double laterKeep = schedule.KeepRollAt(2);

        schedule.PrepareTrial(77);
        schedule.PrepareTrial(2);

        Assert.Equal(firstAttempt, schedule.OrderAt(0).ToArray());
        Assert.Equal(laterAttempt, schedule.OrderAt(2).ToArray());
        Assert.NotEqual(firstAttempt, laterAttempt);
        Assert.Equal(Enumerable.Range(0, 17), laterAttempt.Order());
        Assert.NotEqual(slotOne, slotTwo);
        Assert.Equal(slotOne, schedule.ActivationRollAt(1));
        Assert.Equal(slotTwo, schedule.ActivationRollAt(2));
        Assert.Equal(laterKeep, schedule.KeepRollAt(2));
    }

    [Fact]
    public void CompareCommanderGoal_RitualFirstCast_KeepsUnknownsInPairedBounds()
    {
        SpellRequirement answer = Answer() with { ManaValue = 0, Pips = new Dictionary<ManaColor, int>() };
        CommanderGoalLibrarySlot ritual = new("cut", "Dark Ritual")
        {
            Ritual = new OneShotMana
            {
                Name = "Dark Ritual",
                OwnManaValue = 1,
                OwnPips = new Dictionary<ManaColor, int> { [ManaColor.Black] = 1 },
                ProducedAmount = 3,
                ProducedColors = [ManaColor.Black],
            },
        };
        CommanderGoalLibrarySlot rock = new("cut", "Black Rock")
        {
            Source = new ManaSource { Name = "Black Rock", Produces = [ManaColor.Black], IsLand = false, DeployCost = 0 },
        };
        SpellRequirement commander = Commander() with { Pips = new Dictionary<ManaColor, int> { [ManaColor.Black] = 1 } };
        var request = new CommanderGoalComparisonRequest(
        [
            new("swamp", "Swamp") { Source = new ManaSource { Name = "Swamp", Produces = [ManaColor.Black] } },
            ritual,
            new("answer", "Opt") { Spell = answer },
        ], rock, commander, DeadlineTurn: 1)
        {
            Answer = answer,
            RitualBurst = true,
            Trials = 16,
        };

        CommanderGoalComparisonResult result = CastabilitySimulator.CompareCommanderGoal(request);

        Assert.Equal(16, result.ProposalVsBaseline.CommanderCast.BothSucceeded);
        Assert.Equal(16, result.NeutralVsBaseline.CommanderCast.LeftSucceededRightFailed);
        Assert.Equal(16, result.Baseline.AnswerUnscoredTrials);
        Assert.Equal(16, result.ProposalVsBaseline.AnswerHold!.LeftUnscoredRightSucceeded);
        Assert.Equal(0, result.ProposalVsBaseline.AnswerHold.DifferenceLowerBoundPoints);
        Assert.Equal(100, result.ProposalVsBaseline.AnswerHold.DifferenceUpperBoundPoints);
        Assert.Equal(16, result.NeutralVsBaseline.AnswerHold!.LeftUnscoredRightFailed);
        Assert.Equal(-100, result.NeutralVsBaseline.AnswerHold.DifferenceLowerBoundPoints);
        Assert.Equal(0, result.NeutralVsBaseline.AnswerHold.DifferenceUpperBoundPoints);
        output.WriteLine("Ritual-risk trials {0}. First casts {1}/{2}/{3}, verified holds {4}/{5}/{6}, unscored holds {7}/{8}/{9}.",
            result.Trials, result.Baseline.CommanderCastTrials, result.Neutral.CommanderCastTrials, result.Proposal.CommanderCastTrials,
            result.Baseline.AnswerHeldTrials, result.Neutral.AnswerHeldTrials, result.Proposal.AnswerHeldTrials,
            result.Baseline.AnswerUnscoredTrials, result.Neutral.AnswerUnscoredTrials, result.Proposal.AnswerUnscoredTrials);
    }

    [Fact]
    public void CompareCommanderGoal_ForestForBlueFastMana_RecordsSeparateGoalEffects()
    {
        CommanderGoalLibrarySlot[] slots =
        [
            .. Enumerable.Range(0, 18).Select(index => new CommanderGoalLibrarySlot($"forest-{index}", "Forest")
            {
                Source = new ManaSource { Name = "Forest", Produces = [ManaColor.Green] },
            }),
            .. Enumerable.Range(0, 18).Select(index => Land($"island-{index}", "Island")),
            new("opt", "Opt") { Spell = Answer() },
            .. Enumerable.Range(0, 62).Select(index => new CommanderGoalLibrarySlot($"filler-{index}", $"Ordinary {index}")
            {
                Spell = new SpellRequirement { Name = $"Ordinary {index}", ManaValue = 3, Pips = new Dictionary<ManaColor, int>() },
            }),
        ];
        CommanderGoalLibrarySlot rock = new("forest-5", "Blue Rock")
        {
            Source = new ManaSource { Name = "Blue Rock", Produces = [ManaColor.Blue], IsLand = false, DeployCost = 0 },
        };
        SpellRequirement commander = Commander() with { Pips = new Dictionary<ManaColor, int> { [ManaColor.Green] = 2 } };
        var request = new CommanderGoalComparisonRequest(slots, rock, commander, DeadlineTurn: 2)
        {
            Answer = Answer(),
            GateRampOnCastable = true,
            Trials = 20_000,
            Seed = 20261228,
        };

        CommanderGoalComparisonResult result = CastabilitySimulator.CompareCommanderGoal(request);

        output.WriteLine("99 slots, seed {0}, trials {1}. Baseline/neutral/proposal casts {2}/{3}/{4}; holds {5}/{6}/{7}.",
            result.Seed, result.Trials, result.Baseline.CommanderCastTrials, result.Neutral.CommanderCastTrials,
            result.Proposal.CommanderCastTrials, result.Baseline.AnswerHeldTrials, result.Neutral.AnswerHeldTrials,
            result.Proposal.AnswerHeldTrials);
        foreach ((string label, CommanderGoalContrast contrast) in new[]
                 {
                     ("neutral vs baseline", result.NeutralVsBaseline),
                     ("proposal vs baseline", result.ProposalVsBaseline),
                     ("proposal vs neutral", result.ProposalVsNeutral),
                 })
        {
            CommanderGoalPairedCounts hold = Assert.IsType<CommanderGoalPairedCounts>(contrast.AnswerHold);
            output.WriteLine("{0}: cast lift {1:F3} pp, gains/losses {2}/{3}; hold lift {4:F3} pp, gains/losses {5}/{6}.",
                label, contrast.CommanderCast.DifferenceLowerBoundPoints, contrast.CommanderCast.LeftFailedRightSucceeded,
                contrast.CommanderCast.LeftSucceededRightFailed, hold.DifferenceLowerBoundPoints, hold.LeftFailedRightSucceeded,
                hold.LeftSucceededRightFailed);
            Assert.Equal(result.Trials, contrast.CommanderCast.Trials);
            Assert.Equal(result.Trials, hold.Trials);
        }

        Assert.Equal((12_484, 11_646, 11_570),
            (result.Baseline.CommanderCastTrials, result.Neutral.CommanderCastTrials, result.Proposal.CommanderCastTrials));
        Assert.Equal((0, 0, 93),
            (result.Baseline.AnswerHeldTrials!.Value, result.Neutral.AnswerHeldTrials!.Value, result.Proposal.AnswerHeldTrials!.Value));
        Assert.Equal(227, result.ProposalVsBaseline.CommanderCast.LeftFailedRightSucceeded);
        Assert.Equal(1141, result.ProposalVsBaseline.CommanderCast.LeftSucceededRightFailed);
        Assert.Equal(0, result.Proposal.AnswerUnscoredTrials);
    }

    [Fact]
    public void CompareCommanderGoal_ExtremeFillerCost_UsesSharedMulliganCurveCap()
    {
        CommanderGoalLibrarySlot cut = new("cut", "Inert seven")
        {
            Spell = new SpellRequirement { Name = "Inert seven", ManaValue = 7, Pips = new Dictionary<ManaColor, int>() },
        };
        CommanderGoalLibrarySlot[] slots =
        [
            Land("first", "Island"),
            Land("second", "Island"),
            Land("third", "Island"),
            Land("fourth", "Island"),
            cut,
            new("filler-1", "Ordinary"),
            new("filler-2", "Ordinary"),
        ];
        CommanderGoalLibrarySlot extreme = new("cut", "Inert extreme")
        {
            Spell = new SpellRequirement { Name = "Inert extreme", ManaValue = 1000, Pips = new Dictionary<ManaColor, int>() },
        };
        var request = new CommanderGoalComparisonRequest(slots, extreme, Commander(), DeadlineTurn: 2)
        {
            Seed = 14,
            Trials = 64,
        };

        CommanderGoalComparisonResult result = CastabilitySimulator.CompareCommanderGoal(request);

        Assert.Equal([0, 0, 0, 64], result.Baseline.KeepsByAttempt);
        Assert.Equal(result.Baseline.KeepsByAttempt, result.Proposal.KeepsByAttempt);
        Assert.Equal(result.Baseline.CommanderCastTrials, result.Proposal.CommanderCastTrials);
        Assert.Equal(result.Trials, result.ProposalVsBaseline.CommanderCast.BothSucceeded);
    }

    private static CommanderGoalLibrarySlot Land(string id, string name)
        => new(id, name) { Source = new ManaSource { Name = name, Produces = [ManaColor.Blue] } };

    private static SpellRequirement Commander() => new()
    {
        Name = "Commander",
        IsCommander = true,
        ManaValue = 2,
        Pips = new Dictionary<ManaColor, int> { [ManaColor.Blue] = 1 },
    };

    private static SpellRequirement Answer() => new()
    {
        Name = "Opt",
        Kinds = SpellKinds.Instant,
        ManaValue = 1,
        Pips = new Dictionary<ManaColor, int> { [ManaColor.Blue] = 1 },
    };
}
