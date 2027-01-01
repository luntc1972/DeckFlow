using System.Text.Json;
using DeckFlow.Core.Goldfish;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishReanimationTests
{
    private const string Sorcery = "Reanimate";
    private const string Aura = "Animate Dead";
    private const string SpellText = "Put target creature card from a graveyard onto the battlefield under your control. You lose life equal to that card's mana value.";
    private const string AuraText = "Enchant creature card in a graveyard\nWhen this Aura enters, if it's on the battlefield, it loses \"enchant creature card in a graveyard\" and gains \"enchant creature put onto the battlefield with this Aura.\" Return enchanted creature card to the battlefield under your control and attach this Aura to it. When this Aura leaves the battlefield, that creature's controller sacrifices it.\nEnchanted creature gets -1/-0.";

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Cast_NoTargetCannotCast_UsesHighestManaValueInOwnGraveyard(bool stack, bool aura)
    {
        Run(Read(aura), stack, (owner, _) =>
        {
            var p = owner.Player;
            Assert.False(p.MayCast(1));
            Assert.False(p.Cast(1, free: true));
            Assert.Contains(1, p.Hand);
            Assert.Equal(0, p.SpellsCastThisTurn);
            p.DiscardCard(2);
            p.DiscardCard(3);
            Assert.True(p.MayCast(1));
            Assert.True(p.Cast(1, free: true));
            var returned = Assert.Single(p.Board, permanent => permanent.Creature);
            Assert.Equal(3, returned.Id);
            Assert.Equal(aura ? 4 : 5, returned.Power);
            Assert.Equal(aura ? 40 : 34, owner.Life);
            Assert.Contains(2, p.Graveyard);
            Assert.DoesNotContain(3, p.Graveyard);
            Assert.Equal(!aura, p.Graveyard.Contains(1));
            Assert.Equal(1, p.SpellsCastThisTurn);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_TargetLeavesAndReturnsDuringPriority_CannotRetargetOrSpendLife(bool aura)
    {
        bool moved = false;
        Run(Read(aura), true, (owner, pilot) =>
        {
            var p = owner.Player;
            p.DiscardCard(2);
            p.DiscardCard(3);
            Assert.False(p.Cast(1, free: true));
            Assert.True(moved);
            Assert.Equal(StackOutcome.AllTargetsIllegal, pilot!.RootOutcome);
            Assert.Empty(p.Board);
            Assert.Contains(2, p.Graveyard);
            Assert.Contains(3, p.Graveyard);
            Assert.Single(p.Graveyard, id => id == 1);
            Assert.Equal(40, owner.Life);
        }, priority: (p, _) =>
        {
            if (!moved && !p.Hand.Contains(1))
            {
                moved = true;
                Assert.True(p.TakeFromGraveyard(3));
                p.RecordGraveyardCard(3);
            }
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_SpellCountered_DoesNotReturnCardOrLoseLife(bool aura)
    {
        Run(Read(aura), true, (owner, pilot) =>
        {
            owner.Game.Seats[1].Player.Mana.Float(new Mana(ManaColor.Blue, 1));
            owner.Player.DiscardCard(3);
            var p = owner.Player;
            var cost = p.CostToPay(1, out int tax);
            p.Mana.Float(new Mana(ManaColor.Black, 1));
            Assert.Equal(!aura, p.Mana.Pay(cost, tax, spend: false));
            if (aura)
            {
                p.Mana.Float(new Mana(ManaColor.Colorless, 1));
            }
            Assert.True(p.Mana.PayForSpell(p.Card(1), null, cost, tax));
            Assert.False(p.Cast(1));
            Assert.False(p.Mana.Pay(cost, tax, spend: false));
            Assert.Equal(StackOutcome.Countered, pilot!.RootOutcome);
            Assert.Empty(owner.Player.Board);
            Assert.Contains(3, owner.Player.Graveyard);
            Assert.Contains(1, owner.Player.Graveyard);
            Assert.Equal(40, owner.Life);
        }, counter: true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_AuraOrGraveyardObjectRemovedAfterEntry_ReturnTriggerDoesNothing(bool removeAura)
    {
        bool seen = false;
        Run(Read(true), true, (owner, pilot) =>
        {
            var p = owner.Player;
            p.DiscardCard(3);
            Assert.True(p.Cast(1, free: true));
            Assert.True(seen);
            Assert.Empty(p.Board);
            Assert.Contains(1, p.Graveyard);
            Assert.Contains(3, p.Graveyard);
            Assert.Equal(40, owner.Life);
        }, priority: (player, pilot) =>
        {
            if (!seen && player.Board.SingleOrDefault(piece => piece.Id == 1) is { } aura)
            {
                seen = true;
                Assert.True(pilot.Depth > 0);
                Assert.Contains(3, player.Graveyard);
                if (removeAura)
                {
                    player.Remove(aura);
                }
                else
                {
                    Assert.True(player.TakeFromGraveyard(3));
                    player.RecordGraveyardCard(3);
                }
            }
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Remove_AuraLeaves_OnlyTheOriginalCreatureIsSacrificed(bool stack)
    {
        bool waiting = false;
        bool sawTrigger = false;
        Run(Read(true), stack, (owner, pilot) =>
        {
            var p = owner.Player;
            p.DiscardCard(3);
            Assert.True(p.Cast(1, free: true));
            var aura = p.Board.Single(piece => piece.Id == 1);
            var creature = p.Board.Single(piece => piece.Id == 3);
            Assert.Equal(4, creature.Power);
            waiting = true;
            if (pilot is null)
            {
                p.Remove(aura);
            }
            else
            {
                pilot.AdvanceTurnAction(() => p.Remove(aura));
            }
            Assert.Equal(stack, sawTrigger);
            Assert.Empty(p.Board);
            Assert.Contains(1, p.Graveyard);
            Assert.Contains(3, p.Graveyard);
        }, priority: (p, pilot) =>
        {
            if (waiting && !sawTrigger && pilot.Depth > 0)
            {
                sawTrigger = true;
                Assert.Equal(5, Assert.Single(p.Board).Power);
            }
        });
    }

    [Fact]
    public void Remove_HostLeavesAndReturnsDuringPriority_SacrificeDoesNotFollowIt()
    {
        bool waiting = false;
        bool replaced = false;
        Run(Read(true), true, (owner, pilot) =>
        {
            var p = owner.Player;
            p.DiscardCard(3);
            Assert.True(p.Cast(1, free: true));
            var aura = p.Board.Single(piece => piece.Id == 1);
            var original = p.Board.Single(piece => piece.Id == 3);
            waiting = true;
            pilot!.AdvanceTurnAction(() => p.Remove(aura));
            Assert.True(replaced);
            Assert.NotSame(original, Assert.Single(p.Board));
            Assert.Equal(5, p.Board[0].Power);
        }, priority: (p, pilot) =>
        {
            if (waiting && !replaced && pilot.Depth > 0)
            {
                replaced = true;
                p.ReturnToHand(Assert.Single(p.Board));
                Assert.True(p.Hand.Remove(3));
                p.Resolve(3);
            }
        });
    }

    [Fact]
    public void Leave_HostPhasesAndThenLeaves_AttachmentReturnsThenFallsOff()
    {
        Run(Read(true), false, (owner, _) =>
        {
            var p = owner.Player;
            p.DiscardCard(3);
            Assert.True(p.Cast(1, free: true));
            var host = p.Board.Single(piece => piece.Creature);
            p.PhaseOut(host);
            Assert.Empty(p.Board);
            Assert.Empty(p.Graveyard);
            p.PhaseIn();
            Assert.Equal(2, p.Board.Count);
            Assert.Equal(4, host.Power);
            p.ReturnToHand(host);
            Assert.Empty(p.Board);
            Assert.Contains(3, p.Hand);
            Assert.Contains(1, p.Graveyard);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_AlternateRuleInSolo_TracksGraveyardWithoutOtherModels(bool aura)
    {
        const string name = "Borrowed Life";
        var rules = Rules(name, aura, aura ? AuraText : SpellText);
        var deck = Pack(Read(aura, rules, name), rules);
        var game = new GoldfishGame(deck, null, 1, 0, new GoldfishStatistics(),
            new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true });
        var p = game.Player!;
        p.Open();
        Assert.False(p.MayCast(1));
        p.DiscardCard(3);
        Assert.True(p.Cast(1, free: true));
        Assert.Equal(aura ? 4 : 5, Assert.Single(p.Board, piece => piece.Creature).Power);
        Assert.Equal(aura ? 40 : 34, game.Life);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Resolve_DisabledOrStale_DoesNotReanimate(bool aura)
    {
        string name = aura ? Aura : Sorcery;
        var disabled = LocalRules(JsonSerializer.Serialize(new { card = name, enabled = false }));
        foreach (var card in new[] { Read(aura, disabled), Read(aura, suffix: " Draw a card."), Read(aura, type: "Instant") })
        {
            Run(card, false, (owner, _) =>
            {
                owner.Player.DiscardCard(3);
                owner.Player.Resolve(1);
                Assert.DoesNotContain(owner.Player.Board, piece => piece.Id == 3);
                Assert.Equal(40, owner.Life);
            }, rules: card.Name == name && card.OracleText == (aura ? AuraText : SpellText) && card.Types != CardType.Instant
                ? disabled : GoldfishCardRules.Default);
        }
    }

    [Fact]
    public void Load_LocallyInventedTextOrChangedEffect_RejectsDefinition()
    {
        Assert.Throws<InvalidDataException>(() => Rules("Unknown", true, AuraText.Replace("-1/-0", "-2/-0")));
        Assert.Throws<InvalidDataException>(() => Rules("Unknown", false, SpellText.Replace("lose", "gain")));
        Assert.Throws<InvalidDataException>(() => Rules("Unknown", true, AuraText, 2));
        Assert.Throws<InvalidDataException>(() => Rules("Unknown", true, SpellText));
    }

    [Theory]
    [InlineData(false, "bounce", false)]
    [InlineData(true, "bounce", false)]
    [InlineData(false, "bounce", true)]
    [InlineData(true, "bounce", true)]
    [InlineData(false, "exile", false)]
    [InlineData(true, "exile", false)]
    [InlineData(false, "exile", true)]
    [InlineData(true, "exile", true)]
    [InlineData(false, "destroy", false)]
    [InlineData(true, "destroy", false)]
    [InlineData(false, "destroy", true)]
    [InlineData(true, "destroy", true)]
    [InlineData(false, "playerBounce", false)]
    [InlineData(true, "playerBounce", false)]
    [InlineData(false, "playerBounce", true)]
    [InlineData(true, "playerBounce", true)]
    public void Sweep_AuraAndHostLeaveTogether_MoveOnceAndCountOneDeath(bool stack, string move, bool phased)
    {
        Run(Read(true), stack, (owner, pilot) =>
        {
            var p = owner.Player;
            p.DiscardCard(3);
            Assert.True(p.Cast(1, free: true));
            if (phased)
            {
                p.PhaseOut(p.Board.Single(piece => piece.Creature));
                p.PhaseIn();
            }
            Assert.True(p.Hand.Remove(4));
            p.Resolve(4);
            void Move()
            {
                var opponent = owner.Game.Seats[1];
                if (move == "bounce")
                {
                    opponent.ReturnOpposingNonlands();
                }
                else if (move == "playerBounce")
                {
                    new TableRemoval.Target(owner, null, new(TableRemoval.Kind.PlayerBounce), opponent).Resolve();
                }
                else
                {
                    opponent.Sweep(new(TableRemoval.Kind.Sweep, TableRemoval.Victims.Nonland, Exile: move == "exile"));
                }
            }

            if (pilot is null)
            {
                Move();
            }
            else
            {
                pilot.AdvanceTurnAction(Move);
            }
            Assert.Empty(p.Board);
            Assert.Equal(move == "destroy" ? 41 : 40, owner.Life);
            foreach (int id in new[] { 1, 3 })
            {
                Assert.Equal(move is "bounce" or "playerBounce" ? 1 : 0, p.Hand.Count(card => card == id));
                Assert.Equal(move == "destroy" ? 1 : 0, p.Graveyard.Count(card => card == id));
            }
        }, observeDeaths: true);
    }

    private static GoldfishCardRules Rules(string name, bool aura, string text, int reduction = 1)
    {
        object reanimation = aura
            ? new
            {
                type = "aura",
                lines = text.Split('\n'),
                when = "selfEnters",
                target = "creatureCard",
                from = "anyGraveyard",
                policy = "ownHighestManaValue",
                attach = true,
                reducePower = reduction,
                onLeave = "sacrifice",
            }
            : new
            {
                type = "sorcery",
                lines = text.Split('\n'),
                when = "resolve",
                target = "creatureCard",
                from = "anyGraveyard",
                policy = "ownHighestManaValue",
                loseLife = "manaValue",
            };
        return LocalRules(JsonSerializer.Serialize(new { card = name, note = "Graveyard spell.", reanimation }));
    }

    internal static GoldfishCard Read(bool aura, GoldfishCardRules? rules = null, string? name = null, string suffix = "", string? type = null)
    {
        var card = Card(name ?? (aura ? Aura : Sorcery), type ?? (aura ? "Enchantment — Aura" : "Sorcery"),
            (aura ? AuraText : SpellText) + suffix, aura ? "{1}{B}" : "{B}", aura ? 2 : 1);
        return Assert.Single(GoldfishCardProfiler.ProfileCards([new DeckCardEntry { Card = card, Quantity = 1 }],
            rules ?? GoldfishCardRules.Default).Item2);
    }

    private static GoldfishDeck Pack(GoldfishCard card, GoldfishCardRules? rules = null) =>
        Deck([Blank], [card, TableTestDecks.Creature("Small", 2) with { ManaValue = 3 },
            TableTestDecks.Creature("Large", 5) with { ManaValue = 6 }]) with
        { CardRules = rules ?? GoldfishCardRules.Default };

    private static void Run(GoldfishCard card, bool stack, Action<TableGame.Seat, GoldfishStackPilot?> check,
        Action<GoldfishPlayer, GoldfishStackPilot>? priority = null, bool counter = false, GoldfishCardRules? rules = null, bool observeDeaths = false)
    {
        var answer = TableAnswerTestDecks.Interaction("Counter target spell.");
        GoldfishStackPilot? pilot = null;
        GoldfishPlayer? current = null;
        if (stack)
        {
            GoldfishStackPilot capture = null!;
            StackAnswer[] answers = counter ? [new StackAnswer(1, 1, 1)] : [];
            capture = new GoldfishStackPilot(answers)
            {
                UseCardModels = true,
                BeforePriority = _ =>
                {
                    if (current is not null)
                    {
                        priority?.Invoke(current, capture);
                    }
                },
            };
            pilot = capture;
        }
        var deck = Pack(card, rules);
        if (observeDeaths)
        {
            var cards = deck.Library.ToArray();
            cards[3] = Blank with
            {
                IsPermanent = true,
                Types = CardType.Artifact,
                Effects = [new Effect(EffectKind.LifeGain, Trigger.CreatureDies, 1)],
            };
            deck = new GoldfishDeck(deck.Commanders, cards, []) { CardRules = deck.CardRules };
        }
        var game = new TableGame([deck, Deck([Blank], [answer]), Deck([Blank], []), Deck([Blank], [])],
            7, 0, [0, 1, 2, 3], new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        bool ran = false;
        game.Run(default, owner =>
        {
            if (game.Turn == 1)
            {
                current = owner.Player;
                check(owner, pilot);
                current = null;
                ran = true;
            }
        });
        Assert.True(ran);
    }
}
