using System.Text.Json;
using DeckFlow.Core.Goldfish;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishOracleSpecialTests
{
    private const string Took = "Belladonna Took";
    private const string TookText = "Whenever a token you control enters, you gain 1 life if this is the first time this ability has resolved this turn. If it's the second time, draw a card. If it's the third time, put a +1/+1 counter on each creature you control.";
    private const string Market = "Black Market Connections";
    private const string MarketText = "At the beginning of your first main phase, choose one or more —\n• Sell Contraband — Create a Treasure token. You lose 1 life.\n• Buy Information — Draw a card. You lose 2 life.\n• Hire a Mercenary — Create a 3/2 colorless Shapeshifter creature token with changeling. You lose 3 life. (It is every creature type.)";
    private const string Blind = "Blind Obedience";
    private const string BlindText = "Extort (Whenever you cast a spell, you may pay {W/B}. If you do, each opponent loses 1 life and you gain that much life.)\nArtifacts and creatures your opponents control enter tapped.";
    private const string Reed = "Mister Fantastic, Reed Richards";
    private const string ReedText = "Reach\nWhenever one or more tokens you control enter, you may draw a card.";

    [Theory]
    [InlineData(Took, TookText, "Creature")]
    [InlineData(Market, MarketText, "Enchantment")]
    [InlineData(Blind, BlindText, "Enchantment")]
    [InlineData(Reed, ReedText, "Creature")]
    public void Read_PrintedTrigger_RequiresMatchingLineTypeAndEnabledRule(string name, string text, string type)
    {
        var rules = GoldfishCardRules.Default;
        var active = Read(name, text, type, rules);
        Assert.Contains(active.Effects, effect => effect.Trigger != Trigger.Continuous);
        var disabled = LocalRules(JsonSerializer.Serialize(new { card = name, enabled = false }));
        Assert.DoesNotContain(Read(name, text, type, disabled).Effects, effect => effect.Trigger != Trigger.Continuous);
        Assert.DoesNotContain(Read(name, text, "Artifact", rules).Effects, effect => effect.Trigger != Trigger.Continuous);
        string stale = text.Replace("Whenever", "When").Replace("Extort", "Different")
            .Replace("Buy Information", "Unknown mode");
        Assert.DoesNotContain(Read(name, stale, type, rules).Effects, effect => effect.Trigger != Trigger.Continuous);
    }

    [Theory]
    [InlineData("blind-obedience", Blind, BlindText, "Enchantment")]
    [InlineData("black-market-connections", Market, MarketText, "Enchantment")]
    [InlineData("mister-fantastic-reed-richards", Reed, ReedText, "Creature")]
    public void Read_LocalAlias_BindsPrintedAbilities(string file, string original, string text, string type)
    {
        const string alias = "Another Source";
        using var stream = typeof(GoldfishCardRules).Assembly.GetManifestResourceStream($"DeckFlow.Core.Goldfish.CardRules.{file}.json")!;
        using var reader = new StreamReader(stream);
        var rules = LocalRules(reader.ReadToEnd().Replace(original, alias, StringComparison.Ordinal));
        var printed = Read(original, text, type, GoldfishCardRules.Default);
        var renamed = Read(alias, text, type, rules);
        Assert.NotEmpty(renamed.Effects);
        Assert.Equal(printed.Effects.Select(e => (e.Trigger, e.Kind)), renamed.Effects.Select(e => (e.Trigger, e.Kind)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BelladonnaTook_Alias_OneRewardPerResolutionAndBatchDrawOnce(bool stack)
    {
        const string alias = "Collector";
        string line = TookText.Replace("gain 1 life", "gain 2 life");
        var rules = LocalRules(JsonSerializer.Serialize(new
        {
            card = alias,
            note = "Resolution sequence on a different creature.",
            abilities = new[]
            {
                new
                {
                    requires = "creature", line, when = "anyTokenMade", kind = "resolutionSequence", reset = "turn",
                    steps = new[]
                    {
                        new { kind = "gainLife", count = 2 },
                        new { kind = "draw", count = 1 },
                        new { kind = "teamCounters", count = 1 },
                    },
                },
            },
        }));
        var source = Read(alias, line, "Creature", rules);
        var observer = Read(Reed, ReedText, "Creature", rules);
        Run(source, rules, stack, (game, pilot) =>
        {
            var player = game.Seats[0].Player;
            player.Resolve(0);
            Assert.True(player.Cast(1, free: true));
            int hand = player.Hand.Count;
            player.MakeTokens(GoldfishTokenType.Food, 4);
            pilot?.FinishModelAction();
            Assert.Equal(42, player.Driver.Life);
            Assert.Equal(hand + 2, player.Hand.Count);
            Assert.Equal(1, player.Board[0].PowerCounters);
            Assert.Equal(1, player.Board[1].PowerCounters);
        }, opening: observer);
    }

    [Fact]
    public void Read_SequenceDoesNotMatchPrintedCount_RejectsRule()
    {
        var rule = JsonSerializer.Serialize(new
        {
            card = "Tokens",
            note = "Invalid printed amount.",
            abilities = new[]
            {
                new
                {
                    requires = "creature", line = TookText, when = "anyTokenMade", kind = "resolutionSequence", reset = "turn",
                    steps = new[] { new { kind = "gainLife", count = 2 } },
                },
            },
        });
        Assert.Throws<InvalidDataException>(() => LocalRules(rule));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public void BlindObedience_ReplacementAppliesToOpponentsAndExtortIsPaidOnResolution(bool stack, bool enabled)
    {
        var rules = enabled ? GoldfishCardRules.Default : LocalRules(JsonSerializer.Serialize(new { card = Blind, enabled = false }));
        var source = Read(Blind, BlindText, "Enchantment", rules);
        bool observed = false;
        Run(source, rules, stack, (game, pilot) =>
        {
            var p = game.Seats[0].Player;
            p.Resolve(0);
            var other = game.Seats[1].Player;
            other.Resolve(0);
            other.Resolve(1);
            Assert.Equal(enabled, other.Board[0].Tapped);
            Assert.Equal(enabled, other.Board[1].Tapped);
            other.MakeTokens(GoldfishTokenType.Treasure, 1);
            Assert.Equal(enabled ? 0 : 1, other.TokenCount(GoldfishTokenType.Treasure));
            p.Mana.Float(new Mana(ManaColor.White, 1));
            Assert.True(p.Cast(1, free: true));
            Assert.Equal(stack && enabled, observed);
            Assert.Equal(enabled ? 43 : 40, p.Driver.Life);
            Assert.Equal(enabled ? 39 : 40, other.Driver.Life);
            Assert.Equal(enabled ? 0 : 1, p.Mana.Available);
            Assert.False(p.Board.Single(permanent => permanent.Id == 1).Tapped);
        }, (p, pilot) =>
        {
            if (pilot.Depth > 1 && !observed)
            {
                observed = true;
                Assert.Equal(1, p.Mana.Available);
                p.Remove(p.Board[0]);
            }
        });
    }

    [Theory]
    [InlineData(false, 5, 3, 1)]
    [InlineData(true, 5, 3, 1)]
    [InlineData(false, 6, 2, 2)]
    [InlineData(true, 6, 2, 2)]
    public void FirstMain_TwoLifeModeSources_BudgetsBothMandatoryLosses(bool stack, int life, int left, int draws)
    {
        var rules = GoldfishCardRules.Default;
        var source = Read(Market, MarketText, "Enchantment", rules);
        Run(source, rules, stack, (game, _) =>
        {
            var player = game.Seats[0].Player;
            game.Seats[0].Life = life;
            player.Resolve(0);
            Assert.True(player.Hand.Remove(1));
            player.Resolve(1);
            int hand = player.Hand.Count;
            player.PlayOwnTurn();

            Assert.Equal(left, player.Driver.Life);
            Assert.Equal(hand + draws, player.Hand.Count);
            Assert.Equal(2, player.ResourceTokenCount(GoldfishTokenType.Treasure));
        }, opening: source);
    }

    [Theory]
    [InlineData(false, 40, 37, 2)]
    [InlineData(true, 40, 37, 2)]
    [InlineData(false, 4, 3, 1)]
    [InlineData(true, 4, 3, 1)]
    public void MarketConnections_FirstMain_ChoosesModesBeforePriority(bool stack, int life, int finalLife, int draws)
    {
        var rules = GoldfishCardRules.Default;
        var source = Read(Market, MarketText, "Enchantment", rules);
        bool observed = false;
        Run(source, rules, stack, (game, pilot) =>
        {
            var p = game.Seats[0].Player;
            game.Seats[0].Life = life;
            p.Resolve(0);
            int hand = p.Hand.Count;
            p.PlayOwnTurn();
            Assert.Equal(stack, observed);
            Assert.Equal(finalLife + (stack ? 3 : 0), p.Driver.Life);
            Assert.Equal(hand + draws, p.Hand.Count);
            Assert.Equal(1, p.ResourceTokenCount(GoldfishTokenType.Treasure));
        }, (p, pilot) =>
        {
            if (!observed && pilot.Depth > 0)
            {
                observed = true;
                Assert.Equal(0, p.ResourceTokenCount(GoldfishTokenType.Treasure));
                p.GainLife(3);
                p.Remove(p.Board[0]);
            }
        }, Blank);
    }

    private static GoldfishCard Read(string name, string text, string type, GoldfishCardRules rules)
    {
        var data = Card(name, type, text, "{1}{W}", 2) with { Power = "2", Toughness = "2" };
        var (_, library) = GoldfishCardProfiler.ProfileCards([new DeckCardEntry { Card = data, Quantity = 1 }], rules);
        return Assert.Single(library);
    }

    private static void Run(GoldfishCard source, GoldfishCardRules rules, bool stack, Action<TableGame, GoldfishStackPilot?> check,
        Action<GoldfishPlayer, GoldfishStackPilot>? priority = null, GoldfishCard? opening = null)
    {
        var creature = TableTestDecks.Creature("Visitor", 2);
        var artifact = Blank with { Name = "Metal", Types = CardType.Artifact, IsPermanent = true };
        var owner = Deck([source], [opening ?? creature, .. Enumerable.Repeat(Blank, 40)]) with { CardRules = rules };
        TableGame? responding = null;
        GoldfishStackPilot? pilot = null;
        pilot = stack ? new GoldfishStackPilot
        {
            UseCardModels = true,
            BeforePriority = _ =>
            {
                if (responding is not null)
                {
                    priority?.Invoke(responding.Seats[0].Player, pilot!);
                }
            },
        } : null;
        var game = new TableGame([owner, Deck([creature], [artifact]), Deck([Blank], []), Deck([Blank], [])], 7, 0,
            [0, 1, 2, 3], new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true }, stackPilot: pilot);
        bool ran = false;
        game.Run(default, _ =>
        {
            if (game.Turn == 1)
            {
                responding = game;
                check(game, pilot);
                responding = null;
                ran = true;
            }
        });
        Assert.True(ran);
    }
}
