using DeckFlow.Core.Goldfish;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishSubtypeSweepTests
{
    private const string Name = "Crux of Fate";
    private const string Text = "Choose one —\n• Destroy all Dragon creatures.\n• Destroy all non-Dragon creatures.";
    private const string Clone = "Split the pack";

    [Fact]
    public void IsCreatureType_ReplacingOracleText_RechecksChangeling()
    {
        var original = Body(2, false);
        var changed = original with { OracleText = "Flying\nChangeling (This card is every creature type.)" };
        var restored = changed with { OracleText = "Flying" };
        Assert.False(original.IsCreatureType("Dragon"));
        Assert.True(changed.IsCreatureType("Dragon"));
        Assert.False(restored.IsCreatureType("Dragon"));
    }

    [Fact]
    public void FromDeck_BoundSweep_IsReadAndReportedAsSupported()
    {
        var spell = Read();
        Assert.Equal(GoldfishCardStatus.Full, spell.ReadingStatus);
        Assert.True(spell.IsSweeper);
        var deck = Deck([Blank], [spell]);
        var role = Assert.Single(TableDeckExplanation.FromDeck(deck).InteractionCards);
        Assert.True(role.Supported);
        Assert.Equal("board clear", role.Role);

        var decks = Create();
        decks[0] = deck;
        var seat = TableSimulator.Run(decks, new TableOptions { Games = 100, Seed = 7 }).Seats[0];
        Assert.DoesNotContain(Name, seat.UnmodelledCards);
    }

    [Fact]
    public void Bind_DisabledStaleOrUnregistered_DoesNotGainEitherMode()
    {
        var disabled = LocalRules("""{"card":"Crux of Fate","enabled":false}""");
        foreach (var card in new[]
        {
            Read(rules: disabled), Read(name: Clone), Read(text: Text.Replace("non-Dragon", "non-Elf")),
            Read(text: Text + " Draw a card."), Read(text: Text + " (Draw a card.)"),
        })
        {
            Assert.False(card.TableInteraction.IsSupported);
            Assert.False(card.IsSweeper);
        }
    }

    [Fact]
    public void Bind_InvalidOrMismatchedSubtype_RejectsLocalRule()
    {
        Assert.Throws<InvalidDataException>(() => LocalRules(
            """{"card":"Alias","note":"Split.","subtypeSweep":{"subtype":"two words","effect":"destroy"}}"""));
        Assert.Throws<InvalidDataException>(() => LocalRules(
            """{"card":"Alias","note":"Split.","subtypeSweep":{"subtype":"Wolf","effect":"exile"}}"""));
        Assert.Throws<InvalidDataException>(() => Read(name: Clone, rules: Alias()));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public void CastNext_ProfiledSweep_SelectsOnlyWorthwhileGroup(bool stack, bool dragons)
    {
        Run(Read(), stack, (game, caster) =>
        {
            var rival = game.Seats[1];
            var victim = AddCreature(rival, Body(6, dragons));
            var other = AddCreature(rival, Body(3, !dragons));
            var own = AddCreature(caster, Body(4, !dragons));
            var changeling = AddCreature(rival, Body(1, false) with { OracleText = "Changeling" });
            var protectedOne = AddCreature(rival, Body(1, dragons));
            protectedOne.TemporaryIndestructible = true;
            var printed = AddCreature(rival, Body(1, dragons) with
            {
                Effects = [new Effect(EffectKind.CombatIndestructible, Trigger.Resolution, 1)],
            });

            Assert.Equal(GoldfishCastResult.Progress, caster.Player.Policy.CastNext());

            Assert.True(victim.Removed);
            Assert.False(other.Removed);
            Assert.False(own.Removed);
            Assert.Equal(dragons, changeling.Removed);
            Assert.False(protectedOne.Removed);
            Assert.False(printed.Removed);
            Assert.Equal(1, caster.SweepersCast);
            Assert.Equal(0, caster.Player.Mana.Available);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_DelayedCopy_RetainsSelectedNonmatchingMode(bool stack)
    {
        var copy = Profile(Card("Galvanic Iteration", "Instant",
            "When you next cast an instant or sorcery spell this turn, copy that spell. You may choose new targets for the copy.",
            "{U}{R}", 2)).Library[0];
        Run(Read(), stack, (game, caster) =>
        {
            var rival = game.Seats[1];
            var survivor = AddCreature(rival, Body(2, true));
            var victim = AddCreature(rival, Body(8, false));
            Assert.True(caster.Player.Cast(2, free: true));
            Assert.True(caster.Player.Cast(1, free: true));

            Assert.True(victim.Removed);
            Assert.False(survivor.Removed);
            Assert.Equal(2, caster.SweepersCast);
        }, partner: copy);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CheckCombo_EmptyOpposingBoard_SparesFriendlyDragonAndCastsNextPiece(bool stack)
    {
        var next = Body(1, true) with { Name = "Last piece" };
        Run(Read(), stack, (game, caster) =>
        {
            var own = AddCreature(caster, Body(3, true));
            caster.Player.Policy.CheckCombo();

            Assert.Equal(1, caster.SweepersCast);
            Assert.False(own.Removed);
            Assert.Contains(caster.Player.Board, piece => piece.Card == next && !piece.Removed);
            Assert.Same(caster, game.Winner);
        }, partner: next, combo: new GoldfishCombo([Name, next.Name]));
    }

    [Theory]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    [InlineData(false, 0)]
    [InlineData(true, 0)]
    public void CheckCombo_RequiredDragon_ChoosesSafeModeEvenWhenItScoresLowerOrTies(bool stack, int power)
    {
        var dragon = Body(power, true) with { Name = "Required dragon" };
        Run(Read(), stack, (game, caster) =>
        {
            var own = new GoldfishPlayer.Permanent(dragon, 2, 0, false, false, power);
            caster.Player.Hand.Remove(2);
            caster.Player.Board.Add(own);
            if (power > 0)
            {
                AddCreature(game.Seats[1], Body(5, true));
            }

            caster.Player.Policy.CheckCombo();

            Assert.False(own.Removed);
            Assert.Equal(1, caster.SweepersCast);
            Assert.Same(caster, game.Winner);
        }, partner: dragon, combo: new GoldfishCombo([dragon.Name, Name]));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CheckCombo_SubtypeSweep_AnnouncesAndResolvesOneMode(bool stack)
    {
        Run(Read(), stack, (game, caster) =>
        {
            var rival = game.Seats[1];
            var victim = AddCreature(rival, Body(7, false));
            var survivor = AddCreature(rival, Body(2, true));

            caster.Player.Policy.CheckCombo();

            Assert.True(victim.Removed);
            Assert.False(survivor.Removed);
            Assert.Equal(1, caster.SweepersCast);
            Assert.Same(caster, game.Winner);
        }, combo: new GoldfishCombo([Name]));
    }

    [Fact]
    public void Cast_RespondingToAlias_RechecksVictimsButDoesNotSwitchMode()
    {
        var rules = Alias();
        var spell = Read(Clone, Text.Replace("Dragon", "Wolf"), rules);
        TableGame.Seat? defender = null;
        GoldfishPlayer.Permanent? guard = null;
        GoldfishPlayer.Permanent? late = null;
        GoldfishPlayer.Permanent? threat = null;
        Run(spell, true, (game, caster) =>
        {
            defender = game.Seats[1];
            guard = AddCreature(defender, Body(8, false) with { CreatureSubtypes = ["Wolf"] });
            Assert.True(caster.Player.Cast(1, free: true));

            Assert.False(guard.Removed);
            Assert.True(Assert.IsType<GoldfishPlayer.Permanent>(late).Removed);
            Assert.False(Assert.IsType<GoldfishPlayer.Permanent>(threat).Removed);
        }, rules: rules, priority: () =>
        {
            if (defender is not null && guard is not null && late is null)
            {
                guard.TemporaryIndestructible = true;
                late = AddCreature(defender, Body(1, false) with { AllCreatureTypes = true });
                threat = AddCreature(defender, Body(15, false));
            }
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CastNext_BracketPressure_AssumesGenericRivalsAreOutsideTheNamedType(bool blueFixture)
    {
        var sweep = Read(cost: blueFixture ? "{3}{U}{U}" : "{3}{B}{B}");
        var game = new GoldfishGame(Deck([Blank], [sweep, Land, .. Lands(blueFixture ? ManaColor.Blue : ManaColor.Black)]), PodProfile.ForBracket(3),
            7, 0, null, new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true });
        var player = game.Player!;
        player.Open();
        game.Rivals[0].Pressure = 100;
        Prepare(player);
        var own = new GoldfishPlayer.Permanent(Body(3, true), -1, 0, false, false, 3);
        player.Board.Add(own);
        player.Board.Add(new GoldfishPlayer.Permanent(Body(2, true), -1, 0, false, false, 2));

        Assert.Equal(GoldfishCastResult.Progress, player.Policy.CastNext());
        Assert.True(game.Rivals[0].Pressure < 100);
        Assert.False(own.Removed);
    }

    private static GoldfishCardRules Alias() => LocalRules(
        """{"card":"Split the pack","note":"Choose one.","subtypeSweep":{"effect":"destroy","subtype":"Wolf"}}""");

    private static GoldfishCard Read(string name = Name, string text = Text, GoldfishCardRules? rules = null,
        string cost = "{3}{B}{B}")
    {
        var card = Card(name, "Sorcery", text, cost, 5);
        var (_, cards) = GoldfishCardProfiler.ProfileCards([new DeckCardEntry { Card = card, Quantity = 1 }],
            rules ?? GoldfishCardRules.Default);
        return Assert.Single(cards);
    }

    private static GoldfishCard Body(int power, bool dragon) =>
        TableTestDecks.Creature("Creature", power) with { Toughness = 4, CreatureSubtypes = dragon ? ["Dragon"] : [] };

    private static void Run(GoldfishCard spell, bool stack, Action<TableGame, TableGame.Seat> verify,
        GoldfishCard? partner = null, GoldfishCardRules? rules = null, Action? priority = null,
        GoldfishCombo? combo = null)
    {
        var decks = Create();
        decks[0] = Deck([Blank], [spell, partner ?? Land, .. Lands(ManaColor.Black)],
            combo is null ? [] : [combo]) with
        {
            CardRules = rules ?? GoldfishCardRules.Default,
        };
        GoldfishStackPilot? pilot = null;
        pilot = stack ? new GoldfishStackPilot
        {
            UseCardModels = true,
            BeforePriority = _ =>
            {
                if (pilot!.Depth > 0)
                {
                    priority?.Invoke();
                }
            },
        } : null;
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3], new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true },
            stackPilot: pilot);
        bool ran = false;
        game.Run(default, caster =>
        {
            if (game.Turn == 1)
            {
                Prepare(caster.Player);
                if (partner is not null)
                {
                    caster.Player.Hand.Add(2);
                }
                verify(game, caster);
                ran = true;
            }
        });
        Assert.True(ran);
    }

    private static IEnumerable<GoldfishCard> Lands(ManaColor color) =>
        Enumerable.Repeat(Land with { LandMana = new Mana(color, 1), LandTypes = color }, 5);

    private static void Prepare(GoldfishPlayer player)
    {
        player.Hand.Clear();
        player.Hand.Add(1);
        for (int i = 3; i <= 7; i++)
        {
            player.EnterLand(i);
        }
    }
}
