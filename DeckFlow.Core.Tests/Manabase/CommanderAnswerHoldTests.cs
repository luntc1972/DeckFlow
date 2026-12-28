using DeckFlow.Core.Manabase;
using Xunit;

namespace DeckFlow.Core.Tests.Manabase;

public sealed class CommanderAnswerHoldTests
{
    [Fact]
    public void SimulateCommanderDeadline_OneMultiManaSource_CannotKeepPartOfItsActivation()
    {
        SpellRequirement commander = Spell("Commander", 1, commander: true);
        SpellRequirement answer = Spell("Answer", 1);
        ManabaseDeck deck = Deck(commander, answer, [Land("Ancient Tomb", ManaColor.Colorless, amount: 2)]);

        CommanderDeadlineResult result = Simulate(deck, commander, answer, 1);

        Assert.Equal(result.Trials, result.CastTrials);
        Assert.Equal(result.Trials, Hold(result).InsufficientUntappedManaTrials);
        Assert.Equal(0, Hold(result).HeldTrials);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SimulateCommanderDeadline_AnswerLandMustBeOnlineOnFirstCast(bool answerLandUntapped)
    {
        SpellRequirement commander = Spell("Commander", 2, ManaColor.White, commander: true);
        SpellRequirement answer = Spell("Answer", 1, ManaColor.Blue);
        ManabaseDeck deck = Deck(commander, answer,
            [Land("White Tapland", ManaColor.White, untapped: false, amount: 2),
                Land("Blue Land", ManaColor.Blue, answerLandUntapped)]);

        CommanderDeadlineResult result = Simulate(deck, commander, answer, 3);

        Assert.Equal(result.Trials, result.CastTrials);
        Assert.Equal(answerLandUntapped ? result.Trials : 0, Hold(result).HeldTrials);
        Assert.Equal(answerLandUntapped ? 0 : result.Trials, Hold(result).InsufficientUntappedManaTrials);
    }

    [Fact]
    public void SimulateCommanderDeadline_HoldRequiresTheAnswerInHandAtFirstCast()
    {
        SpellRequirement commander = Spell("Commander", 0, commander: true);
        SpellRequirement answer = Spell("Answer", 0);
        ManabaseDeck deck = Deck(commander, answer, Enumerable.Range(0, 20)
            .Select(number => Land($"Island {number}", ManaColor.Blue)).ToArray());

        CommanderDeadlineResult first = Simulate(deck, commander, answer, 1, trials: 128);
        CommanderDeadlineResult later = Simulate(deck, commander, answer, 30, trials: 128);
        CommanderDeadlineResult legacy = CastabilitySimulator.SimulateCommanderDeadline(deck, commander, 30, trials: 128,
            useManaQuantity: true);

        Assert.InRange(Hold(first).HeldTrials, 1, first.Trials - 1);
        Assert.InRange(Hold(first).AnswerMissingTrials, 1, first.Trials - 1);
        Assert.Equal(first.Trials, Hold(first).HeldTrials + Hold(first).AnswerMissingTrials);
        Assert.Equal(Hold(first), Hold(later));
        Assert.Equal(legacy, later with { AnswerHold = null });
    }

    [Fact]
    public void SimulateCommanderDeadline_RitualDependentCast_StaysInUnscoredDenominator()
    {
        SpellRequirement commander = Spell("Commander", 2, ManaColor.Black, commander: true);
        SpellRequirement answer = Spell("Answer", 1, ManaColor.Black);
        ManabaseDeck deck = Deck(commander, answer, [Land("Swamp", ManaColor.Black)]) with
        {
            TotalCards = 4,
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

        CommanderDeadlineResult result = Simulate(deck, commander, answer, 1, ritualBurst: true);
        CommanderAnswerHoldResult hold = Hold(result);

        Assert.Equal(result.Trials, result.CastTrials);
        Assert.Equal(result.Trials, hold.UnscoredTrials);
        Assert.Equal(0, hold.HeldTrials);
        Assert.Equal(0, hold.InsufficientUntappedManaTrials);
    }

    [Fact]
    public void SimulateCommanderDeadline_RestrictedSourceApproximation_DoesNotCertifyHold()
    {
        SpellRequirement commander = Spell("Commander", 1, commander: true);
        SpellRequirement answer = Spell("Answer", 0);
        ManabaseDeck deck = Deck(commander, answer, [Land("Restricted", ManaColor.Green)]) with
        {
            RestrictedSourceLandNames = ["Restricted"],
        };

        CommanderDeadlineResult result = Simulate(deck, commander, answer, 1);

        Assert.Equal(result.Trials, result.CastTrials);
        Assert.Equal(result.Trials, Hold(result).UnscoredTrials);
        Assert.Equal(0, Hold(result).HeldTrials);
    }

    [Fact]
    public void SimulateCommanderDeadline_RampPaidFromUnsupportedLand_CannotProveHold()
    {
        SpellRequirement commander = Spell("Commander", 2, commander: true);
        SpellRequirement answer = Spell("Answer", 0);
        ManabaseDeck deck = Deck(commander, answer,
            [Land("Restricted", ManaColor.Green), Land("Rock", ManaColor.Colorless, amount: 2) with { IsLand = false, DeployCost = 1 }])
            with
        {
            RestrictedSourceLandNames = ["Restricted"],
        };

        CommanderDeadlineResult result = Simulate(deck, commander, answer, 2);

        Assert.Equal(result.Trials, result.CastTrials);
        Assert.Equal(result.Trials, Hold(result).UnscoredTrials);
        Assert.Equal(0, Hold(result).HeldTrials);
    }

    [Fact]
    public void SimulateCommanderDeadline_ConditionalMox_EstimateCannotProveHold()
    {
        SpellRequirement commander = Spell("Commander", 1, commander: true);
        SpellRequirement answer = Spell("Answer", 0);
        ManabaseDeck deck = Deck(commander, answer,
            [Land("Mox Amber", ManaColor.Blue) with { IsLand = false, DeployCost = 0 }]);
        var adjusted = ConditionalMoxHeuristics.Apply(deck.Sources, fastMana: 1, commanderColorMask: 0,
            legendaryPermanentCount: 12, effectiveArtifactSupport: 0);
        deck = deck with { Sources = adjusted.sources };

        CommanderDeadlineResult result = Simulate(deck, commander, answer, 1);

        Assert.Equal(result.Trials, result.CastTrials);
        Assert.Equal(result.Trials, Hold(result).UnscoredTrials);
        Assert.Equal(0, Hold(result).HeldTrials);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SimulateCommanderDeadline_OracleSpendRestriction_IsUnscoredEitherWay(bool restrictedLands)
    {
        ManabaseDeck deck = ManabaseClassifier.Classify(
        [
            new CardFact
            {
                Name = "Commander",
                TypeLine = "Legendary Creature",
                Quantity = 1,
                ManaValue = 1,
                ManaCost = "{1}",
                IsCommander = true,
            },
            new CardFact { Name = "Answer", TypeLine = "Instant", ManaCost = "{0}", Quantity = 1 },
            new CardFact
            {
                Name = "Cavern of Souls",
                TypeLine = "Land",
                Quantity = 1,
                ProducedMana = ["C", "W", "U", "B", "R", "G"],
                OracleText = "{T}: Add {C}.\n{T}: Add one mana of any color. Spend this mana only to cast a creature spell of the chosen type.",
            },
        ], restrictedLands: restrictedLands);
        SpellRequirement commander = deck.Spells.Single(spell => spell.IsCommander);
        SpellRequirement answer = deck.Spells.Single(spell => spell.Name == "Answer");

        CommanderDeadlineResult result = Simulate(deck, commander, answer, 1);
        CommanderDeadlineResult withoutHold = CastabilitySimulator.SimulateCommanderDeadline(
            deck, commander, 1, trials: result.Trials, useManaQuantity: true);

        Assert.Equal(withoutHold, result with { AnswerHold = null });
        Assert.Equal(result.Trials, result.CastTrials);
        Assert.Equal(result.Trials, Hold(result).UnscoredTrials);
        Assert.Equal(0, Hold(result).HeldTrials);
    }

    private static CommanderAnswerHoldResult Hold(CommanderDeadlineResult result)
        => Assert.IsType<CommanderAnswerHoldResult>(result.AnswerHold);

    private static CommanderDeadlineResult Simulate(
        ManabaseDeck deck, SpellRequirement commander, SpellRequirement answer, int turn, int trials = 10, bool ritualBurst = false)
        => CastabilitySimulator.SimulateCommanderDeadline(deck, commander, turn, trials: trials, useManaQuantity: true,
            ritualBurst: ritualBurst, holdAnswerName: answer.Name);

    private static SpellRequirement Spell(string name, int cost, ManaColor? color = null, bool commander = false) => new()
    {
        Name = name,
        ManaValue = cost,
        IsCommander = commander,
        Kinds = commander ? SpellKinds.Creature : SpellKinds.Instant,
        Pips = color is ManaColor pip ? new Dictionary<ManaColor, int> { [pip] = 1 } : new Dictionary<ManaColor, int>(),
    };

    private static ManaSource Land(string name, ManaColor color, bool untapped = true, int amount = 1) => new()
    {
        Name = name,
        Produces = [color],
        EntersUntapped = untapped,
        ManaAmount = amount,
    };

    private static ManabaseDeck Deck(SpellRequirement commander, SpellRequirement answer, IReadOnlyList<ManaSource> sources) => new()
    {
        TotalCards = sources.Count + 2,
        CommanderCount = 1,
        IsSingleton = true,
        Sources = sources,
        Spells = [commander, answer],
        AverageManaValue = 2,
    };
}
