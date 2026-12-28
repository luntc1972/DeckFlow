using DeckFlow.Core.Manabase;
using Xunit;

namespace DeckFlow.Core.Tests.Manabase;

public sealed class CommanderDeadlineTests
{
    [Fact]
    public void SimulateCommanderDeadline_RequiresPaymentByRequestedTurn()
    {
        SpellRequirement commander = Commander("Commander", 2);
        ManabaseDeck deck = Deck([commander], [Swamp("First"), Swamp("Second")]);

        CommanderDeadlineResult first = Simulate(deck, commander, 1);
        CommanderDeadlineResult second = Simulate(deck, commander, 2);

        Assert.Equal(0, first.CastTrials);
        Assert.Equal(first.Trials, first.ManaShortTrials);
        Assert.Equal(second.Trials, second.CastTrials);
        Assert.Equal(100, CastabilitySimulator.Simulate(deck, 2, commander, effectiveTurn: 1, genericReduction: 0, trials: 10).CastPercent);
    }

    [Fact]
    public void SimulateCommanderDeadline_TappedLandAndWrongColor_DifferentFailures()
    {
        SpellRequirement commander = Commander("Commander", 1, blackPips: 1);
        ManabaseDeck deck = Deck([commander],
            [Swamp("Tapped") with { EntersUntapped = false }, Swamp("Mountain") with { Produces = [ManaColor.Red] }]);

        CommanderDeadlineResult first = Simulate(deck, commander, 1);
        CommanderDeadlineResult third = Simulate(deck, commander, 3);
        ManabaseDeck justTapped = Deck([commander], [Swamp("Tapped") with { EntersUntapped = false }]);
        CommanderDeadlineResult tappedFirst = Simulate(justTapped, commander, 1);
        CommanderDeadlineResult tappedSecond = Simulate(justTapped, commander, 2);

        Assert.Equal(first.Trials, first.ColorShortTrials);
        Assert.Equal(0, first.ManaShortTrials);
        Assert.Equal(1, first.CompatibleSourceCards);
        Assert.Equal(100, first.NaturalSourceDrawPercent, precision: 8);
        Assert.Equal(third.Trials, third.CastTrials);
        Assert.Equal(tappedFirst.Trials, tappedFirst.ManaShortTrials);
        Assert.Equal(tappedSecond.Trials, tappedSecond.CastTrials);
    }

    [Fact]
    public void SimulateCommanderDeadline_CastableRitual_AcceleratesBeforeCurve()
    {
        SpellRequirement commander = Commander("Commander", 3, blackPips: 3);
        ManabaseDeck deck = Deck([commander], [Swamp("Swamp")]) with
        {
            TotalCards = 3,
            OneShots =
            [
                new OneShotMana
                {
                    Name = "Dark Ritual",
                    ProducedColors = [ManaColor.Black],
                    ProducedAmount = 3,
                    OwnPips = new Dictionary<ManaColor, int> { [ManaColor.Black] = 1 },
                    OwnManaValue = 1,
                },
            ],
        };

        CommanderDeadlineResult off = Simulate(deck, commander, 1);
        CommanderDeadlineResult on = Simulate(deck, commander, 1, ritualBurst: true);

        Assert.Equal(off.Trials, off.ManaShortTrials);
        Assert.Equal(on.Trials, on.CastTrials);
        Assert.Equal(1, on.ModeledRitualCards);
    }

    [Fact]
    public void SimulateCommanderDeadline_CreatureRitualCanAccelerateAfterLibraryIsExhausted()
    {
        SpellRequirement commander = Commander("Commander", 4, blackPips: 1);
        ManabaseDeck deck = Deck([commander], [Swamp("Swamp")]) with
        {
            TotalCards = 4,
            Spells =
            [
                commander,
                new SpellRequirement
                {
                    Name = "Creature",
                    ManaValue = 2,
                    Kinds = SpellKinds.Creature,
                    Pips = new Dictionary<ManaColor, int>(),
                },
            ],
            OneShots =
            [
                new OneShotMana
                {
                    Name = "Culling the Weak",
                    ProducedColors = [ManaColor.Black],
                    ProducedAmount = 4,
                    OwnPips = new Dictionary<ManaColor, int> { [ManaColor.Black] = 1 },
                    OwnManaValue = 1,
                    Condition = OneShotManaCondition.SacrificeCreature,
                },
            ],
        };

        CommanderDeadlineResult second = Simulate(deck, commander, 2, ritualBurst: true);
        CommanderDeadlineResult third = Simulate(deck, commander, 3, ritualBurst: true);

        Assert.Equal(second.Trials, second.ManaShortTrials);
        Assert.Equal(third.Trials, third.CastTrials);
    }

    [Fact]
    public void Analyze_PartnerGoal_ExcludesBothFromLibraryAndSupportsZeroCost()
    {
        SpellRequirement paid = Commander("Paid", 1, blackPips: 1);
        SpellRequirement free = Commander("Free", 0);
        ManabaseDeck deck = Deck([paid, free], [Swamp("Swamp"), Swamp("Command Zone") with { IsCommander = true }]) with
        {
            TotalCards = 12,
        };

        ManabaseReport legacy = ManabaseAnalyzer.Analyze(deck, ManabaseMode.Casual, trialsOverride: 10);
        ManabaseReport report = ManabaseAnalyzer.Analyze(deck, ManabaseMode.Casual, trialsOverride: 10, commanderByTurn: 1);

        Assert.Null(legacy.CommanderDeadlines);
        Assert.Equal(legacy.Castability.Select(row => row.CastPercent), report.Castability.Select(row => row.CastPercent));
        Assert.Collection(Assert.IsAssignableFrom<IReadOnlyList<CommanderDeadlineResult>>(report.CommanderDeadlines),
            first =>
            {
                Assert.Equal(paid.Name, first.CommanderName);
                Assert.Equal(10, first.LibraryCards);
                Assert.Equal(1, first.ModeledLandCards);
                Assert.Equal(80, first.NaturalSourceDrawPercent, precision: 8);
            },
            second =>
            {
                Assert.Equal(free.Name, second.CommanderName);
                Assert.Equal(second.Trials, second.CastTrials);
                Assert.Equal(10, second.LibraryCards);
            });
    }

    private static CommanderDeadlineResult Simulate(ManabaseDeck deck, SpellRequirement commander, int turn, bool ritualBurst = false)
        => CastabilitySimulator.SimulateCommanderDeadline(deck, commander, turn, trials: 10, ritualBurst: ritualBurst);

    private static SpellRequirement Commander(string name, int manaValue, int blackPips = 0) => new()
    {
        Name = name,
        ManaValue = manaValue,
        IsCommander = true,
        Pips = blackPips > 0 ? new Dictionary<ManaColor, int> { [ManaColor.Black] = blackPips } : new Dictionary<ManaColor, int>(),
    };

    private static ManaSource Swamp(string name) => new()
    {
        Name = name,
        Produces = [ManaColor.Black],
    };

    private static ManabaseDeck Deck(IReadOnlyList<SpellRequirement> commanders, IReadOnlyList<ManaSource> sources) => new()
    {
        TotalCards = commanders.Count + sources.Count,
        CommanderCount = commanders.Count,
        Sources = sources,
        Spells = commanders,
        IsSingleton = true,
        AverageManaValue = 2,
    };
}
