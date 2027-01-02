using DeckFlow.Core.Goldfish;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishDoctorPermissionTests
{
    private const string Oko = "Oko, Thief of Crowns";
    private const string Walker = "Legendary Planeswalker — Oko";
    private const string Plus = "+2: Create a Food token.";
    private const string Reminder = " (It's an artifact with \"{2}, {T}, Sacrifice this token: You gain 3 life.\")";
    private const string Doctor = "The Fourth Doctor";
    private const string Creature = "Legendary Creature — Time Lord Doctor";
    private const string Permission = "Once each turn, you may play a historic land or cast a historic spell from the top of your library. When you do, create ";
    private const string Ability = "Would You Like A...? — " + Permission + "a Food token.";
    private const string Printed = "You may look at the top card of your library any time.\n" + Ability + " (Artifacts, legendaries, and Sagas are historic.)";

    private static GoldfishCard Relic => Spell("Relic", 0) with { IsPermanent = true, Types = CardType.Artifact };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_UnscoredHistoricCard_OnlyTopCardEarnsReward(bool stack)
    {
        Play(Read(Doctor, Creature, Printed), stack, (player, _) =>
        {
            int handCopy = player.TopCard;
            player.Draw(1);
            int topCopy = player.TopCard;

            Assert.Equal(GoldfishCastResult.Progress, player.Policy.CastNext());
            Assert.Contains(player.Board, piece => piece.Id == topCopy);
            Assert.Equal(1, player.TokenCount(GoldfishTokenType.Food));
            Assert.Equal(GoldfishCastResult.None, player.Policy.CastNext());
            Assert.Contains(handCopy, player.Hand);
        });
    }

    internal static GoldfishCard PrintedOko => Read(Oko, Walker, Plus + Reminder
        + "\n+1: Target artifact or creature loses all abilities and becomes a green Elk creature with base power and toughness 3/3."
        + "\n−5: Exchange control of target artifact or creature you control and target creature an opponent controls with power 3 or less.");

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void ActivateLoyalty_TokenReward_PaysOnceEachTurnAndWaitsForResolution(bool stack, bool local)
    {
        var rules = local ? LocalRules("""
            {"card":"Tinker","note":"Produce resources.","loyalty":[
              {"line":"+1: Create two Treasure tokens.","cost":1,"action":"createToken","token":"treasure","count":2}
            ]}
            """) : GoldfishCardRules.Default;
        var card = local ? Read("Tinker", Walker, "+1: Create two Treasure tokens.", rules) : PrintedOko;
        var token = local ? GoldfishTokenType.Treasure : GoldfishTokenType.Food;
        int loyalty = local ? 1 : 2;
        int count = local ? 2 : 1;
        Assert.Single(card.LoyaltyModes);
        if (!local)
        {
            Assert.Equal(2, card.Lines.Count(line => line.Status == GoldfishLineStatus.Unread));
        }
        bool sawPriority = false;
        GoldfishPlayer? current = null;
        Play(card, stack, (player, turn) =>
        {
            current = player;
            player.ActivateCardModels();
            player.ActivateCardModels();
            current = null;
            Assert.Equal(4 + turn * loyalty, Assert.Single(player.Board).LoyaltyCounters);
            Assert.Equal(turn * count, player.TokenCount(token));
        }, rules, turns: 2, priority: () =>
        {
            if (current is not null && !sawPriority && Assert.Single(current.Board).LoyaltyCounters == 4 + loyalty)
            {
                sawPriority = true;
                Assert.Equal(0, current.TokenCount(token));
            }
        });
        Assert.Equal(stack, sawPriority);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void ActivateLoyalty_DisabledOrStale_NoNamedFallback(bool stack, bool disabled)
    {
        var rules = disabled ? Disable(Oko) : GoldfishCardRules.Default;
        var card = Read(Oko, Walker, disabled ? Plus + Reminder : "+2: Create a Treasure token.", rules);
        Assert.Empty(card.LoyaltyModes);
        Play(card, stack, (player, _) =>
        {
            player.ActivateCardModels();
            Assert.Equal(4, Assert.Single(player.Board).LoyaltyCounters);
            Assert.Equal(0, player.TokenCount(GoldfishTokenType.Food));
        }, rules);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, true)]
    public void PlayFromTop_LandOrSpell_ReceivesLinkedRewardOncePerTurn(bool stack, bool land, bool local)
    {
        var rules = local ? LocalRules($$"""
            {"card":"Collector","note":"History pays.","abilities":[
              {"line":"{{Permission}}two Clue tokens.","requires":"creature","when":"continuous","kind":"historicFromTop","token":"clue","count":2}
            ]}
            """) : GoldfishCardRules.Default;
        var card = local ? Read("Collector", Creature, Permission + "two Clue tokens.", rules) : Read(Doctor, Creature, Printed);
        var token = local ? GoldfishTokenType.Clue : GoldfishTokenType.Food;
        var top = land ? Land with { Types = CardType.Land | CardType.Artifact } : Relic;
        bool sawPriority = false;
        GoldfishPlayer? current = null;
        Play(card, stack, (player, turn) =>
        {
            Assert.NotNull(player.HistoricTopSource(player.TopCard));
            current = player;
            if (land)
            {
                Assert.True(player.Policy.PlayLand());
            }
            else
            {
                Assert.Equal(GoldfishCastResult.Progress, player.Policy.CastNext());
            }
            current = null;
            Assert.Equal(turn * (local ? 2 : 1), player.TokenCount(token));
            Assert.Equal(local ? 0 : turn, player.TokenCount(GoldfishTokenType.Food));
            Assert.Null(player.HistoricTopSource(player.TopCard));
        }, rules, turns: 2, top: top, priority: () =>
        {
            if (current is not null && !sawPriority)
            {
                sawPriority = true;
                Assert.Equal(0, current.TokenCount(token));
            }
        });
        Assert.Equal(stack, sawPriority);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void PlayFromTop_DisabledOrStale_NoPermissionOrFood(bool stack, bool disabled)
    {
        var rules = disabled ? Disable(Doctor) : GoldfishCardRules.Default;
        var card = Read(Doctor, Creature, disabled ? Printed : Ability.Replace("Food", "Clue"), rules);
        Play(card, stack, (player, _) =>
        {
            Assert.Null(player.HistoricTopSource(player.TopCard));
            Assert.Equal(GoldfishCastResult.None, player.Policy.CastNext());
            Assert.Equal(0, player.TokenCount(GoldfishTokenType.Food));
        }, rules);
    }

    [Fact]
    public void PlayFromTop_SourceLeavesWithRewardPending_StillCreatesToken()
    {
        GoldfishPlayer? current = null;
        bool departed = false;
        Play(Read(Doctor, Creature, Printed), true, (player, _) =>
        {
            current = player;
            Assert.Equal(GoldfishCastResult.Progress, player.Policy.CastNext());
            Assert.True(departed);
            Assert.Equal(1, player.TokenCount(GoldfishTokenType.Food));
            Assert.Null(player.HistoricTopSource(player.TopCard));
        }, priority: () =>
        {
            if (current is not null && !departed)
            {
                Assert.Equal(0, current.TokenCount(GoldfishTokenType.Food));
                departed = true;
                current.Remove(Assert.Single(current.Board));
            }
        });
    }

    [Fact]
    public void PlayFromTop_CounteredHistoricSpell_StillUsesPermissionAndCreatesToken()
    {
        var doctor = Read(Doctor, Creature, Printed);
        var counter = TableAnswerTestDecks.Interaction("Counter target spell.");
        var owner = Deck([doctor], [.. Enumerable.Repeat(Blank, 7), Relic, Relic]);
        var pilot = new GoldfishStackPilot(new StackAnswer(1, 1, 1)) { UseCardModels = true };
        var game = new TableGame([owner, Deck([Blank], [counter]), Deck([Blank], []), Deck([Blank], [])], 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        bool ran = false;
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            game.Seats[1].Player.Mana.Float(new Mana(ManaColor.Blue, 1));
            var player = seat.Player;
            player.Resolve(0);
            int top = player.TopCard;
            var grant = player.HistoricTopSource(top);
            Assert.NotNull(grant);
            Assert.False(player.Cast(top, historicPermission: grant));
            Assert.Equal(StackOutcome.Countered, pilot.RootOutcome);
            Assert.Contains(top, player.Graveyard);
            Assert.Equal(1, player.TokenCount(GoldfishTokenType.Food));
            Assert.Null(player.HistoricTopSource(player.TopCard));
            ran = true;
        });
        Assert.True(ran);
    }

    [Fact]
    public void Load_MismatchedReward_RejectsWrongTypeOrCount()
    {
        Assert.Throws<InvalidDataException>(() => LocalRules("""
            {"card":"Tinker","note":"Wrong type.","loyalty":[
              {"line":"+1: Create a Food token.","cost":1,"action":"createToken","token":"clue","count":1}
            ]}
            """));
        Assert.Throws<InvalidDataException>(() => LocalRules($$"""
            {"card":"Collector","note":"Wrong count.","abilities":[
              {"line":"{{Permission}}a Clue token.","requires":"creature","when":"continuous","kind":"historicFromTop","token":"clue","count":2}
            ]}
            """));
    }

    private static GoldfishCardRules Disable(string name) => LocalRules($$"""{"card":"{{name}}","enabled":false}""");

    private static GoldfishCard Read(string name, string type, string text, GoldfishCardRules? rules = null)
    {
        var data = Card(name, type, text, "{1}{G}{U}", 3) with
        {
            Loyalty = type == Walker ? "4" : null,
            Power = type == Creature ? "4" : null,
            Toughness = type == Creature ? "4" : null,
        };
        return Assert.Single(GoldfishCardProfiler.ProfileCards([new DeckCardEntry { Card = data, Quantity = 1 }],
            rules ?? GoldfishCardRules.Default).Item2);
    }

    private static void Play(GoldfishCard source, bool stack, Action<GoldfishPlayer, int> check,
        GoldfishCardRules? rules = null, int turns = 1, GoldfishCard? top = null, Action? priority = null)
    {
        var decks = TableTestDecks.Create();
        decks[0] = Deck([source], [.. Enumerable.Repeat(Blank, 7), .. Enumerable.Repeat(top ?? Relic, 4)]) with
        {
            CardRules = rules ?? GoldfishCardRules.Default,
        };
        var pilot = stack ? new GoldfishStackPilot { UseCardModels = true, BeforePriority = _ => priority?.Invoke() } : null;
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        int ran = 0;
        game.Run(default, seat =>
        {
            if (seat != game.Seats[0] || ran == turns)
            {
                return;
            }
            if (ran == 0)
            {
                seat.Player.Resolve(0);
                pilot?.FinishModelAction();
            }
            check(seat.Player, ++ran);
            Assert.Null(pilot?.StopReason);
        });
        Assert.Equal(turns, ran);
    }
}
