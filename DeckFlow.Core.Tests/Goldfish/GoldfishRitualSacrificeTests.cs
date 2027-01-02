using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishRitualSacrificeTests
{
    private static readonly GoldfishCard Swamp = Land with
    {
        Name = "Swamp",
        LandMana = new Mana(ManaColor.Black, 1),
        LandTypes = ManaColor.Black,
    };

    private static readonly GoldfishCard Culling = Read("Culling the Weak", "Instant",
        "As an additional cost to cast this spell, sacrifice a creature.\nAdd {B}{B}{B}{B}.", "{B}", 1);

    private static readonly GoldfishCard Body = TableTestDecks.Creature("Victim", 1) with { Toughness = 1 };

    private static readonly GoldfishCard Oligarch = Read("Imperious Oligarch", "Creature — Human Cleric",
        "Vigilance\nAfterlife 1 (When this creature dies, create a 1/1 white and black Spirit creature token with flying.)",
        "{W}{B}", 2) with
    {
        Power = 2,
        Toughness = 1,
    };

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void CastNext_TwoCreatureCosts_RequiresTwoVictimsBeforeSpending(bool stack, bool spare)
    {
        Run(stack, [Body, Body], player =>
        {
            player.Resolve(4);
            if (spare)
            {
                player.Resolve(5);
            }

            player.Policy.CastNext();

            Assert.Equal(spare ? 2 : 0, player.SpellsCastThisTurn);
            Assert.Equal(spare, player.Board.Single(piece => piece.Id == 2).Tapped);
            if (spare)
            {
                Assert.DoesNotContain(player.Board, piece => piece.Creature);
                Assert.DoesNotContain(1, player.Hand);
                Assert.DoesNotContain(3, player.Hand);
            }
            else
            {
                Assert.Equal(new[] { 1, 3 }, player.Hand.ToArray());
                Assert.Contains(player.Board, piece => piece.Id == 4 && !piece.Removed);
                Assert.Empty(player.Graveyard);
            }
        });
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void CastNext_AfterlifeTokenFromPreviousSpell_CanPayNextCost(bool stack, bool limitInRivalDeck)
    {
        Run(stack, [Oligarch], player =>
        {
            player.Resolve(4);
            player.Policy.CastNext();

            Assert.Equal(2, player.SpellsCastThisTurn);
            Assert.Equal(2, Assert.Single(player.Board).Id);
            Assert.Single(player.Hand);
        }, limitInRivalDeck);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public void CastNext_DeathListener_RequiresCreatureToken(bool stack, bool creature)
    {
        string kind = creature ? "1/1 black Zombie creature" : "Treasure";
        var listener = Read("Death listener", "Enchantment",
            $"Whenever a creature you control dies, create a {kind} token.", "{B}", 1);
        Assert.Contains(listener.Effects, e => e.Trigger == Trigger.CreatureDies
            && e.Kind == (creature ? EffectKind.Tokens : EffectKind.Treasure));
        Run(stack, [Body, listener], player =>
        {
            player.Resolve(4);
            player.Resolve(5);
            player.Policy.CastNext();

            Assert.Equal(creature ? 2 : 0, player.SpellsCastThisTurn);
            Assert.Equal(creature, player.Board.Single(piece => piece.Id == 2).Tapped);
            Assert.Equal(creature, player.Hand.Count == 1);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CastNext_EmptyGraveyardRitual_UsesOtherRitualToFundCreature(bool stack)
    {
        var songs = Read("Songs of the Damned", "Instant", "Add {B} for each creature card in your graveyard.", "{B}", 1);
        var dark = Read("Dark Ritual", "Instant", "Add {B}{B}{B}.", "{B}", 1);
        var payoff = Read("Test Payoff", "Creature — Beast", "", "{3}{B}{R}", 5) with { Power = 5, Toughness = 5 };
        var mountain = Land with { Name = "Mountain", LandMana = new Mana(ManaColor.Red, 1), LandTypes = ManaColor.Red };
        Run(stack, [dark, payoff, Swamp, mountain], player =>
        {
            player.Hand.Remove(3);
            player.Hand.AddRange([4, 5]);
            player.EnterLand(6);
            player.EnterLand(7);

            Assert.Equal(GoldfishCastResult.Progress, player.Policy.CastNext());

            Assert.Equal(2, player.SpellsCastThisTurn);
            Assert.Equal(1, Assert.Single(player.Hand));
            Assert.Contains(player.Board, piece => piece.Card == payoff);
        }, tutor: songs);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CastNext_CullingWouldStrandTutor_UsesAlternativeRitual(bool stack)
    {
        var ritual = Read("Dark Ritual", "Instant", "Add {B}{B}{B}.", "{B}", 1);
        Run(stack, [Body, ritual], player =>
        {
            player.Resolve(4);
            player.Hand.Add(5);
            player.Policy.CastNext();

            Assert.Equal(2, player.SpellsCastThisTurn);
            Assert.Contains(3, player.Hand);
            Assert.DoesNotContain(5, player.Hand);
            Assert.DoesNotContain(player.Board, piece => piece.Creature);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PlanRituals_OnlyCreatureNeededForTutor_CombinesTwoOtherRituals(bool stack)
    {
        var dark = Read("Dark Ritual", "Instant", "Add {B}{B}{B}.", "{B}", 1);
        var cabal = Read("Cabal Ritual", "Instant", "Add {B}{B}{B}.\nThreshold — Add {B}{B}{B}{B}{B} instead if seven or more cards are in your graveyard.", "{1}{B}", 2);
        Run(stack, [Body, dark, cabal], player =>
        {
            player.Resolve(4);
            player.Hand.AddRange([5, 6]);
            var plan = player.Mana.PlanRituals(player.Card(1).CastingCost, tax: 2, excluded: 1);
            Assert.Equal(new[] { 5, 6 }, plan);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PlanRituals_UncertainDeathTokens_DoesNotRelyOnThem(bool stack)
    {
        var listener = Blank with
        {
            IsPermanent = true,
            Effects = [new Effect(EffectKind.Tokens, Trigger.CreatureDies, 1)
            {
                Approximation = new GoldfishApproximation(1, null, 0, .5m, null, null),
            }],
        };
        Run(stack, [Body, listener], player =>
        {
            player.Resolve(4);
            player.Resolve(5);
            Assert.Null(player.Mana.PlanRituals(player.Card(1).CastingCost, excluded: 1));
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PlanRituals_TwoPendingSacrifices_CannotPromiseSameTokenTwice(bool stack)
    {
        Run(stack, [Oligarch, GoldfishCounselCostTests.ReadIntent()], player =>
        {
            player.Resolve(4);
            player.Hand.Add(5);
            var plan = player.Mana.PlanRituals(new Cost { Generic = 4 }, pending: [1, 5]);
            Assert.Null(plan);
            Assert.False(player.Board.Single(piece => piece.Id == 2).Tapped);
            Assert.Empty(player.Graveyard);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CastNext_LocalAdditionalCost_ReservesCreatureBeforeChoosingRitual(bool stack)
    {
        const string name = "Lesson from the Abyss";
        string text = GoldfishCounselCostTests.ReadIntent().OracleText;
        var rules = GoldfishMerchantTests.LocalRules(System.Text.Json.JsonSerializer.Serialize(new
        {
            card = name,
            note = "Sacrifice and search.",
            spellMode = new
            {
                type = "sorcery",
                lines = text.Split('\n'),
                action = "searchToHand",
                additionalCost = "sacrificeCreature",
                policy = "lowestManaValue",
            },
        }));
        var (_, library) = GoldfishCardProfiler.ProfileCards([new DeckFlow.Core.Manabase.DeckCardEntry
        {
            Card = GoldfishCardProfilerTests.Card(name, "Sorcery", text, "{1}{B}", 2),
            Quantity = 1,
        }], rules);
        Run(stack, [Body], player =>
        {
            player.Resolve(4);
            Assert.True(player.MayCast(1));
            Assert.True(player.Card(1).SpellMode?.SacrificeCreature);
            player.Policy.CastNext();

            Assert.Equal(0, player.SpellsCastThisTurn);
            Assert.Equal(new[] { 1, 3 }, player.Hand.ToArray());
            Assert.False(player.Board.Single(piece => piece.Id == 2).Tapped);
        }, tutor: Assert.Single(library), rules: rules);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void PlanRituals_RequiredCreature_ExcludedFromBothCosts(bool stack, bool spare)
    {
        var required = Body with { Name = "Engine", ManaValue = 0 };
        var other = Body with { Name = "Spare", ManaValue = 3 };
        Run(stack, [required, Body, other], player =>
        {
            player.Resolve(4);
            player.Resolve(5);
            if (spare)
            {
                player.Resolve(6);
            }
            var protectedPiece = player.Board.Single(piece => piece.Id == 4);
            var combo = new GoldfishCombo([required.Name, player.Card(1).Name]);
            var attempt = new GoldfishCombos.Attempt(combo, combo.CardNames, null, 0);
            var line = new GoldfishCombos.PendingLine(new GoldfishCombos(player, [attempt]), attempt, [protectedPiece]);

            var plan = player.Mana.PlanRituals(new Cost { Generic = 2 }, pending: [1], line: line);

            if (spare)
            {
                Assert.Equal(3, Assert.Single(plan!));
            }
            else
            {
                Assert.Null(plan);
            }
            Assert.False(protectedPiece.Removed);
            Assert.False(player.Board.Single(piece => piece.Id == 2).Tapped);
            Assert.Empty(player.Graveyard);
        });
    }

    private static void Run(bool stack, GoldfishCard[] support, Action<GoldfishPlayer> verify, bool limitInRivalDeck = false,
        GoldfishCard? tutor = null, GoldfishCardRules? rules = null)
    {
        var decks = TableTestDecks.Create();
        if (limitInRivalDeck)
        {
            decks[0] = Deck([Blank], [Read("Eidolon of Rhetoric", "Enchantment Creature — Spirit",
                "Each player can't cast more than one spell each turn.", "{2}{W}", 3)]);
        }
        decks[2] = Deck([Blank], [tutor ?? GoldfishCounselCostTests.ReadIntent(), Swamp, Culling, .. support,
            .. Enumerable.Repeat(Body, 6)]) with
        {
            CardRules = rules ?? GoldfishCardRules.Default,
        };
        var game = new TableGame(decks, 7, 0, [2, 0, 3, 1],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true },
            stackPilot: stack ? new GoldfishStackPilot { UseCardModels = true } : null);
        bool verified = false;
        game.Run(default, seat =>
        {
            if (game.Turn != 1 || verified)
            {
                return;
            }
            var player = seat.Player;
            player.Hand.Clear();
            player.Hand.AddRange([1, 3]);
            player.EnterLand(2);
            verify(player);
            verified = true;
        });
        Assert.True(verified);
    }

    private static GoldfishCard Read(string name, string type, string oracle, string cost, int value) =>
        GoldfishCardProfilerTests.Profile(GoldfishCardProfilerTests.Card(name, type, oracle, cost, value))
            .Library.Single(card => card.Name == name);
}
