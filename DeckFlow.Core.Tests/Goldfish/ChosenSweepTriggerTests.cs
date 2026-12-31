using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Manabase;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.ChosenSweepLifeTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishShippedRuleTests;
using static DeckFlow.Core.Tests.Goldfish.TableChosenSweepTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;
using Xunit;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Checks the trigger losses that affect how much life a chosen sweep can spend.</summary>
public sealed class ChosenSweepTriggerTests
{
    private const string Deluge = "Toxic Deluge";
    private const string Dreams = "Sickening Dreams";
    private const string RalFront = "Ral, Monsoon Mage";
    private const string RalBack = "Ral, Leyline Prodigy";
    private const string RalName = RalFront + " // " + RalBack;
    private const string Kambal = "Kambal, Consul of Allocation";

    private static readonly GoldfishCard Ral = Profile(new ScryfallCardData
    {
        Name = RalName,
        Cmc = 2,
        TypeLine = "Legendary Creature // Legendary Planeswalker",
        Layout = "transform",
        CardFaces =
        [
            new ScryfallFaceData
            {
                Name = RalFront, TypeLine = "Legendary Creature — Human Wizard", ManaCost = "{1}{R}", Power = "1", Toughness = "3",
                OracleText = "Instant and sorcery spells you cast cost {1} less to cast.\n"
                    + "Whenever you cast an instant or sorcery spell during your turn, flip a coin. If you lose the flip, Ral deals 1 damage to you. "
                    + "If you win the flip, you may exile Ral. If you do, return him to the battlefield transformed under his owner's control.",
            },
            new ScryfallFaceData
            {
                Name = RalBack, TypeLine = "Legendary Planeswalker — Ral", Loyalty = "2",
                OracleText = "Ral enters with an additional loyalty counter on him for each instant and sorcery spell you've cast this turn.",
            },
        ],
    }).Library.Single(card => card.Name == RalName);

    /// <summary>Leaves life for a lost Ral flip while sweeping both table victims.</summary>
    [Theory]
    [InlineData(Deluge, 5, 0, 3)]
    [InlineData(Dreams, 4, 3, 2)]
    public void CastNext_WithRalAtSweepLifeThreshold_CastsSmallerSweep(string name, int life, int otherCards, int amount)
    {
        int flips = 0;
        RunTriggerTable([Sweep(name), Swamp, Swamp, Swamp, Ral], 3, 7, (game, caster) =>
        {
            var player = caster.Player;
            player.Resolve(5);
            player.Draw(otherCards);
            caster.Life = life;
            var first = AddCreature(game.Seats[0], Body(5, amount));
            var second = AddCreature(game.Seats[1], Body(5, amount));

            player.Policy.CastNext();

            AssertSwept(caster, first, second, 1);
            Assert.Equal(1, flips);
            Assert.Equal(otherCards - (name == Dreams ? amount : 0), player.Hand.Count);
        }, coinFlip: () => LoseFlip(ref flips));
    }

    /// <summary>Requires the full bracket sweep amount plus one life for Ral's lost flip.</summary>
    [Theory]
    [InlineData(5, false)]
    [InlineData(6, true)]
    public void CastNext_WithRalAndBracketPressure_CastsOnlyWhenFullSweepIsSurvivable(int life, bool mustCast)
    {
        int flips = 0;
        var game = new GoldfishGame(Deck([Blank], [Sweep(Deluge), Swamp, Swamp, Swamp, Ral]),
            PodProfile.ForBracket(3), 7, 0, null,
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true, CoinFlip = () => LoseFlip(ref flips) });
        var player = game.Player!;
        player.StartOwnTurn();
        PrepareMana(player, 3);
        player.Resolve(5);
        game.Life = life;
        var rival = game.Rivals[0];
        rival.Pressure = 100;
        Assert.True(game.CanSweep);

        int mana = player.Mana.Available;
        player.Policy.CastNext();

