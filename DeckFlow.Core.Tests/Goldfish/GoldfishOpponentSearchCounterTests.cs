using System.Text.Json;
using DeckFlow.Core.Goldfish;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishOpponentSearchCounterTests
{
    private const string Wan = "Wan Shi Tong, Librarian";
    private const string Prefix = "Flash\nFlying, vigilance\nWhen Wan Shi Tong enters, put X +1/+1 counters on him. Then draw half X cards, rounded down.\n";
    private const string Search = "Whenever an opponent searches their library, put a +1/+1 counter on Wan Shi Tong and draw a card.";
    private const string Local = "Library Sentinel";
    private const string LocalSearch = "Whenever an opponent searches their library, put two +1/+1 counters on Library Sentinel and draw a card.";

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Search_RivalEvenWithoutMatch_AddsSourceCountersAndDrawsOnce(bool stack, bool local)
    {
        var rules = local ? LocalRules() : GoldfishCardRules.Default;
        var card = local ? Read(Local, LocalSearch, rules) : Read(Wan, Prefix + Search, rules);
        Assert.Equal(GoldfishRuleEvent.OpponentSearchesLibrary, Assert.Single(card.Rules).When);
        Run(stack, card, rules, (active, owner, source, pilot) =>
        {
            int hand = owner.Hand.Count;
            int counters = source.PowerCounters;
            active.Shuffle();
            owner.SearchForMatchingCard(_ => false);
            pilot?.FinishModelAction();
            Assert.Equal(hand, owner.Hand.Count);
            Assert.Equal(counters, source.PowerCounters);

            active.SearchForMatchingCard(_ => false);
            if (stack)
            {
                Assert.Equal(hand, owner.Hand.Count);
                Assert.Equal(counters, source.PowerCounters);
            }
            pilot?.FinishModelAction();

            Assert.Equal(hand + 1, owner.Hand.Count);
            Assert.Equal(counters + (local ? 2 : 1), source.PowerCounters);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Search_SourceRemovedBeforeResolution_StillDrawsWithoutCounterOnReplacement(bool stack)
    {
        var rules = GoldfishCardRules.Default;
        Run(stack, Read(Wan, Prefix + Search, rules), rules, (active, owner, source, pilot) =>
        {
            int hand = owner.Hand.Count;
            int counters = source.PowerCounters;
            var pending = active.CaptureLibrarySearch();
            active.Shuffle();
            owner.Remove(source);
            var replacement = new GoldfishPlayer.Permanent(source.Card, source.Id, 0, false, false, 1);
            owner.Board.Add(replacement);
            pending?.Resolve();
            pilot?.FinishModelAction();

            Assert.Equal(hand + 1, owner.Hand.Count);
            Assert.Equal(counters, source.PowerCounters);
            Assert.Equal(0, replacement.PowerCounters);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Search_SecondSearchBeforeFirstResolves_CapturesEachOnce(bool stack)
    {
        var rules = GoldfishCardRules.Default;
        Run(stack, Read(Wan, Prefix + Search, rules), rules, (active, owner, source, pilot) =>
        {
            int hand = owner.Hand.Count;
            int counters = source.PowerCounters;
            var first = active.CaptureLibrarySearch();
            active.SearchForMatchingCard(_ => false);
            active.Shuffle();
            first?.Resolve();
            pilot?.FinishModelAction();

            Assert.Equal(hand + 2, owner.Hand.Count);
            Assert.Equal(counters + 2, source.PowerCounters);
        });
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Search_DisabledOrStale_NoReward(bool stack, bool stale)
    {
        var rules = stale ? GoldfishCardRules.Default : GoldfishMerchantTests.LocalRules(
            JsonSerializer.Serialize(new { card = Wan, enabled = false }));
        var card = Read(Wan, Prefix + (stale ? Search.Replace("draw a card.", "draw two cards.") : Search), rules);
        Assert.Empty(card.Rules);
        Run(stack, card, rules, (active, owner, source, pilot) =>
        {
            int hand = owner.Hand.Count;
            int counters = source.PowerCounters;
            active.SearchForMatchingCard(_ => false);
            pilot?.FinishModelAction();
            Assert.Equal(hand, owner.Hand.Count);
            Assert.Equal(counters, source.PowerCounters);
        });
    }

    [Fact]
    public void Search_RemovedInResponse_DrawRemainsOnStack()
    {
        var rules = GoldfishCardRules.Default;
        Action? respond = null;
        Run(true, Read(Wan, Prefix + Search, rules), rules, (active, owner, source, pilot) =>
        {
            int hand = owner.Hand.Count;
            int counters = source.PowerCounters;
            respond = () =>
            {
                respond = null;
                Assert.Equal(hand, owner.Hand.Count);
                Assert.Equal(counters, source.PowerCounters);
                owner.Remove(source);
            };
            active.SearchForMatchingCard(_ => false);
            pilot!.FinishModelAction();

            Assert.True(source.Removed);
            Assert.Equal(hand + 1, owner.Hand.Count);
            Assert.Equal(counters, source.PowerCounters);
        }, () => respond?.Invoke());
    }

    [Fact]
    public void Cast_SearchThroughRestrictedStack_OneCompleteWatcherRuleResolves()
    {
        var rules = LocalRules();
        var card = Read(Local, LocalSearch, rules);
        var pilot = new GoldfishStackPilot();
        var decks = new[]
        {
            Deck([Blank], [SpockCardModelTests.Seriema]),
            Deck([Blank], [card]) with { CardRules = rules },
            Deck([Blank], []),
            Deck([Blank], []),
        };
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        bool ran = false;
        game.Run(default, seat =>
        {
            if (game.Turn != 1 || ran)
            {
                return;
            }
            var owner = game.Seats[1].Player;
            Assert.True(owner.Hand.Remove(1));
            owner.Resolve(1);
            int before = owner.Hand.Count;
            Assert.True(seat.Player.Cast(1, free: true));
            Assert.Equal(before + 1, owner.Hand.Count);
            Assert.Equal(2, Assert.Single(owner.Board).PowerCounters);
            Assert.Equal(0, pilot.LegacyDispatchAttempts);
            ran = true;
        });
        Assert.True(ran);
    }

    [Fact]
    public void Load_UnsupportedSourceCountersOrEvent_RejectsRule()
    {
        Assert.Throws<InvalidDataException>(() => LocalRules(counter: "loyalty"));
        Assert.Throws<InvalidDataException>(() => LocalRules(counter: "charge"));
        Assert.Throws<InvalidDataException>(() => GoldfishMerchantTests.LocalRules($$"""
            {"card":"{{Local}}","note":"Draw too early.","rules":[
              {"line":"{{LocalSearch}}","when":"opponentSearchesLibrary","do":[
                {"action":"draw","count":1,"choice":"required"},
                {"action":"addSourceCounters","counter":"power","count":2}]}]}
            """));
        Assert.Throws<InvalidDataException>(() => LocalRules(when: "opponentDrawsSecondCard"));
        Assert.Throws<InvalidDataException>(() => Read(Local, LocalSearch, LocalRules(), "Enchantment"));
        Assert.Throws<InvalidDataException>(() => Read(Local, LocalSearch + " Then untap it.", LocalRules()));
    }

    private static GoldfishCardRules LocalRules(string counter = "power", string when = "opponentSearchesLibrary") =>
        GoldfishMerchantTests.LocalRules($$"""
        {"card":"{{Local}}","note":"Strengthen this creature and draw.","rules":[
          {"line":"{{LocalSearch}}","when":"{{when}}","do":[
            {"action":"addSourceCounters","counter":"{{counter}}","count":2},
            {"action":"draw","count":1,"choice":"required"}]}]}
        """);

    private static GoldfishCard Read(string name, string text, GoldfishCardRules rules, string type = "Legendary Creature — Bird Spirit")
    {
        var card = Card(name, type, text, name == Wan ? "{X}{U}{U}" : "{1}{U}", 2) with { Power = "1", Toughness = "1" };
        var (_, library) = GoldfishCardProfiler.ProfileCards([new DeckCardEntry { Card = card, Quantity = 1 }], rules);
        return Assert.Single(library);
    }

    private static void Run(bool stack, GoldfishCard watcher, GoldfishCardRules rules,
        Action<GoldfishPlayer, GoldfishPlayer, GoldfishPlayer.Permanent, GoldfishStackPilot?> check, Action? priority = null)
    {
        var decks = TableTestDecks.Create();
        decks[1] = Deck([Blank], [watcher]) with { CardRules = rules };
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
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        bool ran = false;
        game.Run(default, seat =>
        {
            if (game.Turn != 1 || ran)
            {
                return;
            }
            var owner = game.Seats[1].Player;
            Assert.True(owner.Hand.Remove(1));
            owner.Resolve(1);
            pilot?.FinishModelAction();
            check(seat.Player, owner, Assert.Single(owner.Board), pilot);
            ran = true;
        });
        Assert.True(ran);
    }
}
