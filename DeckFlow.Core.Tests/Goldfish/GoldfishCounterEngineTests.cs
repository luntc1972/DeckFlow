using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Exercises the counter changes and artifact-token responses of the native counter engine.</summary>
public sealed class GoldfishCounterEngineTests
{
    /// <summary>Profiles Lonis's supported counter and Clue-related abilities.</summary>
    private static GoldfishCard ReadLonis() => Assert.Single(GoldfishCardProfilerTests.Profile(
        GoldfishCardProfilerTests.Card("Lonis, Genetics Expert", "Legendary Creature — Snake Elf Detective",
            "Evolve (Whenever a creature you control enters, if that creature has greater power or toughness than this creature, put a +1/+1 counter on this creature.)"
            + "\nWhenever one or more +1/+1 counters are put on Lonis, investigate that many times."
            + "\nWhenever you sacrifice a Clue, put a +1/+1 counter on another target creature you control.", "{1}{G}{U}", 3)
        with
        {
            Power = "1",
            Toughness = "3",
        }).Library, card => card.Name == "Lonis, Genetics Expert");

    /// <summary>Equal stats do not evolve Lonis. Either greater stat evolves it and actual counter batches investigate.</summary>
    [Fact]
    public void CreatureEntered_LonisEvolvesFromGreaterStatsAndInvestigates()
    {
        GoldfishCard lonis = ReadLonis();
        GoldfishPlayer player = CreatePlayer(lonis);
        GoldfishPlayer.Permanent source = AddCreature(player, lonis, 1);
        player.CreatureEntered(source);
        player.CreatureEntered(AddCreature(player, Creature("Equal", 1, 3), 2));

        Assert.Equal(0, source.PowerCounters);
        Assert.Equal(0, player.TokenCount(GoldfishTokenType.Clue));

        player.CreatureEntered(AddCreature(player, Creature("Taller", 0, 4), 3));
        Assert.Equal(1, source.PowerCounters);
        Assert.Equal(1, player.TokenCount(GoldfishTokenType.Clue));

        player.CreatureEntered(AddCreature(player, Creature("Stronger", 3, 1), 4));
        GoldfishEffects.AddPowerCounters(player, source, 2);
        Assert.Equal(4, source.PowerCounters);
        Assert.Equal(4, player.TokenCount(GoldfishTokenType.Clue));
    }

    /// <summary>One real Clue sacrifice puts a counter on another friendly creature, when one exists.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UseClues_LonisTargetsAnotherCreatureWhenAvailable(bool hasOtherCreature)
    {
        GoldfishCard lonis = ReadLonis();
        GoldfishPlayer player = CreatePlayer(lonis);
        GoldfishPlayer.Permanent source = AddCreature(player, lonis, 1);
        GoldfishPlayer.Permanent? target = hasOtherCreature
            ? AddCreature(player, Creature("Other Creature", 2, 2), 2)
            : null;
        player.Board.Add(new GoldfishPlayer.Permanent(Land, -2, 0, true, false, 0));
        player.Board.Add(new GoldfishPlayer.Permanent(Land, -3, 0, true, false, 0));
        player.MakeTokens(GoldfishTokenType.Clue, 1);

        player.UseClues();

        Assert.Equal(0, player.TokenCount(GoldfishTokenType.Clue));
        Assert.Equal(0, source.PowerCounters);
        Assert.Equal(hasOtherCreature ? 1 : 0, target?.PowerCounters ?? 0);
    }

    /// <summary>A team-wide counter event finishes placing counters before Academy creates physical artifacts.</summary>
    [Fact]
    public void ApplyEffect_TeamCountersWithLonisAndAcademy_InvestigatesOnce()
    {
        GoldfishCard academy = Assert.Single(GoldfishCardProfilerTests.Profile(
            GoldfishCardProfilerTests.Card("Academy Manufactor", "Artifact Creature",
                "If you would create a Clue, Food, or Treasure token, instead create one of each.", "{3}", 3)
            with
            {
                Power = "1",
                Toughness = "3",
            }).Library, card => card.Name == "Academy Manufactor");
        GoldfishCard lonis = ReadLonis();
        GoldfishPlayer player = CreatePlayer(lonis, academy);
        GoldfishPlayer.Permanent source = AddCreature(player, lonis, 1);
        GoldfishPlayer.Permanent manufacturer = AddCreature(player, academy, 2);

        GoldfishEffects.ApplyEffect(player, new Effect(EffectKind.TeamPump, Trigger.Resolution, 2), null);

        Assert.Equal(2, source.PowerCounters);
        Assert.Equal(2, manufacturer.PowerCounters);
        Assert.Equal(2, player.TokenCount(GoldfishTokenType.Clue));
        Assert.Equal(2, player.TokenCount(GoldfishTokenType.Food));
        Assert.Equal(2, player.TokenCount(GoldfishTokenType.Treasure));
    }

    /// <summary>Starts a player with the cards needed for a counter-engine fixture.</summary>
    private static GoldfishPlayer CreatePlayer(GoldfishCard lonis, GoldfishCard? other = null)
    {
        var script = new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true };
        GoldfishPlayer player = new GoldfishGame(Deck([lonis], [other ?? Blank, .. Enumerable.Repeat(Blank, 11)]), null, 1, 0,
            new GoldfishStatistics(), script).Player!;
        player.Open();
        return player;
    }

    /// <summary>Creates a creature profile for counter placement.</summary>
    private static GoldfishCard Creature(string name, int power, int toughness) => Spell(name, 0) with
    {
        IsCreature = true,
        IsPermanent = true,
        Types = CardType.Creature,
        Power = power,
        Toughness = toughness,
    };

    /// <summary>Places a creature using the specified initial counter fixture.</summary>
    private static GoldfishPlayer.Permanent AddCreature(GoldfishPlayer player, GoldfishCard card, int id)
    {
        var permanent = new GoldfishPlayer.Permanent(card, -10 - id, 0, false, false, card.Power);
        player.Board.Add(permanent);
        return permanent;
    }
}
