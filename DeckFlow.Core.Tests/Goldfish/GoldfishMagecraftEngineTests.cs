using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Manabase;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishMagecraftEngineTests
{
    private static readonly GoldfishCard Instant = Spell("Response", 0) with { Types = CardType.Instant };
    private const string Prodigy = "Harmonic Prodigy";
    private const string ProdigyText = "Prowess (Whenever you cast a noncreature spell, this creature gets +1/+1 until end of turn.)\nIf a triggered ability of a Shaman or another Wizard you control triggers, that ability triggers an additional time.";
    private const string ProdigyType = "Creature — Human Wizard";
    private const string Duality = "Veyran, Voice of Duality";
    private const string DualityText = "Magecraft — Whenever you cast or copy an instant or sorcery spell, Veyran gets +1/+1 until end of turn.\nIf you casting or copying an instant or sorcery spell causes a triggered ability of a permanent you control to trigger, that ability triggers an additional time.";
    private const string DualityType = "Legendary Creature — Efreet Wizard";
    private const string Whale = "Dreamtide Whale";
    private const string WhaleText = "Vanishing 2 (This creature enters with two time counters on it. At the beginning of your upkeep, remove a time counter from it. When the last is removed, sacrifice it.)\nWhenever a player casts their second spell each turn, proliferate. (Choose any number of permanents and/or players, then give each another counter of each kind already there.)";
    private const string WhaleType = "Creature — Whale";
    private const string Gauntlet = "Ichormoon Gauntlet";
    private const string GauntletText = "Planeswalkers you control have \"[0]: Proliferate\" and \"[−12]: Take an extra turn after this one.\"\nWhenever you cast a noncreature spell, choose a counter on target permanent. Put an additional counter of that kind on that permanent.";
    private const string GauntletType = "Artifact";

    internal static GoldfishCard ReadProdigy() => Read(Prodigy, ProdigyType, ProdigyText);
    internal static GoldfishCard ReadDuality() => Read(Duality, DualityType, DualityText);
    internal static GoldfishCard ReadGauntlet() => Read(Gauntlet, GauntletType, GauntletText);

    [Theory]
    [InlineData(Prodigy, ProdigyType, ProdigyText)]
    [InlineData(Duality, DualityType, DualityText)]
    [InlineData(Whale, WhaleType, WhaleText)]
    [InlineData(Gauntlet, GauntletType, GauntletText)]
    public void Read_DisabledOrStale_LosesPrintedAbilities(string name, string type, string text)
    {
        var enabled = Read(name, type, text);
        Assert.True(enabled.PrintedAbilitiesBound);
        string rule = System.Text.Json.JsonSerializer.Serialize(new { card = name, enabled = false });
        var disabled = Read(name, type, text, GoldfishMerchantTests.LocalRules(rule));
        Assert.False(disabled.PrintedAbilitiesBound);
        Assert.False(Read(name, type, text + " Draw a card.").PrintedAbilitiesBound);
        Assert.False(Read(name, "Land", text).PrintedAbilitiesBound);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_DisabledPrintedEffects_NoExtraAbilityOrTimeCounters(bool stack)
    {
        var rules = GoldfishMagecraftRuleTests.LocalRules(new[] { Prodigy, Duality, Whale, Gauntlet }.Select(
            name => System.Text.Json.JsonSerializer.Serialize(new { card = name, enabled = false })).ToArray());
        Run([Read(Prodigy, ProdigyType, ProdigyText, rules), Read(Duality, DualityType, DualityText, rules),
            Read(Whale, WhaleType, WhaleText, rules), Read(Gauntlet, GauntletType, GauntletText, rules), Instant, Instant],
            stack, (p, _) =>
            {
                Deploy(p, 1, 2, 3, 4);
                p.Board[0].PowerCounters = 1;
                Assert.True(p.Cast(5, free: true));
                Assert.True(p.Cast(6, free: true));
                Assert.Equal(0, p.Board[0].TemporaryPower);
                Assert.Equal(0, p.Board[1].TemporaryPower);
                Assert.Equal(0, p.Board[2].CounterCount);
                Assert.Equal(1, p.Board[0].PowerCounters);
            }, rules: rules);
    }

    [Fact]
    public void Read_SourceTypeDoesNotMatchLine_RejectsRule()
    {
        const string rule = """
            {"card":"Scholar","note":"Mismatched type.","abilities":[
              {"requires":"creature","line":"If a triggered ability of a Cleric or another Rogue you control triggers, that ability triggers an additional time.",
              "when":"continuous","kind":"additionalTrigger","sourceType":"Shaman","otherSourceType":"Rogue","count":1}]}
            """;
        Assert.Throws<InvalidDataException>(() => GoldfishMerchantTests.LocalRules(rule));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_ProwessAndMagecraft_BonusFromOtherWizardAndCastTypeAreAdditive(bool stack)
    {
        Run([ReadProdigy(), ReadDuality(), Instant, Blank with { Types = CardType.Artifact, IsPermanent = true }], stack, (p, _) =>
        {
            Deploy(p, 1, 2);
            var prodigy = p.Board[0];
            var duality = p.Board[1];
            Assert.True(p.Cast(3, free: true));
            Assert.Equal(2, prodigy.TemporaryPower);
            Assert.Equal(3, duality.TemporaryPower);
            Assert.Equal(3, duality.TemporaryToughness);
            Assert.True(p.Cast(4, free: true));
            Assert.Equal(3, prodigy.TemporaryPower);
            Assert.Equal(3, duality.TemporaryPower);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_Alias_WithDifferentSubtypeRepeatsOnlyMatchingAbilities(bool stack)
    {
        const string line = "If a triggered ability of a Cleric or another Rogue you control triggers, that ability triggers an additional time.";
        string document = $$"""
            {"card":"Scholar","note":"Another subtype pair.","abilities":[
              {"requires":"creature","line":"{{line}}","when":"continuous","kind":"additionalTrigger",
               "sourceType":"Cleric","otherSourceType":"Rogue","count":1}]}
            """;
        var rules = GoldfishMerchantTests.LocalRules(document);
        var scholar = Read("Scholar", "Creature — Rogue", line, rules);
        var ally = Read("Student", "Creature — Cleric", "Prowess", rules);
        var outsider = Read("Master", "Creature — Wizard", "Prowess", rules);
        Run([scholar, ally, outsider, Instant], stack, (p, _) =>
        {
            Deploy(p, 1, 2, 3);
            Assert.True(p.Cast(4, free: true));
            Assert.Equal(2, p.Board[1].TemporaryPower);
            Assert.Equal(1, p.Board[2].TemporaryPower);
        }, rules: rules);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Enter_SubtypeAndArtifactGrants_ProduceThreeTriggersInsteadOfFour(bool stack)
    {
        var listener = Creature("Listener", 1) with
        {
            CreatureSubtypes = ["Wizard", "Shaman"],
            Effects = [new Effect(EffectKind.LifeGain, Trigger.CreatureOrArtifactEnters, 1)],
        };
        var entryGrant = Creature("Grant", 1) with
        {
            Effects = [new Effect(EffectKind.AdditionalLegendaryOrArtifactEntry, Trigger.Continuous, 1)],
        };
        var artifact = Creature("Artifact", 2) with { Types = CardType.Artifact | CardType.Creature };
        Run([ReadProdigy(), entryGrant, listener, artifact], stack, (p, pilot) =>
        {
            Deploy(p, 1, 2, 3);
            pilot?.FinishModelAction();
            double life = p.Driver.Life;
            Deploy(p, 4);
            pilot?.FinishModelAction();
            Assert.Equal(life + 3, p.Driver.Life);
        });
    }

    [Fact]
    public void Cast_DoubledMagecraft_SourceLeavesWhileDrawsRemainPending()
    {
        const string text = "Magecraft — Whenever you cast or copy an instant or sorcery spell, draw a card.";
        var archmage = Read("Archmage Emeritus", "Creature — Wizard", text);
        bool answered = false;
        Run([ReadDuality(), archmage, Instant], true, (p, _) =>
        {
            Deploy(p, 1, 2);
            int before = p.Hand.Count;
            Assert.True(p.Cast(3, free: true));
            Assert.True(answered);
            Assert.Equal(before + 1, p.Hand.Count);
        }, (p, pilot) =>
        {
            if (!answered && pilot.Depth >= 3)
            {
                answered = true;
                p.Remove(p.Board[1]);
                p.Remove(p.Board[0]);
            }
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DreamtideWhale_TimeCounters_SurviveProliferationThenSacrificeOnLastRemoval(bool stack)
    {
        bool sawLastRemoval = false;
        Run([Read(Whale, WhaleType, WhaleText), Instant, Instant], stack, (p, pilot) =>
        {
            Deploy(p, 1);
            var whale = Assert.Single(p.Board);
            Assert.Equal(2, whale.CounterCount);
            Assert.Equal(0, whale.ForeshadowCounters);
            Assert.True(p.Cast(2, free: true));
            Assert.Equal(2, whale.CounterCount);
            Assert.True(p.Cast(3, free: true));
            Assert.Equal(3, whale.CounterCount);
            for (int remaining = 2; remaining >= 0; remaining--)
            {
                p.Fire(Trigger.TurnStart);
                pilot?.FinishModelAction();
                Assert.Equal(remaining, whale.CounterCount);
                Assert.Equal(remaining == 0, whale.Removed);
            }
            Assert.Equal(stack, sawLastRemoval);
        }, (p, pilot) =>
        {
            if (pilot.Depth > 0 && p.Board.Count == 1 && p.Board[0].CounterCount == 0)
            {
                sawLastRemoval = true;
            }
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DreamtideWhale_RivalsSecondSpell_ProliferatesOnce(bool stack)
    {
        Run([Read(Whale, WhaleType, WhaleText)], stack, (p, _) =>
        {
            Deploy(p, 1);
            var rival = ((TableGame.Seat)p.Driver).Game.Seats[1].Player;
            Assert.True(rival.Cast(1, free: true));
            Assert.True(rival.Cast(2, free: true));
            Assert.Equal(3, p.Board[0].CounterCount);
        });
    }

    [Theory]
    [InlineData("removed", 1)]
    [InlineData("change", 0)]
    [InlineData("source", 2)]
    public void Ichormoon_CounterTrigger_LocksPermanentAndChoosesCounterOnResolution(string change, int expected)
    {
        var first = Creature("First", 2);
        var second = Creature("Second", 2);
        bool answered = false;
        GoldfishPlayer.Permanent? target = null;
        Run([ReadGauntlet(), first, second, Instant], true, (p, _) =>
        {
            Deploy(p, 1, 2, 3);
            target = p.Board[1];
            var other = p.Board[2];
            target.PowerCounters = 1;
            other.PowerCounters = 1;
            Assert.True(p.Cast(4, free: true));
            Assert.True(answered);
            Assert.Equal(1, other.PowerCounters);
            Assert.Equal(expected, target.PowerCounters);
            Assert.Equal(change == "change" ? 2 : 0, target.Charge);
        }, (p, pilot) =>
        {
            if (answered || pilot.Depth <= 1)
            {
                return;
            }
            answered = true;
            Assert.Equal(1, target!.PowerCounters);
            if (change == "change")
            {
                target.PowerCounters = 0;
                target.Charge = 1;
            }
            else
            {
                p.Remove(change == "source" ? p.Board[0] : target);
            }
        });
    }

    internal static GoldfishCard PrintedWhale() => Read(Whale, WhaleType, WhaleText);

    private static GoldfishCard Read(string name, string type, string text, GoldfishCardRules? rules = null)
    {
        var data = Card(name, type, text, "{2}{U}", 3) with { Power = "2", Toughness = "2" };
        var (_, library) = GoldfishCardProfiler.ProfileCards([new DeckCardEntry { Card = data, Quantity = 1 }], rules ?? GoldfishCardRules.Default);
        return Assert.Single(library);
    }

    private static void Deploy(GoldfishPlayer player, params int[] ids)
    {
        foreach (int id in ids)
        {
            Assert.True(player.Hand.Remove(id));
            player.Resolve(id);
        }
    }

    private static void Run(GoldfishCard[] cards, bool stack, Action<GoldfishPlayer, GoldfishStackPilot?> check,
        Action<GoldfishPlayer, GoldfishStackPilot>? priority = null, GoldfishCardRules? rules = null)
    {
        var decks = Create();
        decks[0] = Deck([Blank], cards) with { CardRules = rules ?? GoldfishCardRules.Default };
        decks[1] = Deck([Blank], [Instant, Instant]);
        GoldfishPlayer? current = null;
        GoldfishStackPilot? pilot = null;
        pilot = stack ? new GoldfishStackPilot
        {
            UseCardModels = true,
            BeforePriority = _ =>
            {
                if (current is not null)
                {
                    priority?.Invoke(current, pilot!);
                }
            },
        } : null;
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3], new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        bool ran = false;
        game.Run(default, active =>
        {
            if (game.Turn == 1)
            {
                ran = true;
                current = active.Player;
                check(current, pilot);
                current = null;
            }
        });
        Assert.True(ran);
    }
}
