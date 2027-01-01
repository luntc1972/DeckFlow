using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Tests.Goldfish.ChainedLifeLossTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.TableChosenSweepTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Checks that the pilot budgets life lost during entry and reanimation.</summary>
public sealed class CastForecastEntryTests
{
    private static readonly GoldfishCard Swamp = BasicLand("Swamp", "B");
    private static readonly GoldfishCard Reanimate = Read("Reanimate", "Sorcery",
        "Put target creature card from a graveyard onto the battlefield under your control. You lose life equal to its mana value.",
        "{B}", 1);
    private static readonly GoldfishCard Rager = Read("Phyrexian Rager", "Creature — Phyrexian Horror",
        "When this creature enters, you draw a card and you lose 1 life.", "{2}{B}", 3, 2, 2);
    private static readonly GoldfishCard Vampire = Read("Barony Vampire", "Creature — Vampire", "", "{2}{B}", 3, 3, 2);
    private static readonly GoldfishCard Carnival = Read("Carnival of Souls", "Enchantment",
        "Whenever a creature enters, you lose 1 life and add {B}.", "{1}{B}", 2);
    private static readonly GoldfishCard Soul = Read("Soul of the Harvest", "Creature — Elemental",
        "Trample\nWhenever another nontoken creature you control enters, you may draw a card.", "{4}{G}{G}", 6, 6, 6);
    private static readonly GoldfishCard Tribute = Read("Tribute to the World Tree", "Enchantment",
        "Whenever a creature you control enters, draw a card if its power is 3 or greater. "
        + "Otherwise, put two +1/+1 counters on it.", "{G}{G}{G}", 3);

    /// <summary>Reserves the reanimated creature's mana value and any life lost on its entry.</summary>
    [Theory]
    [InlineData(false, 5)]
    [InlineData(false, 6)]
    [InlineData(true, 4)]
    [InlineData(true, 5)]
    public void CastNext_WithReanimate_BudgetsTargetAndEntryLoss(bool returnsRager, int life)
    {
        GoldfishCard target = returnsRager ? Rager : Read("Spined Wurm", "Creature — Wurm", "", "{4}{G}", 5, 5, 4);
        RunTable([Reanimate, Swamp, target], 1, (_, caster) =>
        {
            caster.Player.Hand.Add(3);
            caster.Player.DiscardCard(3);

            AssertLifeBoundary(caster, life, returnsRager ? 4 : 5, draws: returnsRager ? 1 : 0);
        });
    }

    /// <summary>Reserves one Sheoldred trigger for an enters-or-attacks loot on entry.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void CastNext_WithDreadwingScavenger_BudgetsItsEntryDraw(int life)
    {
        var scavenger = Read("Dreadwing Scavenger", "Creature — Bird Horror",
            "Flying\nWhenever this creature enters or attacks, draw a card, then discard a card.\n"
            + "Threshold — This creature gets +1/+1 and has deathtouch as long as there are seven or more cards in your graveyard.",
            "{1}{U}{B}", 3, 2, 2);
        RunSpell(scavenger, 0, (game, caster) =>
        {
            game.Seats[0].Player.Resolve(1);
            AssertLifeBoundary(caster, life, loss: 2, draws: 1);
        }, Sheoldred);
    }

    /// <summary>Reserves both Sheoldred triggers from the Overlord's entry draw.</summary>
    [Theory]
    [InlineData(4)]
    [InlineData(5)]
    public void CastNext_WithOverlordOfTheFloodpits_BudgetsBothEntryDraws(int life)
    {
        var overlord = Read("Overlord of the Floodpits", "Enchantment Creature — Avatar Horror",
            "Impending 4—{1}{U}{U}\nFlying\nWhenever this permanent enters or attacks, draw two cards, then discard a card.",
            "{3}{U}{U}", 5, 5, 3);
        RunSpell(overlord, 0, (game, caster) =>
        {
            game.Seats[0].Player.Resolve(1);
            AssertLifeBoundary(caster, life, loss: 4, draws: 2);
        }, Sheoldred);
    }

