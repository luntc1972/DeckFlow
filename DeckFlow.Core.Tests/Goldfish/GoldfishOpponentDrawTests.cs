using DeckFlow.Core.Goldfish;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishOpponentDrawTests
{
    private const string Name = "Sheoldred, the Apocalypse";
    private const string Clone = "Library Warden";
    private const string Loss = "Whenever an opponent draws a card, they lose 2 life.";
    private const string Oracle = "Deathtouch\nWhenever you draw a card, you gain 2 life.\n" + Loss;
    private const string Local = """
        {"card":"Library Warden","note":"Draw consequence.",
         "clause":{"text":"they lose 3 life","when":"opponentDrawsCard","action":"drawingPlayerLosesLife","count":3}}
        """;

    [Fact]
    public void Profile_BundledDrawClause_PreservesOwnGainAndDeathtouch()
    {
        var card = Read(Name, Oracle);
        Assert.Equal(GoldfishCardStatus.Full, card.ReadingStatus);
        Assert.Equal(2, card.ClauseLine);
        Assert.Equal(new Effect(EffectKind.Deathtouch, Trigger.Continuous, 1), card.Effects[0]);
        Assert.Equal(new Effect(EffectKind.LifeGain, Trigger.CardDrawn, 2), card.Effects[1]);
        Assert.Equal(new Effect(EffectKind.TargetOpponentLifeLoss, Trigger.OpponentDrawsCard, 2), card.Effects[2]);
        Assert.False(GoldfishRuleOwnership.HasExclusiveModel(card));
        Assert.Empty(Read(Name, Loss.Replace("2 life", "4 life")).Effects);
        Assert.Empty(Read(Clone, "Whenever an opponent draws a card, draw a card.").Effects);
        Assert.Empty(Read(Clone, Loss).Effects);
    }

    [Theory]
    [InlineData("they lose 3", "they lose 2")]
    [InlineData("they lose 3", "each opponent loses 3")]
    [InlineData("opponentDrawsCard", "resolution")]
    [InlineData("drawingPlayerLosesLife", "poisonOpponents")]
    public void Load_MismatchedInstructionOrTiming_RejectsRule(string before, string after)
    {
        Assert.Throws<InvalidDataException>(() => LocalRules(Local.Replace(before, after)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Draw_DisableOpponentClause_PreservesOwnGainAndKeyword(bool stack)
    {
        var rules = LocalRules("""{"card":"Sheoldred, the Apocalypse","enabled":false}""");
        var disabled = Read(Name, Oracle, rules);
        Assert.Equal(GoldfishCardStatus.Partial, disabled.ReadingStatus);
        Assert.Equal(Loss, Assert.Single(disabled.Lines, line => line.NeedsReading).Text);
        Assert.Equal(2, disabled.Effects.Count);
        Assert.Equal(20, GoldfishPolicy.Threat(Read(Name, Oracle)) - GoldfishPolicy.Threat(disabled));
        Assert.Contains(disabled.Effects, effect => effect.Kind == EffectKind.Deathtouch);
        var pilot = stack ? new GoldfishStackPilot { UseCardModels = true } : null;
        Run([disabled], rules, pilot, game =>
        {
            Draw(pilot, game.Seats[2], 2);
            Draw(pilot, game.Seats[1], 1);
            Assert.Equal(40, game.Seats[2].Life);
            Assert.Equal(42, game.Seats[1].Life);
        });
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(null, true)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Draw_OneReactionPerCard_ChargesOnlyTheDrawer(bool? cardModels, bool alternate)
    {
        var rules = alternate ? LocalRules(Local) : GoldfishCardRules.Default;
        string text = alternate ? Oracle.Replace("lose 2", "lose 3").Replace("gain 2", "gain 1") : Oracle;
        var card = Read(alternate ? Clone : Name, text, rules);
        var pilot = cardModels is bool models ? new GoldfishStackPilot { UseCardModels = models, RecordTrace = true } : null;
        Run([card], rules, pilot, game =>
        {
            Draw(pilot, game.Seats[2], 3);
            Draw(pilot, game.Seats[1], 1);
            Assert.Equal(40, game.Seats[0].Life);
            Assert.Equal(alternate ? 41 : 42, game.Seats[1].Life);
            Assert.Equal(alternate ? 31 : 34, game.Seats[2].Life);
            Assert.Equal(40, game.Seats[3].Life);
            if (pilot is not null)
            {
                Assert.Equal(4, pilot.Trace.Count(row => row.StartsWith("Trigger ", StringComparison.Ordinal)));
                Assert.Equal(0, pilot.LegacyDispatchAttempts);
                Assert.Null(pilot.StopReason);
            }
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Draw_TwoSources_OneEffectPerSourceAndSuccessfulDraw(bool stack)
    {
        var rules = LocalRules(Local);
        var second = Read(Clone, Loss.Replace("2 life", "3 life"), rules);
        var pilot = stack ? new GoldfishStackPilot { RecordTrace = true } : null;
        Run([Read(Name, Oracle, rules), second], rules, pilot, game =>
        {
            Draw(pilot, game.Seats[0], 2);
            Assert.Equal(30, game.Seats[0].Life);
            Assert.Equal(40, game.Seats[1].Life);
            if (pilot is not null)
            {
                Assert.Equal(4, pilot.Trace.Count(row => row.StartsWith("Trigger ", StringComparison.Ordinal)));
            }
        });
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public void Draw_LimitedPilot_ChargesOneFramePerDraw(int limit, bool enough)
    {
        var rules = LocalRules(Local);
        var card = Read(Clone, Loss.Replace("2 life", "3 life"), rules);
        var pilot = new GoldfishStackPilot { TriggerLimit = limit, RecordTrace = true };
        Run([card], rules, pilot, game =>
        {
            Draw(pilot, game.Seats[0], 2);
            Assert.Equal(enough ? null : "Trigger limit", pilot.StopReason);
            Assert.Equal(limit, pilot.Trace.Count(row => row.StartsWith("Trigger ", StringComparison.Ordinal)));
            Assert.Equal(enough ? 34 : 40, game.Seats[0].Life);
            Assert.Equal(0, pilot.LegacyDispatchAttempts);
        });
    }

    [Theory]
    [InlineData("Whenever you draw a card, you gain 1 life.\n" + Loss, 41)]
    [InlineData(Loss + "\nDeathtouch", 40)]
    [InlineData(Loss + "\nDeathtouch\nWhenever you draw a card, you gain 4 life.", 44)]
    public void Draw_LimitedPilot_ValidatesIndividualCapabilitiesInAnyOrder(string text, int expected)
    {
        var pilot = new GoldfishStackPilot();
        Run([Read(Name, text)], GoldfishCardRules.Default, pilot, game =>
        {
            Draw(pilot, game.Seats[0], 1);
            Draw(pilot, game.Seats[1], 1);
            Assert.Equal(38, game.Seats[0].Life);
            Assert.Equal(expected, game.Seats[1].Life);
            Assert.Equal(0, pilot.LegacyDispatchAttempts);
        });
    }

    [Fact]
    public void Validate_LimitedPilot_RejectsUnownedOrReassignedLines()
    {
        var card = Read(Name, Oracle);
        Assert.Throws<NotSupportedException>(() => Run([card with { EffectLineIndexes = [0, 0, 2] }],
            GoldfishCardRules.Default, new GoldfishStackPilot(), _ => { }));
        Assert.Throws<NotSupportedException>(() => Run([card with { ClauseLine = 1 }],
            GoldfishCardRules.Default, new GoldfishStackPilot(), _ => { }));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Validate_LimitedPilot_RejectsExtraLineOrModifiedEffect(bool extraLine)
    {
        var card = Read(Name, Oracle);
        var invalid = extraLine ? card with { OracleText = Oracle + "\nFlying" }
            : card with { Effects = [.. card.Effects.Take(2), card.Effects.Last() with { DrainLifeGain = 1 }] };
        Assert.Throws<NotSupportedException>(() => Run([invalid], GoldfishCardRules.Default, new GoldfishStackPilot(), _ => { }));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Draw_GenericLifeGainAndPaidDrawCycle_StopsAtLibrarySize(bool stack)
    {
        var rules = LocalRules(Local);
        var clone = Read(Clone, Oracle.Replace("lose 2", "lose 3"), rules);
        var counsel = Read("Niv-Mizzet, Ghost Counsel",
            "Flying\nWhenever you gain life, you may pay that much life. If you do, draw that many cards."
            + "\n{T}: Each opponent loses 1 life and you gain 1 life.", rules);
        var pilot = stack ? new GoldfishStackPilot { UseCardModels = true } : null;
        Run([clone, counsel], rules, pilot, game =>
        {
            var owner = game.Seats[1];
            owner.Player.MillFromTop(owner.Player.Library.Length - 5);
            int hand = owner.Player.Hand.Count;
            Draw(pilot, owner, 1);
            Assert.Equal(0, owner.Player.Library.Length);
            Assert.Equal(hand + 5, owner.Player.Hand.Count);
            Assert.Equal(46, owner.Life);
            Assert.Null(owner.Loss);
            Assert.Null(pilot?.StopReason);
        });
    }

    [Fact]
    public void Draw_SourceRemovedAfterCapture_BothTriggersResolveForOriginalDrawer()
    {
        var (_, tax) = GoldfishCardProfiler.ProfileCards(
            [new DeckCardEntry
            {
                Card = Card("Smothering Tithe", "Enchantment",
                    "Whenever an opponent draws a card, that player may pay {2}. If the player doesn't, you create a Treasure token."),
                Quantity = 1,
            }], GoldfishCardRules.Default);
        GoldfishPlayer? owner = null;
        GoldfishStackPilot pilot = null!;
        bool responded = false;
        pilot = new GoldfishStackPilot
        {
            UseCardModels = true,
            BeforePriority = _ =>
            {
                if (owner is null || responded || pilot.Depth != 2)
                {
                    return;
                }
                responded = true;
                owner.Remove(owner.Board.Single(piece => piece.Id == 1));
                owner.Remove(owner.Board.Single(piece => piece.Id == 2));
            },
        };
        Run([Read(Name, Oracle), Assert.Single(tax)], GoldfishCardRules.Default, pilot, game =>
        {
            owner = game.Seats[1].Player;
            Draw(pilot, game.Seats[2], 1);
            Assert.True(responded);
            Assert.Equal(38, game.Seats[2].Life);
            Assert.Equal(1, owner.Mana.Treasure);
            Draw(pilot, game.Seats[2], 1);
            Assert.Equal(38, game.Seats[2].Life);
            Assert.Equal(1, owner.Mana.Treasure);
        });
    }

    [Fact]
    public void Draw_LegacyQueueAtLimit_SkipsExcessDrawTriggers()
    {
        Run([Read(Name, Oracle)], GoldfishCardRules.Default, null, game =>
        {
            var owner = game.Seats[1].Player;
            var drawer = game.Seats[2];
            drawer.Life = 5000;
            for (int i = 0; i < GoldfishTriggerQueue.Limit; i++)
            {
                owner.QueueTrigger(Trigger.OpponentDrawsCard, casterPosition: drawer.Position);
            }
            owner.ResolveTriggers();
            Assert.Equal(5000 - 2 * GoldfishTriggerQueue.Limit, drawer.Life);
            drawer.Player.Draw(1);
            Assert.Equal(5000 - 2 * GoldfishTriggerQueue.Limit, drawer.Life);
        });
    }

    private static GoldfishCard Read(string name, string text, GoldfishCardRules? rules = null)
    {
        var source = Card(name, "Legendary Creature — Phyrexian Praetor", text, "{2}{B}{B}", 4) with
        {
            Power = "4",
            Toughness = "5",
        };
        var (_, library) = GoldfishCardProfiler.ProfileCards([new DeckCardEntry { Card = source, Quantity = 1 }],
            rules ?? GoldfishCardRules.Default);
        return Assert.Single(library);
    }

    private static void Draw(GoldfishStackPilot? pilot, TableGame.Seat drawer, int count)
    {
        if (pilot is null)
        {
            drawer.Player.Draw(count);
        }
        else
        {
            pilot.AdvanceTurnAction(() => drawer.Player.Draw(count));
        }
    }

    private static void Run(GoldfishCard[] cards, GoldfishCardRules rules, GoldfishStackPilot? pilot, Action<TableGame> test)
    {
        var owner = Deck([Blank], cards) with { CardRules = rules };
        var game = new TableGame([Deck([Blank], []), owner, Deck([Blank], []), Deck([Blank], [])], 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true }, stackPilot: pilot);
        bool ran = false;
        game.Run(default, _ =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            var player = game.Seats[1].Player;
            for (int id = 1; id <= cards.Length; id++)
            {
                Assert.True(player.Hand.Remove(id));
                player.Resolve(id);
            }
            test(game);
            ran = true;
        });
        Assert.True(ran);
    }
}
