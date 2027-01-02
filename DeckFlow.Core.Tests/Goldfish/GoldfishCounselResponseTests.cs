using DeckFlow.Core.Goldfish;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableAnswerTestDecks;
using Permanent = DeckFlow.Core.Goldfish.GoldfishPlayer.Permanent;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Decisions at announcement, responses before resolution and the affected objects at resolution.</summary>
public sealed class GoldfishCounselResponseTests
{
    private const string Gift = "Gift a card";
    private const string Reminder = " (You may promise an opponent a gift as you cast this spell. If you do, they draw a card before its other effects.)";
    private const string Shield = "You and permanents you control gain hexproof until end of turn. If the gift was promised, permanents you control also gain indestructible until end of turn.";
    private const string Lock = "Your opponents can't cast spells this turn.";
    private const string Discard = "Target player discards two cards. That player may copy this spell and may choose a new target for that copy.";
    private const string Truce = "Dawn's Truce";
    private const string Chain = "Chain of Smog";

    internal static GoldfishCard GiftSpell() => Read(Truce, Gift + Reminder + "\n" + Shield);

    private static GoldfishCard Read(string name, string text, GoldfishCardRules? rules = null)
    {
        var source = Card(name, text.StartsWith("Target player") ? "Sorcery" : "Instant", text, "{1}{W}", 2);
        var (_, cards) = GoldfishCardProfiler.ProfileCards([new DeckCardEntry { Card = source, Quantity = 1 }],
            rules ?? GoldfishCardRules.Default);
        return Assert.Single(cards);
    }

