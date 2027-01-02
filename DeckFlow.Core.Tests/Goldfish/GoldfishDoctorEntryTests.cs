using System.Text.Json;
using DeckFlow.Core.Goldfish;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishDoctorEntryTests
{
    private const string Awakener = "Cyberdrive Awakener";
    private const string AwakenerText = "Flying\nOther artifact creatures you control have flying.\nWhen this creature enters, each noncreature artifact you control becomes a 4/4 artifact creature until end of turn.";
    private const string AwakenerType = "Artifact Creature — Construct";
    private const string Seven = "Seven of Nine, Unassimilated";
    private const string SevenText = "At the beginning of your first main phase, draw a card. Then discard a card unless you control five or more differently named lands.\n{6}{U}: Seven of Nine's base power and toughness become 7/9. Activate only if you control seven or more differently named lands.";
    private const string SevenType = "Legendary Artifact Creature — Human Officer";
    private const string Spot = "Spot, Felis catus";
    private const string SpotText = "Whenever Spot or another nontoken legendary permanent you control enters, create a Food token. (It's an artifact with \"{2}, {T}, Sacrifice this token: You gain 3 life.\")\n{4}, Sacrifice a Food: Destroy target artifact.";
    private const string SpotType = "Legendary Creature — Cat";
    private const string Teshar = "Teshar, Ancestor's Apostle";
    private const string TesharText = "Flying\nWhenever you cast a historic spell, return target creature card with mana value 3 or less from your graveyard to the battlefield. (Artifacts, legendaries, and Sagas are historic.)";
    private const string TesharType = "Legendary Creature — Bird Cleric";
    private const string Dax = "Jadzia Dax, Living Legacy";
    private const string DaxText = "At the beginning of your first main phase, put a +1/+1 counter on Jadzia Dax, then add an amount of {G} equal to the number of counters on her.\nTransfer Symbiont — {2}{G}, Discard this card: Put two +1/+1 counters on target creature.";
    private const string DaxType = "Legendary Creature — Trill Scientist";

    internal static GoldfishCard ReadSpot() => Read(Spot, SpotText, SpotType);

    [Theory]
    [InlineData(Awakener, AwakenerText, AwakenerType, 2)]
    [InlineData(Seven, SevenText, SevenType, 1)]
    [InlineData(Spot, SpotText, SpotType, 1)]
    [InlineData(Teshar, TesharText, TesharType, 1)]
    [InlineData(Dax, DaxText, DaxType, 1)]
    public void Profile_ExactPrintedAbilities_RejectsDisabledWrongTypeOrStale(string name, string text, string type, int count)
    {
        var disabled = LocalRules(JsonSerializer.Serialize(new { card = name, enabled = false }));
        var bound = Read(name, text, type);
        Assert.Equal(count, bound.Effects.Count);
        if (name is Seven or Spot or Dax)
        {
            Assert.Equal(GoldfishLineStatus.Read, bound.Lines[0].Status);
            Assert.Equal(GoldfishLineStatus.Unread, bound.Lines[^1].Status);
        }
        Assert.Empty(Read(name, text, type, disabled).Effects);
        Assert.Empty(Read(name, text.Replace("Whenever", "If").Replace("At the beginning", "At the end")
            .Replace("each noncreature", "each green noncreature"), type).Effects);
        Assert.Empty(Read(name, text, "Instant").Effects);
        Assert.Null(GoldfishPlayer.ModelFor(name));
    }

    [Fact]
    public void Resolution_RenamedSource_MatchesOwnNameAndOtherNontokenLegends()
    {
        const string line = "Whenever Scout or another nontoken legendary permanent you control enters, create a Food token.";
        var rule = LocalRules(JsonSerializer.Serialize(new
        {
            card = "Scout, Pilot",
            note = "Food for self and legends.",
            abilities = new[] { new { line, requires = "creature", when = "selfOrOtherNontokenLegendaryEnters", kind = "food", count = 1 } },
        }));
        var deck = Deck([Blank], [Read("Scout, Pilot", line, SpotType, rule), Historic with { IsLegendary = true }, Historic]) with { CardRules = rule };
        var game = new GoldfishGame(deck, null, 1, 0, new GoldfishStatistics(),
            new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true });
        var p = game.Player!;
        p.Open();
        Assert.True(p.Cast(1, free: true));
        Assert.Equal(1, p.TokenCount(GoldfishTokenType.Food));
        Assert.True(p.Cast(2, free: true));
        Assert.True(p.Cast(3, free: true));
        Assert.Equal(2, p.TokenCount(GoldfishTokenType.Food));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Cast_HistoricSpell_ReturnsOnlyEligibleCreatureBeforeResolution(bool stack)
    {
        Run([Read(Teshar, TesharText, TesharType), Small, Large, Historic, Historic, Small], stack, (p, _) =>
        {
            p.DiscardCard(2);
            p.DiscardCard(3);
            Assert.True(p.Cast(1, free: true));
            Assert.Single(p.Board);
            Assert.True(p.Cast(4, free: true));
            Assert.Equal(new[] { 1, 2, 4 }, p.Board.Select(piece => piece.Id));
            Assert.Contains(3, p.Graveyard);
            p.DiscardCard(6);
            Assert.True(p.Cast(5, free: true));
            Assert.Equal(new[] { 1, 2, 4, 6, 5 }, p.Board.Select(piece => piece.Id));
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Response_TargetChangedOrSourceGone_UsesOriginalGraveyardObject(bool removeSource)
    {
        bool armed = false;
        bool responded = false;
        Run([Read(Teshar, TesharText, TesharType), Small, Small with { ManaValue = 1 }, Historic], true, (p, _) =>
        {
            p.DiscardCard(2);
            p.DiscardCard(3);
            Assert.True(p.Cast(1, free: true));
            armed = true;
            Assert.True(p.Cast(4, free: true));
            Assert.True(responded);
            Assert.Equal(removeSource, p.Board.Exists(piece => piece.Id == 2));
            Assert.Contains(3, p.Graveyard);
            Assert.Contains(p.Board, piece => piece.Id == 4);
        }, (p, pilot) =>
        {
            if (armed && !responded && pilot.Depth == 2)
            {
                responded = true;
                if (removeSource)
                {
                    p.Remove(Assert.Single(p.Board));
                }
                else
                {
                    Assert.True(p.TakeFromGraveyard(2));
                    p.RecordGraveyardCard(2);
                }
            }
        });
    }

    [Fact]
    public void Response_FoodWaitsForEntryTrigger_StillResolvesIfSourceLeaves()
    {
        bool responded = false;
        Run([ReadSpot()], true, (p, _) =>
        {
            Assert.True(p.Cast(1, free: true));
            Assert.True(responded);
            Assert.Equal(1, p.TokenCount(GoldfishTokenType.Food));
        }, (p, pilot) =>
        {
            if (!responded && pilot.Depth > 0 && p.Board.Count == 1)
            {
                Assert.Equal(0, p.TokenCount(GoldfishTokenType.Food));
                p.Remove(Assert.Single(p.Board));
                responded = true;
            }
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void StartOfFirstMain_AddsCounterAndProducesManaForAllCounters(bool stack)
    {
        var green = Historic with
        {
            CastingCost = GoldfishCostParser.Parse("{G}{G}{G}"),
            ManaValue = 3,
            IsModelled = true,
            Effects = [new Effect(EffectKind.Draw, Trigger.Resolution, 1)],
        };
        Run([Read(Dax, DaxText, DaxType), green], stack, (p, _) =>
        {
            Assert.True(p.Cast(1, free: true));
            var creature = Assert.Single(p.Board);
            creature.Charge = 2;
            p.PlayOwnTurn();
            Assert.Equal(1, creature.PowerCounters);
            Assert.Contains(p.Board, piece => piece.Id == 2);
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void StartOfFirstMain_DrawAndDiscard_ChecksCurrentLandNames(bool threshold)
    {
        bool responded = false;
        Run([Read(Seven, SevenText, SevenType)], true, (p, _) =>
        {
            Assert.True(p.Cast(1, free: true));
            for (int i = 0; i < 3; i++)
            {
                p.DiscardCard(p.Hand[0]);
            }
            int hand = p.Hand.Count;
            p.PlayOwnTurn();
            Assert.True(responded);
            Assert.Equal(hand + (threshold ? 2 : 1), p.Hand.Count);
        }, (p, pilot) =>
        {
            if (!responded && p.Board.Count == 1 && pilot.Depth > 0)
            {
                responded = true;
                for (int i = 0; i < 5; i++)
                {
                    var land = Blank with { Name = "Land" + (threshold ? i : 0), IsLand = true, Types = CardType.Land };
                    p.Board.Add(new GoldfishPlayer.Permanent(land, -1, 0, true, false, 0));
                }
            }
        });
    }

    [Fact]
    public void Response_AnimationOnEntry_SourceLeavesBeforeResolution_NoStaticFlying()
    {
        bool responded = false;
        Run([Read(Awakener, AwakenerText, AwakenerType), Historic], true, (p, _) =>
        {
            Assert.True(p.Cast(2, free: true));
            Assert.True(p.Cast(1, free: true));
            Assert.True(responded);
            var artifact = Assert.Single(p.Board);
            Assert.True(artifact.Creature);
            Assert.Equal(4, GoldfishEffects.Power(p, artifact));
            Assert.False(GoldfishEffects.HasFlying(p, artifact));
        }, (p, pilot) =>
        {
            if (!responded && p.Board.Count == 2 && pilot.Depth > 0)
            {
                responded = true;
                p.Remove(p.Board[1]);
            }
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Resolve_LegendaryLandAndLegendaryToken_OnlyNontokenEntryCounts(bool stack)
    {
        var land = Blank with { Name = "Bay", Types = CardType.Land, IsLand = true, IsLegendary = true };
        Run([ReadSpot(), land], stack, (p, pilot) =>
        {
            Assert.True(p.Cast(1, free: true));
            void Enter()
            {
                var token = new GoldfishPlayer.Permanent(Small with { IsLegendary = true }, -1, 1, false, false, 2);
                p.Board.Add(token);
                p.CreatureEntered(token, isToken: true);
                Assert.Equal(1, p.TokenCount(GoldfishTokenType.Food));
                Assert.True(p.Hand.Remove(2));
                p.EnterLand(2);
            }
            if (pilot is null)
            {
                Enter();
            }
            else
            {
                pilot.AdvanceTurnAction(Enter);
            }
            Assert.Equal(2, p.TokenCount(GoldfishTokenType.Food));
        });
    }

    [Fact]
    public void Resolve_RenamedAnimation_UsesPrintedStatsAndExpiry()
    {
        const string name = "Assembler";
        const string line = "When this creature enters, each noncreature artifact you control becomes a 2/2 artifact creature until end of turn.";
        GoldfishCardRules Rules(int power, int toughness) => LocalRules(JsonSerializer.Serialize(new
        {
            card = name,
            note = "Temporary animation.",
            abilities = new[] { new { line, requires = "artifactCreature", when = "selfEnters", kind = "animate",
                objects = "noncreatureArtifacts", power, toughness, until = "endOfTurn" } },
        }));
        Assert.Throws<InvalidDataException>(() => Rules(1, 1));
        Assert.Throws<InvalidDataException>(() => Rules(2, 1));
        var rules = Rules(2, 2);
        var source = Read(name, line, AwakenerType, rules);
        var deck = Deck([Blank], [Historic, source]) with { CardRules = rules };
        var game = new GoldfishGame(deck, null, 1, 0, new GoldfishStatistics(),
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true });
        var p = game.Player!;
        p.Open();
        Assert.True(p.Cast(1, free: true));
        var artifact = Assert.Single(p.Board);
        Assert.True(p.Cast(2, free: true));
        Assert.Equal(2, GoldfishEffects.Power(p, artifact));
        Assert.Equal(2, GoldfishEffects.Toughness(p, artifact));
        p.PhaseOut(artifact);
        p.EndTurnState();
        p.PhaseIn();
        Assert.False(artifact.Creature);
    }

    private static GoldfishCard Historic => Blank with { Name = "Rock", Types = CardType.Artifact, IsPermanent = true };
    private static GoldfishCard Small => TableTestDecks.Creature("Crew", 2) with { ManaValue = 3 };
    private static GoldfishCard Large => TableTestDecks.Creature("Officer", 7) with { ManaValue = 4 };

    private static GoldfishCard Read(string name, string text, string type, GoldfishCardRules? rules = null)
    {
        var source = Card(name, type, text, "{1}", 1) with { Power = "1", Toughness = "4" };
        var (_, cards) = GoldfishCardProfiler.ProfileCards([new DeckCardEntry { Card = source, Quantity = 1 }],
            rules ?? GoldfishCardRules.Default);
        return Assert.Single(cards);
    }

    private static void Run(GoldfishCard[] opening, bool stack, Action<GoldfishPlayer, GoldfishStackPilot?> check,
        Action<GoldfishPlayer, GoldfishStackPilot>? priority = null)
    {
        GoldfishPlayer? current = null;
        GoldfishStackPilot? pilot = null;
        if (stack)
        {
            pilot = new GoldfishStackPilot
            {
                UseCardModels = true,
                BeforePriority = _ =>
                {
                    if (current is not null)
                    {
                        priority?.Invoke(current, pilot!);
                    }
                },
            };
        }
        var game = new TableGame([Deck([Blank], opening), Deck([Blank], []), Deck([Blank], []), Deck([Blank], [])], 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        bool ran = false;
        game.Run(default, seat =>
        {
            if (game.Turn == 1)
            {
                current = seat.Player;
                check(current, pilot);
                current = null;
                ran = true;
            }
        });
        Assert.True(ran);
    }
}