        if (mustCast)
        {
            Assert.DoesNotContain(1, player.Hand);
            Assert.Equal(1, game.Life);
            Assert.Equal(1, flips);
            Assert.Equal(0, rival.Pressure);
        }
        else
        {
            Assert.Equal(new[] { 1 }, player.Hand.ToArray());
            Assert.Empty(player.Graveyard);
            Assert.All(player.Board, permanent => Assert.False(permanent.Tapped));
            Assert.Equal(mana, player.Mana.Available);
            Assert.Equal(life, game.Life);
            Assert.Equal(0, flips);
            Assert.Equal(0, player.SpellsCastThisTurn);
            Assert.Equal(100, rival.Pressure);
        }
    }

    /// <summary>Budgets a lost Ral flip for both Dark Ritual and the Deluge it funds.</summary>
    [Theory]
    [InlineData(5, false)]
    [InlineData(6, true)]
    public void CastNext_WithRalAndDarkRitual_BudgetsBothLostFlips(int life, bool mustCast)
    {
        int flips = 0;
        RunTriggerTable([Sweep(Deluge), Swamp, Ritual, Ral], 1, 7, (game, caster) =>
        {
            var player = caster.Player;
            player.Hand.Add(3);
            player.Resolve(4);
            caster.Life = life;
            var first = AddCreature(game.Seats[0], Body(5, 3));
            var second = AddCreature(game.Seats[1], Body(5, 3));
            Action assertUnspent = CaptureResources(caster);

            player.Policy.CastNext();

            if (mustCast)
            {
                AssertSwept(caster, first, second, 1);
                Assert.DoesNotContain(3, player.Hand);
                Assert.Equal(2, player.SpellsCastThisTurn);
                Assert.Equal(2, flips);
            }
            else
            {
                AssertHeld(caster, first, second, assertUnspent);
                Assert.Equal(0, flips);
            }
        }, coinFlip: () => LoseFlip(ref flips));
    }

    /// <summary>Reserves one life for Tinybones per discard batch, regardless of the number discarded.</summary>
    [Theory]
    [InlineData(2, 0)]
    [InlineData(3, 1)]
    [InlineData(4, 2)]
    [InlineData(5, 3)]
    public void CastNext_WithRivalTinybones_AccountsForOneDamagePerDiscardBatch(int life, int amount)
    {
        GoldfishCard tinybones = Profile(Card("Tinybones, Pocket Nuisance", "Legendary Creature",
            "When Tinybones enters, each opponent discards a card.\n"
            + "Whenever a player discards one or more cards, Tinybones deals 1 damage to each opponent.", "{B}")).Library[0] with
        {
            Power = 1,
            Toughness = 1,
        };
        RunSpell(Sweep(Dreams), 5, (game, caster) =>
        {
            Assert.Contains(tinybones.Effects, effect => effect.Trigger == Trigger.DiscardBatch);
            AddCreature(game.Seats[0], tinybones);
            caster.Life = life;
            var first = AddCreature(game.Seats[0], Body(5, 1));
            var second = AddCreature(game.Seats[1], Body(5, 1));
            Action assertUnspent = CaptureResources(caster);

            caster.Player.Policy.CastNext();

            if (amount == 0)
            {
                AssertHeld(caster, first, second, assertUnspent);
            }
            else
            {
                AssertSwept(caster, first, second, 1);
                Assert.Equal(5 - amount, caster.Player.Hand.Count);
                Assert.Equal(1 + amount, caster.Player.Graveyard.Count);
            }
        }, tinybones);
    }

    /// <summary>Leaves life for each parsed form of the caster's spell-triggered self-drain.</summary>
    [Theory]
    [InlineData("a spell", Trigger.SpellCast)]
    [InlineData("an instant or sorcery spell", Trigger.InstantOrSorceryCast)]
    [InlineData("a noncreature spell", Trigger.NoncreatureCast)]
    public void CastNext_WithOwnSpellLifeLoss_CastsSmallerDeluge(string condition, Trigger trigger)
    {
        GoldfishCard listener = Profile(Card("Self-drain fixture", "Enchantment",
            $"Whenever you cast {condition}, you lose 1 life.", "{B}")).Library[0];
        Assert.Contains(listener.Effects, effect => effect.Trigger == trigger
            && effect.Kind == EffectKind.LifeLoss && effect.Amount == 1);
        RunTable([Sweep(Deluge), Swamp, Swamp, Swamp, listener], 3, (game, caster) =>
        {
            caster.Player.Resolve(5);
            caster.Life = 5;
            var first = AddCreature(game.Seats[0], Body(5, 3));
            var second = AddCreature(game.Seats[1], Body(5, 3));

            caster.Player.Policy.CastNext();

            AssertSwept(caster, first, second, 1);
        });
    }

    private static readonly GoldfishApproximation HalfChanceDrain = new(2, null, 0, .5m, null, null);

    private static readonly GoldfishCard ApproximateListener = OpponentCastDrain(
        new Effect(EffectKind.TargetOpponentLifeLoss, Trigger.OpponentCastsSpell, 2)
        {
            Approximation = HalfChanceDrain,
        });

    /// <summary>Uses a safe Deluge amount for every seed when the rival's drain may hit for two life.</summary>
    [Fact]
    public void CastNext_WithChanceBasedRivalDrain_UsesWorstCaseAmountAcrossSeeds()
    {
        for (int seed = 1; seed <= 32; seed++)
        {
            RunTriggerTable([Sweep(Deluge), Swamp, Swamp, Swamp], 3, seed, (game, caster) =>
            {
                ResolveRivalListener(game);
                caster.Life = 5;
                var first = AddCreature(game.Seats[0], Body(5, 2));
                var second = AddCreature(game.Seats[1], Body(5, 2));
                var larger = AddCreature(game.Seats[1], Body(5, 3));

                caster.Player.Policy.CastNext();

                Assert.True(caster.Life > 0, $"Caster died with seed {seed}.");
                Assert.Null(caster.Loss);
                Assert.DoesNotContain(1, caster.Player.Hand);
                Assert.True(first.Removed && second.Removed && !larger.Removed, $"Expected X=2 with seed {seed}.");
                Assert.Contains(caster.Life, new[] { 1d, 3d });
            }, ApproximateListener);
        }
    }

    /// <summary>Compares the rival's next approximation outcomes with and without a prior forecast.</summary>
    [Fact]
    public void CastLifeLoss_WithChanceBasedRivalDrain_LeavesApproximationStreamUnchanged()
    {
        int[] control = SampleDrainStream(forecast: false);
        int[] afterForecast = SampleDrainStream(forecast: true);

        Assert.Equal(control, afterForecast);
    }

    private static int[] SampleDrainStream(bool forecast)
    {
        int[] samples = new int[32];
        RunTriggerTable([Sweep(Deluge), Swamp, Swamp, Swamp], 3, 7, (game, caster) =>
        {
            var listener = ResolveRivalListener(game);
            if (forecast)
            {
                _ = TableChosenSweep.CastLifeLoss(caster.Player, Sweep(Deluge), earlierRituals: 0);
            }

            for (int index = 0; index < samples.Length; index++)
            {
                samples[index] = listener.ResolveAmount(HalfChanceDrain, source: null);
            }
        }, ApproximateListener);
        return samples;
    }

    /// <summary>Holds both spells when Dark Ritual would make Deluge Lotho's second-spell trigger.</summary>
    [Fact]
    public void CastNext_WithLothoAndDarkRitual_HoldsBothSpells()
    {
        RunTable([Sweep(Deluge), Swamp, Ritual, LothoCard], 1, (game, caster) =>
        {
            var player = caster.Player;
            player.Hand.Add(3);
            player.Resolve(4);
            caster.Life = 5;
            var first = AddCreature(game.Seats[0], Body(5, 4));
            var second = AddCreature(game.Seats[1], Body(5, 4));
            Action assertUnspent = CaptureResources(caster);

            player.Policy.CastNext();

            AssertHeld(caster, first, second, assertUnspent);
        });
    }

    /// <summary>Uses full Deluge X when the rival controlling Kambal has already lost.</summary>
    [Fact]
    public void CastNext_WithEliminatedKambalController_CastsFullDeluge()
    {
        RunSpell(Sweep(Deluge), 0, (game, caster) =>
        {
            var eliminated = game.Seats[0];
            ResolveKambal(eliminated.Player);
            eliminated.Life = 0;
            eliminated.Loss = new(TableLossCause.Combat, null, 0);
            caster.Life = 5;
            var first = AddCreature(game.Seats[1], Body(5, 4));
            var second = AddCreature(game.Seats[3], Body(5, 4));

            caster.Player.Policy.CastNext();

            AssertSwept(caster, first, second, 1);
        }, ShippedCard(Kambal));
    }

    /// <summary>Reserves one life for a rival's listener that reacts to any spell the caster casts.</summary>
    [Fact]
    public void CastNext_WithRivalSpellCastDrain_CastsSmallerDeluge()
    {
        // The Oracle parser does not read this opponent-cast wording. Model its targeted drain directly.
        GoldfishCard listener = OpponentCastDrain(
            new Effect(EffectKind.TargetOpponentLifeLoss, Trigger.OpponentCastsSpell, 1));
        RunSpell(Sweep(Deluge), 0, (game, caster) =>
        {
            ResolveRivalListener(game);
            caster.Life = 5;
            var first = AddCreature(game.Seats[0], Body(5, 3));
            var second = AddCreature(game.Seats[1], Body(5, 3));

            caster.Player.Policy.CastNext();

            AssertSwept(caster, first, second, 1);
        }, listener);
    }

    private static GoldfishCard OpponentCastDrain(Effect effect) =>
        Profile(Card("Opponent-cast drain fixture", "Enchantment", "", "{B}")).Library[0] with
        {
            Effects = [effect],
        };

    private static GoldfishPlayer ResolveRivalListener(TableGame game)
    {
        GoldfishPlayer rival = game.Seats[0].Player;
        Assert.True(rival.Hand.Remove(1));
        rival.Resolve(1);
        return rival;
    }

    private static bool LoseFlip(ref int flips)
    {
        flips++;
        return false;
    }

    private static void AssertSwept(TableGame.Seat caster, GoldfishPlayer.Permanent first,
        GoldfishPlayer.Permanent second, int remainingLife)
    {
        Assert.Null(caster.Loss);
        Assert.Equal(remainingLife, caster.Life);
        Assert.DoesNotContain(1, caster.Player.Hand);
        Assert.True(first.Removed);
        Assert.True(second.Removed);
    }

    private static void AssertHeld(TableGame.Seat caster, GoldfishPlayer.Permanent first,
        GoldfishPlayer.Permanent second, Action assertUnspent)
    {
        Assert.Null(caster.Loss);
        assertUnspent();
        Assert.Equal(0, caster.Player.SpellsCastThisTurn);
        Assert.False(first.Removed);
        Assert.False(second.Removed);
    }

    private static void RunTriggerTable(GoldfishCard[] opening, int lands, int seed,
        Action<TableGame, TableGame.Seat> verify, GoldfishCard? rivalCard = null, Func<bool>? coinFlip = null)
    {
        GoldfishDeck[] decks = Create();
        decks[2] = Deck([Blank], opening);
        if (rivalCard is not null)
        {
            decks[0] = Deck([Blank], [rivalCard]);
        }

        var game = new TableGame(decks, seed, 0, [2, 0, 3, 1],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true, CoinFlip = coinFlip });
        bool verified = false;
        game.Run(default, caster =>
        {
            if (caster != game.Seats[2] || game.Turn != 1)
            {
                return;
            }

            PrepareMana(caster.Player, lands);
            verify(game, caster);
            verified = true;
        });
        Assert.True(verified);
    }
}