    private static GoldfishCardRules GiftRules(string name, string promise) => LocalRules($$"""
        {
          "card": "{{name}}",
          "note": "Gift a card and protect the team.",
          "spellResponse": {
            "effect": "protectPlayerAndPermanents",
            "gift": "card",
            "promise": "{{promise}}",
            "duration": "untilEndOfTurn",
            "line": "{{Shield}}"
          }
        }
        """);

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public void Cast_PromiseIsOptional_GiftAndProtectionApplyOnlyOnResolution(bool stack, bool promise)
    {
        var rules = promise ? GoldfishCardRules.Default : GiftRules("Offer", "decline");
        var spell = promise ? GiftSpell() : Read("Offer", Gift + "\n" + Shield, rules);
        Assert.Equal(GoldfishCardStatus.Full, spell.ReadingStatus);
        bool pending = false;
        Run(spell, stack, (game, owner) =>
        {
            var rival = game.Seats[1];
            rival.Player.Board.Add(new Permanent(Interaction("You have hexproof.", "Enchantment"), -1, 0, false, false, 0));
            var recipient = Guard(owner);
            int before = rival.Player.Hand.Count;
            Assert.True(owner.Player.Cast(1, free: true));
            Assert.Equal(stack, pending);
            Assert.Equal(before + (promise ? 1 : 0), rival.Player.Hand.Count);
            Assert.True(owner.Player.HasPlayerHexproof);
            Assert.True(TableProtection.IsActive(owner.Player, recipient));
            Assert.Equal(promise, TableProtection.IsIndestructible(owner.Player, recipient));
            var later = Guard(owner);
            Assert.False(TableProtection.IsActive(owner.Player, later));
            Assert.False(TableProtection.IsIndestructible(owner.Player, later));
            owner.Player.EndTurnState();
            Assert.False(owner.Player.HasPlayerHexproof);
            Assert.False(TableProtection.IsActive(owner.Player, recipient));
            Assert.False(TableProtection.IsIndestructible(owner.Player, recipient));
        }, rules, priority: game =>
        {
            pending = true;
            Assert.False(game.Seats[0].Player.HasPlayerHexproof);
            Assert.False(TableProtection.IsActive(game.Seats[0].Player, game.Seats[0].Player.Board.Single()));
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_MixedGrants_DecliningSecondGiftPreservesIndestructible(bool stack)
    {
        var rules = GiftRules("Offer", "decline");
        var second = Read("Offer", Gift + "\n" + Shield, rules);
        Run(GiftSpell(), stack, (game, owner) =>
        {
            var earlier = Guard(owner);
            int hand = game.Seats[1].Player.Hand.Count;
            Assert.True(owner.Player.Cast(1, free: true));
            var later = Guard(owner);
            Assert.True(owner.Player.Cast(2, free: true));
            Assert.True(TableProtection.IsIndestructible(owner.Player, earlier));
            Assert.True(TableProtection.IsActive(owner.Player, later));
            Assert.False(TableProtection.IsIndestructible(owner.Player, later));
            Assert.Equal(hand + 1, game.Seats[1].Player.Hand.Count);
        }, rules, partner: second);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_CopiedGift_CopiesPromiseWithoutCastingAgain(bool stack)
    {
        var next = Read("Galvanic Iteration",
            "When you next cast an instant or sorcery spell this turn, copy that spell. You may choose new targets for the copy.");
        Run(GiftSpell(), stack, (game, owner) =>
        {
            var body = Guard(owner);
            int hand = game.Seats[1].Player.Hand.Count;
            Assert.True(owner.Player.Cast(2, free: true));
            Assert.True(owner.Player.Cast(1, free: true));
            Assert.True(TableProtection.IsIndestructible(owner.Player, body));
            Assert.Equal(hand + 2, game.Seats[1].Player.Hand.Count);
            Assert.Equal(2, owner.Player.SpellsCastThisTurn);
        }, partner: next);
    }

    [Fact]
    public void RivalTurn_TruceStopsRemovalAndExpiresBeforeNextTurn()
    {
        var rolls = new Queue<double>([.99, .99, 0, 0]);
        var script = new GoldfishScript
        {
            KeepDeckOrder = true,
            KeepOpeningHand = true,
            PlayerSeat = 0,
            RivalWinTurn = PodRules.TurnLimit + 1,
            RivalAnswers = [[GoldfishRival.Answer.Removal], [], []],
            RivalRoll = _ => rolls.Dequeue(),
            CombatRoll = () => .99,
        };
        var game = new GoldfishGame(Deck([Body("Creature", 1, 0)], [GiftSpell()]),
            PodProfile.ForBracket(3), 1, 0, null, script);
        var player = game.Player!;
        player.Resolve(0);
        player.Hand.Clear();
        player.Hand.Add(1);
        player.Mana.Float(new Mana(ManaColor.White, 2));

        game.RivalTurn(0);

        Assert.Empty(player.Hand);
        var surviving = Assert.Single(player.Board);
        Assert.False(player.HasPlayerHexproof);
        Assert.False(surviving.TemporaryHexproof);
        Assert.False(surviving.TemporaryIndestructible);
    }

    [Fact]
    public void Cast_PromisedRecipientLeaves_DoesNotGiveCardToAnotherOpponent()
    {
        bool removed = false;
        Run(GiftSpell(), true, (game, owner) =>
        {
            var recipient = Guard(owner);
            int before = game.Seats[2].Player.Hand.Count;
            Assert.True(owner.Player.Cast(1, free: true));
            Assert.NotNull(game.Seats[1].Loss);
            Assert.Equal(before, game.Seats[2].Player.Hand.Count);
            Assert.True(TableProtection.IsIndestructible(owner.Player, recipient));
        }, priority: game =>
        {
            if (!removed)
            {
                removed = true;
                game.Seats[1].Player.Driver.ChangeLife(-40, checkForLoss: true);
            }
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Cast_CounteredGiftOrRestriction_DoesNotGrantOrDraw(bool gift)
    {
        Run(gift ? GiftSpell() : Read("Silence", Lock), true, (game, owner) =>
        {
            var body = Guard(owner);
            var opponent = game.Seats[1].Player;
            int hand = opponent.Hand.Count;
            opponent.Mana.Float(new Mana(ManaColor.Blue, 1));
            Assert.False(owner.Player.Cast(1, free: true));
            Assert.Equal(hand - 1, opponent.Hand.Count);
            Assert.True(opponent.MayCast(2));
            Assert.False(owner.Player.HasPlayerHexproof);
            Assert.False(TableProtection.IsActive(owner.Player, body));
            Assert.False(TableProtection.IsIndestructible(owner.Player, body));
        }, counter: true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_AlternateRestriction_BlocksOnlyNewOpposingSpellsForThisTurn(bool stack)
    {
        var rules = LocalRules($$"""
            {"card":"Quiet","note":"No further opposing spells.",
             "spellResponse":{"effect":"opponentsCannotCast","duration":"thisTurn","line":"{{Lock}}"} }
            """);
        bool pending = false;
        Run(Read("Quiet", Lock, rules), stack, (game, owner) =>
        {
            var rival = game.Seats[1].Player;
            Assert.True(owner.Player.Cast(1, free: true));
            Assert.Equal(stack, pending);
            Assert.True(owner.Player.MayCast(2));
            Assert.False(rival.MayCast(2));
            Assert.False(rival.MayCast(2, fromTop: true));
            Assert.False(rival.MayCastSequence([2]));
            Assert.False(rival.Cast(2, free: true));
            Assert.Contains(2, rival.Hand);
            rival.EndTurnState();
            Assert.True(rival.MayCast(2));
            Assert.True(rival.MayCastSequence([2]));
        }, rules, priority: game =>
        {
            pending = true;
            Assert.True(game.Seats[1].Player.MayCast(2));
        });
    }

    [Fact]
    public void Cast_RestrictionInResponse_LeavesPendingSpellOnStack()
    {
        bool responded = false;
        Run(Read(Chain, Discard), true, (game, owner) =>
        {
            int hand = game.Seats[1].Player.Hand.Count;
            Assert.True(owner.Player.Cast(1, free: true));
            Assert.True(responded);
            Assert.False(owner.Player.MayCast(2));
            // The defender spent one card in response and still discards from the frozen target.
            Assert.Equal(hand - 3, game.Seats[1].Player.Hand.Count);
        }, priority: game =>
        {
            if (!responded)
            {
                responded = true;
                Assert.True(game.Seats[1].Player.Cast(1, free: true));
            }
        }, response: Read("Silence", Lock));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_TargetedDiscard_SkipsHexproofAndDeclinesFurtherCopies(bool stack)
    {
        var spell = Read(Chain, Discard);
        Assert.Equal(GoldfishCardStatus.Partial, spell.ReadingStatus);
        Run(spell, stack, (game, owner) =>
        {
            var warded = game.Seats[1].Player;
            warded.Board.Add(new Permanent(Interaction("You have hexproof.", "Enchantment"), -1, 0, false, false, 0));
            int before = warded.Hand.Count;
            int other = game.Seats[2].Player.Hand.Count;
            Assert.True(owner.Player.Cast(1, free: true));
            Assert.Equal(before, warded.Hand.Count);
            Assert.Equal(other - 2, game.Seats[2].Player.Hand.Count);
            Assert.Equal(2, game.Seats[2].Player.Graveyard.Count);
            Assert.Equal(1, owner.Player.SpellsCastThisTurn);
        });
    }

    [Fact]
    public void Cast_ChosenPlayerBecomesIllegal_NoRetargetOrDiscards()
    {
        bool responded = false;
        Run(Read(Chain, Discard), true, (game, owner) =>
        {
            int before = game.Seats.Skip(1).Sum(s => s.Player.Hand.Count);
            Assert.False(owner.Player.Cast(1, free: true));
            Assert.True(responded);
            Assert.Equal(before, game.Seats.Skip(1).Sum(s => s.Player.Hand.Count));
            Assert.Contains(1, owner.Player.Graveyard);
        }, priority: game =>
        {
            if (!responded)
            {
                responded = true;
                game.Seats[1].ProtectedUntilUntap = true;
            }
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_AlternateDiscard_FuelsDescendOnce(bool stack)
    {
        const string line = "Target player discards three cards. That player may copy this spell and may choose a new target for that copy.";
        var rules = LocalRules($$"""
            {"card":"Other","note":"Prefer self to fuel descend.",
             "spellResponse":{"effect":"targetPlayerDiscards","count":3,"line":"{{line}}",
               "target":"largestHand","preferSelfForDescend":true,"copy":"decline"} }
            """);
        var need = Body("Engine", 1, 1) with
        {
            Effects = [new Effect(EffectKind.Draw, Trigger.Resolution, 1) { MinimumGraveyardPermanents = 8 }],
        };
        Run(Read("Other", line, rules), stack, (game, owner) =>
        {
            int before = owner.Player.Hand.Count;
            int others = game.Seats.Skip(1).Sum(s => s.Player.Hand.Count);
            Assert.True(owner.Player.Cast(1, free: true));
            Assert.Equal(before - 4, owner.Player.Hand.Count);
            Assert.Equal(others, game.Seats.Skip(1).Sum(s => s.Player.Hand.Count));
            Assert.Equal(4, owner.Player.Graveyard.Count);
        }, rules, partner: need);
    }

    [Theory]
    [InlineData(Truce)]
    [InlineData(Chain)]
    [InlineData("Silence")]
    public void Cast_Disabled_NoNamedFallback(string name)
    {
        var rules = LocalRules($$"""{"card":"{{name}}","enabled":false}""");
        string text = name == Truce ? Gift + Reminder + "\n" + Shield : name == Chain ? Discard : Lock;
        Run(Read(name, text, rules), true, (game, owner) =>
        {
            var recipient = Guard(owner);
            int before = game.Seats.Skip(1).Sum(s => s.Player.Hand.Count);
            Assert.True(owner.Player.Cast(1, free: true));
            Assert.True(game.Seats[1].Player.MayCast(2));
            Assert.False(TableProtection.IsActive(owner.Player, recipient));
            Assert.False(owner.Player.HasPlayerHexproof);
            Assert.Equal(before, game.Seats.Skip(1).Sum(s => s.Player.Hand.Count));
        }, rules);
    }

    [Fact]
    public void Profile_StaleOrUnsupportedInstruction_RefusesClaim()
    {
        Assert.NotEqual(GoldfishCardStatus.Full, Read("Silence", Lock + " Draw a card.").ReadingStatus);
        var local = GiftRules("Offer", "firstOpponent");
        Assert.Throws<InvalidDataException>(() => Read("Offer", Gift + "\n" + Shield + " Draw a card.", local));
        Assert.Throws<InvalidDataException>(() => Read("Offer", Gift + " (Draw a card.)\n" + Shield, local));
        Assert.Throws<InvalidDataException>(() => GiftRules("Offer", "largestHand"));
    }

    private static Permanent Guard(TableGame.Seat owner)
    {
        var guard = new Permanent(Body("Guard", 3, 1), -1, 0, false, false, 3);
        owner.Player.Board.Add(guard);
        return guard;
    }

    private static void Run(GoldfishCard spell, bool stack, Action<TableGame, TableGame.Seat> act,
        GoldfishCardRules? rules = null, bool counter = false, Action<TableGame>? priority = null,
        GoldfishCard? partner = null, GoldfishCard? response = null)
    {
        var deck = Deck([Blank], [spell, partner ?? Spell("Follow-up", 0), .. Enumerable.Repeat(Blank, 12)])
            with
        { CardRules = rules ?? GoldfishCardRules.Default };
        var defender = Deck([Blank], [counter ? Interaction("Counter target spell.") : response ?? Blank,
            Spell("Answer", 0), .. Enumerable.Repeat(Blank, 12)]);
        var tracker = Blank with
        {
            Effects = [new Effect(EffectKind.Draw, Trigger.Resolution, 1) { MinimumGraveyardPermanents = 8 }],
        };
        var other = Deck([Blank], [tracker, .. Enumerable.Repeat(Blank, 12)]);
        StackAnswer[] answers = counter ? [new StackAnswer(1, 1, 1)] : [];
        GoldfishStackPilot? pilot = null;
        TableGame? game = null;
        pilot = stack ? new GoldfishStackPilot(answers)
        {
            UseCardModels = true,
            BeforePriority = _ =>
            {
                if (pilot!.Depth > 0)
                {
                    priority?.Invoke(game!);
                }
            },
        } : null;
        game = new TableGame([deck, defender, other, other], 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        bool ran = false;
        game.Run(default, active =>
        {
            if (game.Turn == 1)
            {
                ran = true;
                act(game, active);
            }
        });
        Assert.True(ran);
    }
}