    /// <summary>Reserves two life per card replaced by Enterprise-C, including an empty hand.</summary>
    [Theory]
    [InlineData(0, 1)]
    [InlineData(0, 2)]
    [InlineData(1, 2)]
    [InlineData(1, 3)]
    [InlineData(2, 4)]
    [InlineData(2, 5)]
    public void CastNext_WithEnterpriseC_BudgetsTheRemainingHand(int cards, int life)
    {
        var enterprise = Read("U.S.S. Enterprise-C, Time-Tossed", "Legendary Artifact — Spacecraft",
            "When U.S.S. Enterprise-C enters or dies, you may discard your hand. If you do, draw a card for each card discarded this way.\n"
            + "Station\n3+ | Flying", "{5}", 5, 6, 6);
        RunSpell(enterprise, cards, (game, caster) =>
        {
            game.Seats[0].Player.Resolve(1);
            AssertLifeBoundary(caster, life, loss: cards * 2, draws: cards);
        }, Sheoldred);
    }

    /// <summary>Reserves the life Carnival of Souls charges for a creature entering.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void CastNext_WithCarnivalOfSouls_BudgetsCreatureEntryLoss(int life)
    {
        RunWithListener(Vampire, Carnival, caster => AssertLifeBoundary(caster, life, loss: 1));
    }

    /// <summary>Reserves the Sheoldred trigger from Soul of the Harvest's entry draw.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void CastNext_WithSoulOfTheHarvest_BudgetsCreatureEntryDraw(int life)
    {
        RunWithListener(Vampire, Soul, caster => AssertLifeBoundary(caster, life, loss: 2, draws: 1), Sheoldred);
    }

    /// <summary>Matches the loss caused by Tribute to the World Tree's modeled entry draw.</summary>
    [Fact]
    public void LifeLoss_WithTributeToTheWorldTree_MatchesResolvedLoss()
    {
        RunWithListener(Vampire, Tribute, caster =>
        {
            caster.Life = 3;
            double startingLife = caster.Life;
            int forecast = GoldfishCastForecast.LifeLoss(caster.Player, 1);

            Assert.Equal(GoldfishCastResult.Progress, caster.Player.Policy.CastNext());
            Assert.DoesNotContain(1, caster.Player.Hand);
            Assert.Equal((double)forecast, startingLife - caster.Life);
        }, Sheoldred);
    }

    /// <summary>Leaves the pilot's life intact when a noncreature enters under the creature listeners.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void CastNext_WithCreatureEntryListenersAndNoncreature_SpendsNoLife(int life)
    {
        var ring = Profile(Card("Sol Ring", "Artifact", "{T}: Add {C}{C}.", "{1}", 1) with { ProducedMana = ["C"] }).Library[0];
        RunTable([ring, Swamp, Soul, Tribute, Carnival], 1, (game, caster) =>
        {
            game.Seats[0].Player.Resolve(1);
            caster.Player.Resolve(3);
            caster.Player.Resolve(4);
            caster.Player.Resolve(5);

            AssertLifeBoundary(caster, life, loss: 0);
        }, Sheoldred);
    }

    /// <summary>Counts the creature's own entry loss and Carnival's loss once each.</summary>
    [Theory]
    [InlineData(4)]
    [InlineData(5)]
    public void CastNext_WithRagerAndCarnivalOfSouls_BudgetsEachLossOnce(int life)
    {
        RunWithListener(Rager, Carnival, caster => AssertLifeBoundary(caster, life, loss: 4, draws: 1), Sheoldred);
    }

    private static void RunWithListener(GoldfishCard spell, GoldfishCard listener, Action<TableGame.Seat> verify,
        GoldfishCard? rival = null)
    {
        RunTable([spell, Swamp, Swamp, Swamp, listener], 3, (game, caster) =>
        {
            if (rival is not null)
            {
                game.Seats[0].Player.Resolve(1);
            }

            caster.Player.Resolve(5);
            verify(caster);
        }, rival);
    }

    private static void AssertLifeBoundary(TableGame.Seat caster, int life, int loss, int draws = 0)
    {
        caster.Life = life;
        GoldfishPlayer player = caster.Player;
        int librarySize = player.Library.Length;
        if (life == loss)
        {
            AssertHeld(caster);
            Assert.Equal(librarySize, player.Library.Length);
            Assert.Null(caster.Loss);
            return;
        }

        Assert.Equal(GoldfishCastResult.Progress, player.Policy.CastNext());
        Assert.DoesNotContain(1, player.Hand);
        Assert.Equal(librarySize - draws, player.Library.Length);
        Assert.Equal(life - loss, caster.Life);
        Assert.Null(caster.Loss);
    }
}
