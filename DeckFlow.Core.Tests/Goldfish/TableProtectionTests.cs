using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using Permanent = DeckFlow.Core.Goldfish.GoldfishPlayer.Permanent;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Verifies when Heroic Intervention and indestructibility affect table removal and combat.</summary>
public sealed class TableProtectionTests
{
    /// <summary>Checks that Heroic Intervention protects a threatened commander only when the pilot can pay for it.</summary>
    [Theory]
    [InlineData(2, true, true)]
    [InlineData(1, true, false)]
    [InlineData(2, false, false)]
    public void TryInstantRemoval_HeroicInterventionNeedsManaAndAThreatenedCommander(int greenMana, bool commander, bool protectedTarget)
    {
        var exile = ReadInstant("Exile spell", "Exile target creature.", "{W}", 1);
        var heroic = ReadInstant("Heroic Intervention",
            "Permanents you control gain hexproof and indestructible until end of turn.", "{1}{G}", 2);
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [exile]);
        decks[1] = Deck([Creature()], [heroic]);
        var game = Game(decks);
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            var owner = game.Seats[1];
            if (commander)
            {
                owner.Player.Resolve(0);
            }
            else
            {
                GoldfishEffects.CreateToken(owner.Player, 2);
            }

            var target = Assert.Single(owner.Player.Board);
            active.Player.Hand.Clear();
            active.Player.Hand.Add(1);
            active.Player.Mana.Float(new Mana(ManaColor.White, 1));
            owner.Player.Hand.Clear();
            owner.Player.Hand.Add(1);
            owner.Player.Mana.Float(new Mana(ManaColor.Green, greenMana));

            TableGame.TryInstantRemoval(active, owner, target);

            Assert.Empty(active.Player.Hand);
            Assert.Equal(!protectedTarget, target.Removed);
            Assert.Equal(protectedTarget ? 1 : 0, owner.CoreRemovalHeroicInterventionsUsed);
            Assert.Equal(!protectedTarget, owner.Player.Hand.Contains(1));
            Assert.Equal(protectedTarget ? 0 : greenMana, owner.Player.Mana.Available);
        });
    }

    /// <summary>Checks that protection applies to permanents present on resolution and expires at the turn boundary.</summary>
    [Fact]
    public void Protection_OnlyCoversExistingPermanentsUntilTheTurnEnds()
    {
        var game = Game(TableTestDecks.Create());
        var owner = game.Seats[1];
        var opponent = game.Seats[0];
        var target = new TableRemoval.Interaction(TableRemoval.Kind.Targeted, TableRemoval.Victims.Creature, Exile: true);
        var destroy = new TableRemoval.Interaction(TableRemoval.Kind.Sweep, TableRemoval.Victims.Creature);
        var exile = destroy with { Exile = true };
        var shrink = destroy with { ToughnessLimit = 2, ReducesToughness = true };
        var existing = GoldfishEffects.CreateToken(owner.Player, 2);

        game.Run(default, _ =>
        {
            if (game.Turn == 1)
            {
                TableProtection.Grant(owner.Player);
                var later = GoldfishEffects.CreateToken(owner.Player, 2);

                Assert.False(target.Matches(owner, existing, opponent));
                Assert.True(target.Matches(owner, existing, owner));
                Assert.False(destroy.Matches(owner, existing));
                Assert.True(exile.Matches(owner, existing));
                Assert.True(shrink.Matches(owner, existing));
                new TableRemoval.Target(owner, existing, target, opponent).Resolve();
                new TableRemoval.Target(owner, later, target, opponent).Resolve();
                Assert.False(existing.Removed);
                Assert.True(later.Removed);
            }
            else if (game.Turn == 2)
            {
                Assert.True(target.Matches(owner, existing, opponent));
                new TableRemoval.Target(owner, existing, target, opponent).Resolve();
                Assert.True(existing.Removed);
            }
        });
    }

    /// <summary>Distinguishes lethal combat damage from effects that reduce the protected creature's toughness to zero.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Attack_IndestructibleStopsLethalDamageButNotZeroToughness(bool infect)
    {
        var game = Game(TableTestDecks.Create());
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            var defender = game.Seats[1];
            if (infect)
            {
                defender.Poison = PodRules.LethalPoison - 4;
            }
            else
            {
                defender.Life = 4;
            }

            var blocker = GoldfishEffects.CreateToken(defender.Player, 4);
            TableProtection.Grant(defender.Player);
            var card = Creature() with
            {
                Effects = infect ? [new Effect(EffectKind.Infect, Trigger.Continuous, 1)] : [],
            };
            var attacker = new Permanent(card, -1, 0, false, false, 4);
            active.Player.Board.Add(attacker);

            TableCombat.Attack(game, active, [attacker]);

            Assert.True(attacker.Removed);
            Assert.Equal(infect, blocker.Removed);
        });
    }

    /// <summary>Creates a deterministic protection fixture with the supplied spells and creatures.</summary>
    private static TableGame Game(GoldfishDeck[] decks) =>
        new(decks, 7, 0, [0, 1, 2, 3], new GoldfishScript { KeepOpeningHand = true });

    /// <summary>Profiles the printed instant used in the table protection interaction.</summary>
    private static GoldfishCard ReadInstant(string name, string oracle, string cost, int manaValue) =>
        Assert.Single(Profile(Card(name, "Instant", oracle, cost, manaValue)).Library, card => card.Name == name);

    /// <summary>Builds the creature victim or attacker with the fixture's specified stats.</summary>
    private static GoldfishCard Creature() => new()
    {
        Name = "Test creature",
        IsCreature = true,
        IsPermanent = true,
        Types = CardType.Creature,
        Power = 4,
        Toughness = 4,
    };
}
