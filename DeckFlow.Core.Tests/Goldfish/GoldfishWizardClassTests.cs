using DeckFlow.Core.Goldfish;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Checks paid class levels, draws, combat targets and counter storage.</summary>
public sealed class GoldfishWizardClassTests
{
    private const string Wizard = "Wizard Class";
    private const string Memory = "Proft's Eidetic Memory";
    private const string Stone = "The Ozolith";
    private const string Unlimited = "You have no maximum hand size.";
    private const string Two = "When this Class becomes level 2, draw two cards.";
    private const string Three = "Whenever you draw a card, put a +1/+1 counter on target creature you control.";
    private const string Extra = "At the beginning of combat on your turn, if you've drawn more than one card this turn, put X +1/+1 counters on target creature you control, where X is the number of cards you've drawn this turn minus one.";
    private static GoldfishCard Body => Blank with { Name = "Bear", IsCreature = true, IsPermanent = true, Power = 2, Toughness = 2 };

    internal static GoldfishCard PrintedWizard() => Read(Wizard);

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Activate_ClassDrawsBeforeLastUpgrade_ThenCountersOncePerDraw(bool stack, bool alias)
    {
        var card = alias ? Read("Student Class", ClassRules(), Wizard) : PrintedWizard();
        Run([card, Body], stack, (p, pilot) =>
        {
            int start = p.Hand.Count;
            p.Mana.Float(new Mana(alias ? ManaColor.Green : ManaColor.Blue, alias ? 2 : 8));
            p.Policy.Activate();
            Assert.Equal(0, p.Mana.Available);
            Assert.Equal(start + 2, p.Hand.Count);
            Assert.Equal(0, p.Board[1].PowerCounters);
            p.Draw(3);
            pilot?.FinishModelAction();
            Assert.Equal(3, p.Board[1].PowerCounters);
            p.Policy.Activate();
            p.DiscardToHandSize();
            Assert.Equal(start + 5, p.Hand.Count);
            p.Remove(p.Board[0]);
            p.DiscardToHandSize();
            Assert.Equal(7, p.Hand.Count);
        });
    }

