using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.ChainedLifeLossTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableChosenSweepTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;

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

    /// <summary>Reserves the rival's discard drain for each card exchanged by either spell.</summary>
    [Theory]
    [InlineData(false, 1, 2)]
    [InlineData(false, 1, 3)]
    [InlineData(false, 2, 4)]
    [InlineData(false, 2, 5)]
    [InlineData(true, 1, 2)]
    [InlineData(true, 1, 3)]
    [InlineData(true, 2, 4)]
    [InlineData(true, 2, 5)]
    public void CastNext_WithHandExchangeAndRivalDiscardDrain_BudgetsEachDiscard(bool will, int cards, int life)
    {
        var spell = will
            ? Read("Will of the Jeskai", "Sorcery",
                "Choose one. If you control a commander as you cast this spell, you may choose both instead.\n"
                + "• Each player may discard their hand and draw five cards.\n"
                + "• Each instant and sorcery card in your graveyard gains flashback until end of turn. "
                + "The flashback cost is equal to its mana cost.", "{3}{R}", 4)
            : EnterpriseWithHandExchange();
        RunSpell(spell, cards, (game, caster) =>
        {
            game.Seats[0].Player.Resolve(1);
            AssertLifeBoundary(caster, life, loss: cards * 2, draws: will ? 5 : cards);
        }, RivalDiscardDrain());
    }

    /// <summary>Matches Malakir Rebirth's resolved two-life cost with and without a modeled payment.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LifeLoss_WithMalakirRebirth_CountsTwoLifeExactlyOnce(bool modeled)
    {
        var rebirth = Read("Malakir Rebirth // Malakir Mire", "Instant", "", "{B}", 1) with
        {
            Effects = modeled ? [new Effect(EffectKind.LifeLoss, Trigger.Resolution, 2)] : [],
        };
        RunTable([rebirth, Swamp, Vampire], 1, (_, caster) =>
        {
            GoldfishPlayer player = caster.Player;
            player.Resolve(3);
            caster.Life = 3;

            int forecast = GoldfishCastForecast.LifeLoss(player, 1);
            Assert.True(player.Cast(1, free: true));
            Assert.Equal(2, forecast);
            Assert.Equal(forecast, 3 - caster.Life);
        });
    }

    /// <summary>Allows Enterprise-C to cast at one life when its exchange would discard a combo piece.</summary>
    [Fact]
    public void CastNext_WithEnterpriseCAndComboPiece_SkipsTheExchange()
    {
        var enterprise = EnterpriseWithHandExchange();
        var piece = Read("Spined Wurm", "Creature — Wurm", "", "{4}{G}", 5, 5, 4);
        var partner = Vampire;
        GoldfishDeck[] decks = Create();
        decks[0] = Deck([Blank], [Sheoldred]);
        decks[2] = Deck([Blank], [enterprise, Swamp, Swamp, Swamp, Swamp, Swamp, piece, partner],
            new GoldfishCombo([piece.Name, partner.Name]));
        var game = new TableGame(decks, 7, 0, [2, 0, 3, 1],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true });
        bool verified = false;
        game.Run(default, caster =>
        {
            if (caster != game.Seats[2] || game.Turn != 1 || verified)
            {
                return;
            }

            verified = true;
            GoldfishPlayer player = caster.Player;
            PrepareMana(player, 5);
            player.Hand.Add(7);
            Assert.True(player.Policy.IsPiece(7));
            game.Seats[0].Player.Resolve(1);

            AssertLifeBoundary(caster, life: 1, loss: 0);
            Assert.Contains(7, player.Hand);
        });
        Assert.True(verified);
    }

    /// <summary>Declines Enterprise-C's exchange when casting it from the top empties the library.</summary>
    [Fact]
    public void CastNext_WithEnterpriseCAsLastLibraryCard_SkipsTheExchange()
    {
        var doctor = Read("The Fourth Doctor", "Legendary Creature — Time Lord Doctor",
            "You may look at the top card of your library any time.\n"
            + "Would You Like A...? — Once each turn, you may play a historic land or cast a historic spell from the top of your library. "
            + "When you do, create a Food token.");
        RunTable([Swamp, Swamp, Swamp, Swamp, Swamp, Swamp, doctor, Swamp, EnterpriseWithHandExchange()], 5,
            (game, caster) =>
            {
                const int enterprise = 9;
                GoldfishPlayer player = caster.Player;
                player.Resolve(7);
                int index = player.Library.IndexOf(enterprise);
                Assert.True(index >= 0);
                player.SwapLibraryCards(index, 0);
                while (player.Library.Length > 1)
                {
                    player.RemoveTop();
                }

                Assert.Equal(enterprise, player.TopCard);
                Assert.NotNull(player.HistoricTopSource(enterprise));
                game.Seats[0].Player.Resolve(1);
                caster.Life = 1;

                Assert.Equal(GoldfishCastResult.Progress, player.Policy.CastNext());
                Assert.Contains(player.Board, permanent => permanent.Id == enterprise);
                Assert.Contains(1, player.Hand);
                Assert.Equal(0, player.Library.Length);
                Assert.Equal(1, caster.Life);
                Assert.Null(caster.Loss);
            }, RivalDiscardDrain());
    }

    /// <summary>Allows Animate Dead to return a five-mana creature without spending life.</summary>
    [Fact]
    public void CastNext_WithAnimateDeadAndSpinedWurm_ReanimatesAtOneLife()
    {
        var animate = Read("Animate Dead", "Enchantment — Aura", "Enchanted creature gets -1/-0.", "{1}{B}", 2);
        var wurm = Read("Spined Wurm", "Creature — Wurm", "", "{4}{G}", 5, 5, 4);
        RunTable([animate, Swamp, Swamp, wurm], 2, (_, caster) =>
        {
            GoldfishPlayer player = caster.Player;
            player.Hand.Add(4);
            player.DiscardCard(4);

            AssertLifeBoundary(caster, life: 1, loss: 0);
            Assert.Contains(player.Board, permanent => permanent.Id == 4);
        });
    }

    /// <summary>Spends Galvanic Iteration's delayed copy on the ritual that pays for Divination.</summary>
    [Fact]
    public void CastNext_WithDelayedCopyAndRitual_CastsDivinationWithoutCopyingIt()
    {
        var divination = Read("Divination", "Sorcery", "Draw two cards.", "{2}{U}", 3);
        var iteration = Read("Galvanic Iteration", "Instant",
            "When you next cast an instant or sorcery spell this turn, copy that spell. "
            + "You may choose new targets for the copy.\nFlashback {1}{U}{R}", "{U}{R}", 2);
        RunTable([divination, BasicLand("Island", "U"), Swamp, ChosenSweepLifeTests.Ritual, iteration], 2,
            (game, caster) =>
            {
                GoldfishPlayer player = caster.Player;
                player.Hand.Add(4);
                player.Hand.Add(5);
                Assert.True(player.Cast(5, free: true));
                game.Seats[0].Player.Resolve(1);

                AssertLifeBoundary(caster, life: 5, loss: 4, draws: 2);
                Assert.DoesNotContain(4, player.Hand);
                Assert.Equal(3, player.SpellsCastThisTurn);
            }, Sheoldred);
    }

    private static GoldfishCard RivalDiscardDrain() =>
        Read("Discard listener", "Enchantment",
            "Whenever an opponent discards a card, that player loses 2 life.", "{B}", 1) with
        {
            Effects = [new Effect(EffectKind.OpponentLifeLoss, Trigger.AnyCardDiscarded, 2)],
        };

    private static GoldfishCard EnterpriseWithHandExchange() =>
        Read("U.S.S. Enterprise-C, Time-Tossed", "Legendary Artifact — Spacecraft",
            "When U.S.S. Enterprise-C enters or dies, you may discard your hand. If you do, draw a card for each card discarded this way.\n"
            + "Station\n3+ | Flying", "{5}", 5, 6, 6);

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