    [Theory]
    [InlineData("level")]
    [InlineData("draw")]
    public void Activate_RemoveSourceWhilePaidOrAfterLevel_OnlyTriggeredDrawSurvives(string remove)
    {
        GoldfishPlayer? payer = null;
        var windows = new HashSet<int>();
        Run([PrintedWizard()], true, (p, pilot) =>
        {
            int start = p.Hand.Count;
            p.Mana.Float(new Mana(ManaColor.Blue, 3));
            payer = p;
            p.Policy.Activate();
            payer = null;
            Assert.Empty(p.Board);
            Assert.Equal(0, p.Mana.Available);
            Assert.Equal(start + (remove == "draw" ? 2 : 0), p.Hand.Count);
            Assert.Equal(remove == "draw" ? 2 : 1, windows.Count);
        }, (pilot, position) =>
        {
            if (payer is null || position != 0 || pilot.Depth != 1 || !windows.Add(pilot.Trace.Count))
            {
                return;
            }
            Assert.Equal(0, payer.Mana.Available);
            if (windows.Count == (remove == "draw" ? 2 : 1))
            {
                payer.Remove(payer.Board[0]);
            }
        });
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Combat_ProftCountsThisTurnsDraws_AndKeepsEntryDraw(bool stack, bool disabled)
    {
        var rules = disabled ? Disable(Memory) : GoldfishCardRules.Default;
        Run([Read(Memory, rules), Body], stack, (p, pilot) =>
        {
            Assert.Equal(6, p.Hand.Count);
            p.Draw(3);
            pilot?.FinishModelAction();
            GoldfishCombat.Attack(p);
            Assert.Equal(disabled ? 0 : 3, p.Board[1].PowerCounters);
            p.DiscardToHandSize();
            Assert.Equal(disabled ? 7 : 9, p.Hand.Count);
        });
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Leave_OzolithTracksTheDepartingCounterKinds_AndMovesThemAtCombat(bool stack, bool disabled)
    {
        Run([Read(Stone, disabled ? Disable(Stone) : GoldfishCardRules.Default), Body, Body], stack, (p, pilot) =>
        {
            var source = p.Board[0];
            var donor = p.Board[1];
            var target = p.Board[2];
            GoldfishEffects.AddPowerCounters(p, donor, 3);
            donor.Charge = 2;
            donor.ForeshadowCounters = 1;
            donor.TimeCounters = 2;
            donor.LoyaltyCounters = 2;
            p.ReturnToHand(donor);
            if (stack)
            {
                Assert.Equal(0L, source.CounterCount);
            }
            donor.Charge = 0;
            pilot?.FinishModelAction();
            Assert.Equal(disabled ? 0L : 10L, source.CounterCount);
            GoldfishCombat.Attack(p);
            Assert.Equal(0L, source.CounterCount);
            Assert.Equal(disabled ? 0 : 3, target.PowerCounters);
            Assert.Equal(disabled ? 0 : 2, target.Charge);
            Assert.Equal(disabled ? 0 : 1, target.ForeshadowCounters);
            Assert.Equal(disabled ? 0 : 2, target.TimeCounters);
            Assert.Equal(disabled ? 0 : 2, target.LoyaltyCounters);
        });
    }

    [Theory]
    [InlineData(Memory, false)]
    [InlineData(Memory, true)]
    [InlineData(Stone, false)]
    [InlineData(Stone, true)]
    [InlineData(Wizard, false)]
    [InlineData(Wizard, true)]
    public void CounterTrigger_TeamShroud_NoCreatureCanBeChosen(string card, bool stack)
    {
        Run([Read(card), Body, TeamShroud], stack, (p, pilot) =>
        {
            var source = p.Board[0];
            if (card == Wizard)
            {
                p.Mana.Float(new Mana(ManaColor.Blue, 8));
                p.Policy.Activate();
            }
            if (card == Stone)
            {
                source.Charge = 2;
            }
            p.Draw(1);
            pilot?.FinishModelAction();
            GoldfishCombat.Attack(p);
            Assert.Equal(0L, p.Board[1].CounterCount);
            if (card == Stone)
            {
                Assert.Equal(2, source.Charge);
            }
        });
    }

    private static GoldfishCard TeamShroud => Blank with
    {
        Name = "Shelter",
        IsPermanent = true,
        OracleText = "Creatures you control have shroud.",
    };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Activate_PayChargeAndLastTimeTogether_VanishingCannotStoreSpentCounters(bool stack)
    {
        var data = Card("Lieutenant Commander Data", "Legendary Artifact Creature — Android Officer",
            "Whenever a player casts a noncreature spell, put a +1/+1 counter on Lieutenant Commander Data.\n"
            + "{1}, Remove three counters from among creatures you control: Draw a card.", "{3}", 3);
        var (_, cards) = GoldfishCardProfiler.ProfileCards([new DeckCardEntry { Card = data, Quantity = 1 }],
            GoldfishCardRules.Default);

        Run([Read(Stone), Assert.Single(cards), GoldfishMagecraftEngineTests.PrintedWhale()], stack, (p, pilot) =>
        {
            var stone = p.Board[0];
            var whale = p.Board[2];
            whale.TimeCounters = 1;
            whale.Charge = 2;
            p.Mana.Float(new Mana(ManaColor.Blue, 1));
            int before = p.Hand.Count;

            p.Policy.Activate();
            pilot?.FinishModelAction();

            Assert.Equal(before + 1, p.Hand.Count);
            Assert.Equal(0, p.Mana.Available);
            Assert.DoesNotContain(whale, p.Board);
            Assert.Equal(0L, whale.CounterCount);
            Assert.Equal(0L, stone.CounterCount);
        });
    }

    [Theory]
    [InlineData(Memory, false)]
    [InlineData(Memory, true)]
    [InlineData(Stone, false)]
    [InlineData(Stone, true)]
    [InlineData(Wizard, false)]
    [InlineData(Wizard, true)]
    public void CounterTrigger_TargetLeavesOrGainsShroud_DoesNotRetarget(string card, bool shroud)
    {
        bool responded = false;
        GoldfishPlayer? armed = null;
        Run([Read(card), Body, Body], true, (p, pilot) =>
        {
            var source = p.Board[0];
            var chosen = p.Board[1];
            var backup = p.Board[2];
            GoldfishEffects.AddPowerCounters(p, chosen, 1);
            if (card == Wizard)
            {
                p.Mana.Float(new Mana(ManaColor.Blue, 8));
                p.Policy.Activate();
            }
            else if (card == Stone)
            {
                source.Charge = 2;
            }
            else
            {
                p.Draw(1);
                pilot!.FinishModelAction();
            }
            armed = p;
            if (card == Wizard)
            {
                p.Draw(1);
                pilot!.FinishModelAction();
            }
            else
            {
                GoldfishCombat.Attack(p);
            }
            armed = null;
            Assert.True(responded);
            if (shroud)
            {
                Assert.Equal(1L, chosen.CounterCount);
            }
            Assert.Equal(0L, backup.CounterCount);
            if (card == Stone)
            {
                Assert.Equal(2, source.Charge);
            }
        }, (pilot, _) =>
        {
            if (armed is not null && pilot.Depth > 0 && !responded)
            {
                responded = true;
                if (shroud)
                {
                    armed.Board.Add(new GoldfishPlayer.Permanent(TeamShroud, -1, 0, false, false, 0));
                }
                else
                {
                    armed.ReturnToHand(armed.Board[1]);
                }
            }
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Combat_RenamedDrawAndStorageSources_BothGrantsApplyOnce(bool stack)
    {
        var memory = Read("Test Journal", LocalRules($$"""
            {"card":"Test Journal","note":"Counters for extra draws.","abilities":[
              {"line":"{{Unlimited}}","kind":"noMaximumHandSize","requires":"enchantment","when":"continuous"},
              {"line":"{{Extra}}","kind":"extraDrawCounters","requires":"enchantment","when":"combatStart","after":1}
            ]}
            """), Memory);
        var stone = Read("Test Vault", LocalRules("""
            {"card":"Test Vault","note":"Store and move counters.","abilities":[
              {"line":"Whenever a creature you control leaves the battlefield, if it had counters on it, put those counters on Test Vault.","kind":"storeCounters","requires":"artifact","when":"creatureLeaves"},
              {"line":"At the beginning of combat on your turn, if Test Vault has counters on it, you may move all counters from Test Vault onto target creature.","kind":"moveCounters","requires":"artifact","when":"combatStart"}
            ]}
            """), Stone);
        Run([memory, stone, Body, Body], stack, (p, pilot) =>
        {
            var target = p.Board[3];
            p.Draw(2);
            GoldfishEffects.AddPowerCounters(p, p.Board[2], 3);
            p.Remove(p.Board[2]);
            pilot?.FinishModelAction();
            Assert.Equal(3, p.Board[1].PowerCounters);
            GoldfishCombat.Attack(p);
            Assert.Equal(5, target.PowerCounters);
            Assert.Equal(0, p.Board[1].PowerCounters);
        });
    }

    [Theory]
    [InlineData(Memory)]
    [InlineData(Stone)]
    public void Combat_AdditionalDrawOrCounterInResponse_RecomputesOnResolution(string name)
    {
        GoldfishPlayer? armed = null;
        bool responded = false;
        Run([Read(name), Body], true, (p, pilot) =>
        {
            if (name == Stone)
            {
                GoldfishEffects.AddPowerCounters(p, p.Board[0], 1);
            }
            else
            {
                p.Draw(1);
                pilot!.FinishModelAction();
            }
            armed = p;
            GoldfishCombat.Attack(p);
            armed = null;
            Assert.True(responded);
            Assert.Equal(2, p.Board[1].PowerCounters);
        }, (pilot, _) =>
        {
            if (armed is null || responded || pilot.Depth != 1)
            {
                return;
            }
            responded = true;
            if (name == Stone)
            {
                GoldfishEffects.AddPowerCounters(armed, armed.Board[0], 1);
            }
            else
            {
                armed.Draw(1);
            }
        });
    }

    [Fact]
    public void Leave_StorageSourceRemovedBeforeTriggerResolves_NoCountersOnReentry()
    {
        Run([Read(Stone), Body], true, (p, pilot) =>
        {
            var original = p.Board[0];
            GoldfishEffects.AddPowerCounters(p, p.Board[1], 2);
            p.Remove(p.Board[1]);
            p.ReturnToHand(original);
            Assert.True(p.Hand.Remove(1));
            p.Resolve(1);
            pilot!.FinishModelAction();
            Assert.NotSame(original, p.Board[0]);
            Assert.Equal(0L, p.Board[0].CounterCount);
        });
    }

    [Fact]
    public void Activate_DisabledClass_NoCostDrawTriggerOrHandSizeGrant()
    {
        Run([Read(Wizard, Disable(Wizard)), Body], true, (p, pilot) =>
        {
            p.Mana.Float(new Mana(ManaColor.Blue, 8));
            p.Policy.Activate();
            Assert.Equal(8, p.Mana.Available);
            Assert.Equal(5, p.Hand.Count);
            p.Draw(4);
            pilot!.FinishModelAction();
            Assert.Equal(0, p.Board[1].PowerCounters);
            p.DiscardToHandSize();
            Assert.Equal(7, p.Hand.Count);
        });
    }

    [Fact]
    public void Class_CostDiffersFromPrintedLevel_RejectsDefinition() =>
        Assert.Throws<InvalidDataException>(() => ClassRules(invalid: true));

    private static GoldfishCardRules Disable(string card) => LocalRules($$"""{"card":"{{card}}","enabled":false}""");

    private static GoldfishCardRules ClassRules(bool invalid = false) => LocalRules($$"""
        {"card":"Student Class","note":"Train to gain draw triggers.","abilities":[
          {"line":"{{Unlimited}}","kind":"noMaximumHandSize","requires":"enchantment","when":"continuous"},
          {"line":"{G}: Level 2","kind":"gainLevel","requires":"enchantment","when":"activation","cost":"{{(invalid ? "{U}" : "{G}")}}","level":2},
          {"line":"{{Two}}","kind":"draw","requires":"enchantment","when":"classLevel","level":2,"count":2},
          {"line":"{G}: Level 3","kind":"gainLevel","requires":"enchantment","when":"activation","cost":"{G}","level":3},
          {"line":"{{Three}}","kind":"targetCreatureCounter","requires":"enchantment","when":"cardDrawn","level":3,"count":1}
        ]}
        """);

    private static GoldfishCard Read(string name, GoldfishCardRules? rules = null, string? template = null)
    {
        var (type, text) = (template ?? name) switch
        {
            Wizard => ("Enchantment — Class", "(Gain the next level as a sorcery to add its ability.)\n" + Unlimited
                + "\n{2}{U}: Level 2\n" + Two + "\n{4}{U}: Level 3\n" + Three),
            Memory => ("Legendary Enchantment", $"When {name} enters, draw a card.\n{Unlimited}\n{Extra}"),
            _ => ("Legendary Artifact", $"Whenever a creature you control leaves the battlefield, if it had counters on it, put those counters on {name}.\nAt the beginning of combat on your turn, if {name} has counters on it, you may move all counters from {name} onto target creature."),
        };
        if (template == Wizard)
        {
            text = text.Replace("{2}{U}", "{G}").Replace("{4}{U}", "{G}");
        }
        var (_, cards) = GoldfishCardProfiler.ProfileCards([new DeckCardEntry
        {
            Card = Card(name, type, text, "{1}", 1),
            Quantity = 1,
        }], rules ?? GoldfishCardRules.Default);
        return Assert.Single(cards);
    }

    private static void Run(GoldfishCard[] cards, bool stack, Action<GoldfishPlayer, GoldfishStackPilot?> check,
        Action<GoldfishStackPilot, int>? response = null)
    {
        var deck = Deck([Blank], cards);
        GoldfishStackPilot? pilot = null;
        if (stack)
        {
            pilot = new GoldfishStackPilot
            {
                UseCardModels = true,
                RecordTrace = true,
                BeforePriority = seat => response?.Invoke(pilot!, seat),
            };
        }
        var game = new TableGame([deck, Deck([Blank], []), Deck([Blank], []), Deck([Blank], [])], 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        bool ran = false;
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            for (int id = 1; id <= cards.Length; id++)
            {
                Assert.True(seat.Player.Hand.Remove(id));
                seat.Player.Resolve(id);
                pilot?.FinishModelAction();
            }
            check(seat.Player, pilot);
            ran = true;
        });
        Assert.True(ran);
        Assert.Null(pilot?.StopReason);
    }
}
