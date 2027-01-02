using System.Text.Json;
using DeckFlow.Core.Goldfish;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishHarnessTests
{
    private const string Mind = "The Mind Stone";
    private const string MindText = "Indestructible\n{T}: Add {W}.\n{5}{W}, {T}: Harness The Mind Stone. (Once harnessed, its ∞ ability is active.)\n∞ — At the beginning of your end step, exile up to one other target nonland permanent you control, then return that card to the battlefield under its owner's control.";
    private const string Soul = "The Soul Stone";
    private const string SoulText = "Indestructible\n{T}: Add {B}.\n{6}{B}, {T}, Exile a creature you control: Harness The Soul Stone. (Once harnessed, its ∞ ability is active.)\n∞ — At the beginning of your upkeep, return target creature card from your graveyard to the battlefield.";
    private const string Doom = "Doctor Doom, Unrivaled";
    private const string DoomText = "Lifelink\n{T}: You draw a card and lose 1 life. Then if your library has no cards in it, you win the game. (You win even if you have 0 life or didn't draw a card.)";

    [Theory]
    [InlineData(Mind, MindText)]
    [InlineData(Soul, SoulText)]
    [InlineData(Doom, DoomText)]
    public void Read_DisabledStaleOrWrongType_CannotActivate(string name, string text)
    {
        var exact = Read(name, text);
        Assert.True(exact.PrintedAbilitiesBound);
        string document = JsonSerializer.Serialize(new { card = name, enabled = false });
        foreach (var profile in new[]
        {
            Read(name, text, LocalRules(document)),
            Read(name, text + " Draw a card."),
            Read(name, text, type: "Land"),
        })
        {
            Assert.DoesNotContain(profile.Effects, e => e.ActivationCost is not null);
            Assert.False(profile.PrintedAbilitiesBound);
        }
    }

    [Theory]
    [InlineData(Mind, MindText, ManaColor.White)]
    [InlineData(Soul, SoulText, ManaColor.Black)]
    public void Harness_DisabledGrant_KeepsIndependentManaProduction(string name, string text, ManaColor color)
    {
        var rules = LocalRules(JsonSerializer.Serialize(new { card = name, enabled = false }));
        var card = Read(name, text, rules);
        Assert.Equal(new Mana(color, 1), card.PermanentMana);
        Assert.DoesNotContain(card.Effects, effect => effect.Trigger is Trigger.EndStep or Trigger.TurnStart);
    }

    [Fact]
    public void Harness_IncompletePair_RejectsDefinition()
    {
        const string document = """
            {"card":"Lens","note":"Missing granted trigger.","abilities":[
              {"requires":"artifact","line":"{2}{W}, {T}: Harness Lens.","when":"activation","kind":"harness","cost":"{2}{W}","tap":true}]}
            """;
        Assert.Throws<InvalidDataException>(() => LocalRules(document));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MindStone_Shroud_CannotBlinkProtectedPermanent(bool stack)
    {
        var protectedCreature = TableTestDecks.Creature("Shrouded", 2) with { OracleText = "Shroud" };
        Run(Read(Mind, MindText), stack, (p, pilot) =>
        {
            var source = Deploy(p, 1);
            var creature = Deploy(p, 2);
            p.Mana.Float(new Mana(ManaColor.White, 6));
            p.Policy.Activate();
            TriggerStep(p, pilot, Trigger.EndStep);
            Assert.False(creature.Removed);
            Assert.True(source.Tapped);
        }, fodder: protectedCreature);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Harness_Alias_LowerCostAndMatchingSelfReference(bool stack)
    {
        const string alias = "Lens";
        const string line = "{2}{W}, {T}: Harness Lens.";
        const string followup = "∞ — At the beginning of your end step, exile up to one other target nonland permanent you control, then return that card to the battlefield under its owner's control.";
        var document = $$"""
            {"card":"Lens","note":"Alternative cost.","abilities":[
              {"requires":"artifact","line":"{{line}}","when":"activation","kind":"harness","cost":"{2}{W}","tap":true},
              {"requires":"artifact","line":"{{followup}}","when":"endStep","kind":"blink","ifHarnessed":true,
                "target":"otherNonlandPermanentYouControl","maximum":1,"policy":"preferCreature"}]}
            """;
        var rules = LocalRules(document);
        var lens = Read(alias, line + "\n" + followup, rules);
        Run(lens, stack, (p, pilot) =>
        {
            var stone = Deploy(p, 1);
            var creature = Deploy(p, 2);
            p.Mana.Float(new Mana(ManaColor.White, 3));
            p.Policy.Activate();
            Assert.True(stone.Tapped);
            Assert.Equal(0, p.Mana.Available);
            TriggerStep(p, pilot, Trigger.EndStep);
            Assert.True(creature.Removed);
        }, rules: rules);
        Assert.Throws<InvalidDataException>(() => LocalRules(document.Replace("Harness Lens.", "Harness Something.")));
        Assert.Throws<InvalidDataException>(() => LocalRules(document.Replace("{2}{W}, {T}", "{1}{W}, {T}")));
        Assert.Throws<InvalidDataException>(() => LocalRules(document.Replace("ifHarnessed", "unknown")));
    }

    [Fact]
    public void SoulStone_FodderCannotAlsoBeSacrificedForMana_PaymentIsAtomic()
    {
        var donor = TableTestDecks.Creature("Battery", 2) with
        {
            Types = CardType.Creature | CardType.Artifact,
            SacrificeMana = new Mana(ManaColor.Black, 1),
            HasHaste = true,
        };
        Run(Read(Soul, SoulText), true, (p, _) =>
        {
            var stone = Deploy(p, 1);
            var victim = Deploy(p, 2);
            p.Mana.Float(new Mana(ManaColor.Black, 6));
            p.Policy.Activate();
            Assert.False(stone.Tapped);
            Assert.False(victim.Removed);
            Assert.DoesNotContain(2, p.Graveyard);
        }, fodder: donor);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MindStone_SourceCannotSupplyItsOwnTapCost_BlinksOtherNonland(bool stack)
    {
        Run(Read(Mind, MindText), stack, (p, pilot) =>
        {
            var stone = Deploy(p, 1);
            var relic = Deploy(p, 4);
            relic.Tapped = true;
            p.Mana.Float(new Mana(ManaColor.White, 5));
            p.Policy.Activate();
            Assert.False(stone.Tapped);
            Assert.Equal(6, p.Mana.Available);
            TriggerStep(p, pilot, Trigger.EndStep);
            Assert.False(relic.Removed);
            p.Mana.Float(new Mana(ManaColor.White, 1));
            p.Policy.Activate();
            Assert.True(stone.Tapped);
            Assert.Equal(0, p.Mana.Available);
            TriggerStep(p, pilot, Trigger.EndStep);
            Assert.True(relic.Removed);
            Assert.False(p.Board.Single(piece => piece.Id == 4).Tapped);
            Assert.DoesNotContain(4, p.Graveyard);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SoulStone_ExileIsAnAdditionalCost_UpkeepReturnsOneCreature(bool stack)
    {
        bool sawCost = false;
        Run(Read(Soul, SoulText), stack, (p, pilot) =>
        {
            var stone = Deploy(p, 1);
            p.DiscardCard(3);
            p.Mana.Float(new Mana(ManaColor.Black, 7));
            p.Policy.Activate();
            Assert.False(stone.Tapped);
            Assert.Equal(8, p.Mana.Available);
            var victim = Deploy(p, 2);
            p.Policy.Activate();
            Assert.Equal(stack, sawCost);
            Assert.True(victim.Removed);
            Assert.True(stone.Tapped);
            Assert.DoesNotContain(2, p.Graveyard);
            Assert.Contains(3, p.Graveyard);
            TriggerStep(p, pilot, Trigger.TurnStart);
            Assert.DoesNotContain(3, p.Graveyard);
            Assert.Contains(p.Board, permanent => permanent.Id == 3);
        }, (p, pilot) =>
        {
            if (!sawCost && pilot.Depth > 0)
            {
                sawCost = true;
                Assert.True(Assert.Single(p.Board).Tapped);
                Assert.Equal(0, p.Mana.Available);
                Assert.DoesNotContain(2, p.Graveyard);
            }
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Harness_LeavesDuringActivation_ReturningStoneIsNotHarnessed(bool soul)
    {
        bool removed = false;
        Run(Read(soul ? Soul : Mind, soul ? SoulText : MindText), true, (p, pilot) =>
        {
            Deploy(p, 1);
            var victim = Deploy(p, 2);
            p.DiscardCard(3);
            p.Mana.Float(soul ? new Mana(ManaColor.Black, 7) : new Mana(ManaColor.White, 6));
            p.Policy.Activate();
            Assert.True(removed);
            Assert.Equal(soul, victim.Removed);
            TriggerStep(p, pilot, soul ? Trigger.TurnStart : Trigger.EndStep);
            Assert.Contains(3, p.Graveyard);
            Assert.Equal(soul, victim.Removed);
            Assert.DoesNotContain(2, p.Graveyard);
        }, (p, pilot) =>
        {
            if (!removed && pilot.Depth > 0)
            {
                removed = true;
                var source = p.Board[0];
                Assert.True(source.Tapped);
                p.RemoveFromBoard(source);
                p.Resolve(1);
                p.Board.Single(piece => piece.Id == 1).Tapped = true;
            }
        });
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void Harness_TargetLockedAtPlacement_AbilitySurvivesStoneRemoval(bool soul, bool loseTarget)
    {
        bool ready = false;
        bool responded = false;
        GoldfishPlayer.Permanent? backup = null;
        Run(Read(soul ? Soul : Mind, soul ? SoulText : MindText), true, (p, pilot) =>
        {
            Deploy(p, 1);
            Deploy(p, 2);
            p.DiscardCard(3);
            backup = Deploy(p, 4);
            p.Mana.Float(soul ? new Mana(ManaColor.Black, 7) : new Mana(ManaColor.White, 6));
            p.Policy.Activate();
            ready = true;
            TriggerStep(p, pilot, soul ? Trigger.TurnStart : Trigger.EndStep);
            Assert.True(responded);
            Assert.False(backup.Removed);
            if (soul)
            {
                Assert.Equal(loseTarget, p.Graveyard.Contains(3));
                Assert.Equal(!loseTarget, p.Board.Exists(piece => piece.Id == 3));
            }
            else
            {
                Assert.Equal(loseTarget, p.Board.Single(piece => piece.Id == 2).Tapped);
            }
        }, (p, pilot) =>
        {
            if (!ready || responded || pilot.Depth == 0)
            {
                return;
            }
            responded = true;
            if (!loseTarget)
            {
                p.RemoveFromBoard(p.Board[0]);
            }
            else if (soul)
            {
                Assert.True(p.TakeFromGraveyard(3));
                p.RecordGraveyardCard(3);
            }
            else
            {
                p.RemoveFromBoard(p.Board.Single(piece => piece.Id == 2));
                p.Resolve(2);
                p.Board.Single(piece => piece.Id == 2).Tapped = true;
            }
        });
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(3, true)]
    public void Activate_PendingLibraryCheck_ReservesLifeForMandatoryLoss(int life, bool allow)
    {
        bool observed = false;
        Run(Read(Doom, DoomText) with { HasHaste = true }, true, (p, _) =>
        {
            Deploy(p, 1);
            ((TableGame.Seat)p.Driver).Life = life;
            p.Policy.Activate();
            Assert.True(observed);
            Assert.Equal(life - 1, p.Driver.Life);
        }, (p, pilot) =>
        {
            if (!observed && pilot.Depth > 0)
            {
                observed = true;
                Assert.Equal(allow, p.CanPayForLifeDraw(1, 1));
            }
        });
    }

    [Fact]
    public void DoctorDoom_Alias_PaysLifeAndChecksLibraryOnResolutionAfterSourceLeaves()
    {
        const string line = "{T}: You draw a card and lose 2 life. Then if your library has no cards in it, you win the game.";
        const string alias = "Archivist";
        string text = JsonSerializer.Serialize(new
        {
            card = alias,
            note = "Alternative loss amount.",
            abilities = new[]
            {
                new
                {
                    requires = "creature", line, when = "activation", kind = "drawAndCheckLibrary",
                    cost = "{T}", count = 1, lifeLoss = 2, win = "emptyLibrary",
                },
            },
        });
        var rules = LocalRules(text);
        var source = Read(alias, line, rules, "Creature") with { HasHaste = true };
        bool answered = false;
        Run(source, true, (p, _) =>
        {
            Deploy(p, 1);
            p.MillFromTop(p.Library.Length - 2);
            ((TableGame.Seat)p.Driver).Life = 3;
            p.Policy.Activate();
            Assert.True(answered);
            Assert.Equal(1, p.Driver.Life);
            Assert.Empty(p.Library.ToArray());
            Assert.Same(p.Driver, ((TableGame.Seat)p.Driver).Game.Winner);
        }, (p, pilot) =>
        {
            if (!answered && pilot.Depth > 0)
            {
                answered = true;
                Assert.True(Assert.Single(p.Board).Tapped);
                p.Remove(p.Board[0]);
                p.MillFromTop(1);
            }
        }, rules);
    }

    /// <summary>The restricted scheduler must reject a second face even when the front has no text.</summary>
    [Theory]
    [InlineData("attack")]
    [InlineData("coin")]
    [InlineData("counter")]
    public void Attach_RestrictedPilotRejectsTransformCapability(string kind)
    {
        var front = TableTestDecks.Creature("Unprinted", 2);
        var transform = kind switch
        {
            "attack" => front with { AttackTransform = new([], 2, 2, [], 3, 3, new Cost(), Grant: null, ReturnAtUpkeep: false) },
            "coin" => front with { ReturnedPlaneswalker = Blank },
            _ => front with { CounterTransformFace = Blank },
        };
        var decks = Enumerable.Repeat(Deck([Blank], []), 4).ToArray();
        decks[0] = Deck([Blank], [front]);
        _ = new TableGame(decks, 7, 0, [0, 1, 2, 3], new GoldfishScript(), stackPilot: new GoldfishStackPilot());
        decks[0] = Deck([Blank], [transform]);
        Assert.Throws<NotSupportedException>(() =>
            new TableGame(decks, 7, 0, [0, 1, 2, 3], new GoldfishScript(), stackPilot: new GoldfishStackPilot()));
    }

    /// <summary>All components of an optional activation must be payable before consuming its donor.</summary>
    [Theory]
    [InlineData(false, 2, false)]
    [InlineData(true, 2, false)]
    [InlineData(false, 3, true)]
    [InlineData(true, 3, true)]
    public void Harness_PayBlackWithLifeBeforeExilingItsSource_OnlyWhenSurvivable(bool stack, int life, bool canPay)
    {
        var donor = Read("K'rrik, Son of Yawgmoth", "For each {B} in a cost, you may pay 2 life rather than pay that mana.",
            type: "Legendary Creature");
        Run(Read(Soul, SoulText), stack, (p, pilot) =>
        {
            var stone = Deploy(p, 1);
            var source = Deploy(p, 2);
            var seat = Assert.IsType<TableGame.Seat>(p.Driver);
            seat.Life = life;
            p.Mana.Float(new Mana(ManaColor.Colorless, 6));
            p.Policy.Activate();
            Assert.Equal(canPay, source.Removed);
            Assert.Equal(canPay, stone.Tapped);
            Assert.Equal(canPay, stone.Harnessed);
            Assert.Equal(canPay ? 1 : life, seat.Life);
            Assert.Equal(canPay ? 0 : 7, p.Mana.Available);
            Assert.DoesNotContain(2, p.Graveyard);
            Assert.Null(seat.Loss);
            Assert.Null(pilot?.StopReason);
        }, fodder: donor);
    }

    private static GoldfishCardRules DrawRule(string line, int count, string fields, string card = "Archivist") =>
        LocalRules($$"""
            {"card":"{{card}}","note":"Activated draw.","abilities":[
              {"requires":"artifact","line":"{{line}}","when":"activation","kind":"draw","count":{{count}},{{fields}} }
            ]}
            """);

    [Fact]
    public void Read_BundledAndLegacyDoom_UseTheOrdinaryDrawEffect()
    {
        const string line = "{T}: You draw a card and lose 1 life. Then if your library has no cards in it, you win the game.";
        var legacy = LocalRules($$"""
            {"card":"{{Doom}}","note":"Prior format.","abilities":[
              {"requires":"creature","line":"{{line}}","when":"activation","kind":"drawAndCheckLibrary",
               "cost":"{T}","count":1,"lifeLoss":1,"win":"emptyLibrary"}
            ]}
            """);
        foreach (var rules in new[] { GoldfishCardRules.Default, legacy })
        {
            var draw = Assert.Single(Read(Doom, DoomText, rules).Effects, e => e.Trigger == Trigger.Activation);
            Assert.Equal(EffectKind.Draw, draw.Kind);
            Assert.True(draw.ActivationTaps);
            Assert.Equal(1, draw.DrawLifeLoss);
            Assert.NotNull(draw.PrintedActivation);
        }
    }

    [Theory]
    [InlineData(false, 2, false)]
    [InlineData(true, 2, false)]
    [InlineData(false, 3, true)]
    [InlineData(true, 3, true)]
    public void Activate_PaidDrawWithoutWin_ReservesOneLossForTheBatch(bool stack, int life, bool use)
    {
        const string line = "{1}, {T}: You draw two cards and lose 2 life.";
        var rules = DrawRule(line, 2, "\"tap\":true,\"mana\":\"{1}\",\"lifeLoss\":2");
        bool responded = false;
        Run(Read("Archivist", line, rules, "Artifact"), stack, (p, _) =>
        {
            var source = Deploy(p, 1);
            ((TableGame.Seat)p.Driver).Life = life;
            p.Mana.Float(new Mana(ManaColor.Blue, 1));
            int hand = p.Hand.Count;
            p.Policy.Activate();

            Assert.Equal(use, source.Tapped);
            Assert.Equal(stack && use, responded);
            Assert.Equal(use ? 0 : 1, p.Mana.Available);
            Assert.Equal(hand + (use ? 2 : 0), p.Hand.Count);
            Assert.Equal(life - (use ? 2 : 0), p.Driver.Life);
            Assert.False(p.WonByLibraryDraw);
        }, (p, pilot) =>
        {
            if (!responded && pilot.Depth > 0)
            {
                responded = true;
                Assert.Equal(life, p.Driver.Life);
                Assert.False(p.CanPayForLifeDraw(1, 1));
                p.Remove(p.Board[0]);
            }
        }, rules);
    }

    [Theory]
    [InlineData(false, 1, false, false)]
    [InlineData(true, 1, false, false)]
    [InlineData(false, 3, false, true)]
    [InlineData(true, 3, false, true)]
    [InlineData(false, 1, true, true)]
    [InlineData(true, 1, true, true)]
    public void Activate_ThreeCardDraw_OnlyExplicitWinAllowsOverdraw(bool stack, int left, bool win, bool use)
    {
        string line = "{T}: Draw three cards." + (win ? " Then if your library has no cards in it, you win the game." : "");
        var rules = DrawRule(line, 3, "\"tap\":true" + (win ? ",\"win\":\"emptyLibrary\"" : ""));
        Run(Read("Archivist", line, rules, "Artifact"), stack, (p, _) =>
        {
            var source = Deploy(p, 1);
            p.MillFromTop(p.Library.Length - left);
            int before = p.Hand.Count;
            var life = p.Driver.Life;
            p.Policy.Activate();

            Assert.Equal(use, source.Tapped);
            Assert.Equal(before + (use ? left : 0), p.Hand.Count);
            Assert.Equal(life, p.Driver.Life);
            Assert.Equal(win, p.WonByLibraryDraw);
            Assert.Equal(win, ((TableGame.Seat)p.Driver).Game.Winner == p.Driver);
        }, rules: rules);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Activate_RemoveCounter_DrawAndLoseLifeWithoutTap(bool stack)
    {
        const string line = "Remove a counter from among creatures you control: You draw two cards and lose 1 life.";
        var rules = DrawRule(line, 2, "\"removeCreatureCounters\":1,\"lifeLoss\":1");
        Run(Read("Archivist", line, rules, "Artifact"), stack, (p, _) =>
        {
            var source = Deploy(p, 1);
            var creature = Deploy(p, 2);
            GoldfishEffects.AddPowerCounters(p, creature, 1);
            int before = p.Hand.Count;
            var life = p.Driver.Life;
            p.Policy.Activate();

            Assert.False(source.Tapped);
            Assert.Equal(0, creature.PowerCounters);
            Assert.Equal(before + 2, p.Hand.Count);
            Assert.Equal(life - 1, p.Driver.Life);
        }, rules: rules);
    }

    [Theory]
    [InlineData(1, "\"tap\":true,\"lifeLoss\":2")]
    [InlineData(2, "\"tap\":true,\"lifeLoss\":1")]
    [InlineData(2, "\"tap\":true,\"lifeLoss\":0")]
    [InlineData(2, "\"tap\":true,\"lifeLoss\":2,\"win\":\"emptyLibrary\"")]
    [InlineData(2, "\"tap\":true,\"lifeLoss\":2,\"win\":\"emptyHand\"")]
    [InlineData(2, "\"lifeLoss\":2")]
    [InlineData(2, "\"tap\":true,\"lifeLoss\":2,\"sacrificeFood\":1")]
    public void Read_DrawMismatchedOrInvalid_RejectsDefinition(int count, string fields) =>
        Assert.Throws<InvalidDataException>(() => DrawRule("{T}: You draw two cards and lose 2 life.", count, fields));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Activate_UntappedSource_CanDrawAgainAtThePrintedCost(bool stack)
    {
        Run(Read(Doom, DoomText) with { HasHaste = true }, stack, (p, _) =>
        {
            var source = Deploy(p, 1);
            int before = p.Hand.Count;
            double life = p.Driver.Life;
            p.Policy.Activate();
            p.Policy.Activate();
            Assert.Equal(before + 1, p.Hand.Count);
            Assert.Equal(life - 1, p.Driver.Life);

            source.Tapped = false;
            p.Policy.Activate();
            Assert.True(source.Tapped);
            Assert.Equal(before + 2, p.Hand.Count);
            Assert.Equal(life - 2, p.Driver.Life);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Read_StandaloneActivation_RequiresThePrintedBatchLoss(bool stack)
    {
        const string line = "{2}, {T}: Draw two cards and lose 2 life.";
        var rules = LocalRules($$"""
            {"card":"Codex","note":"Paid draw.","activation":{
              "line":"{{line}}","mana":"{2}","tap":true,"action":"draw","count":2,"lifeLoss":2
            } }
            """);
        Assert.Throws<InvalidDataException>(() => Read("Codex", line.Replace("lose 2", "lose 1"), rules, "Artifact"));
        Run(Read("Codex", line, rules, "Artifact"), stack, (p, _) =>
        {
            var source = Deploy(p, 1);
            int before = p.Hand.Count;
            double life = p.Driver.Life;
            p.Mana.Float(new Mana(ManaColor.Blue, 2));
            p.Policy.Activate();
            Assert.True(source.Tapped);
            Assert.Equal(before + 2, p.Hand.Count);
            Assert.Equal(life - 2, p.Driver.Life);
            Assert.Equal(0, p.Mana.Available);
        }, rules: rules);
    }

    private static GoldfishPlayer.Permanent Deploy(GoldfishPlayer p, int id)
    {
        Assert.True(p.Hand.Remove(id));
        p.Resolve(id);
        return p.Board.Single(permanent => permanent.Id == id);
    }

    private static void TriggerStep(GoldfishPlayer p, GoldfishStackPilot? pilot, Trigger trigger)
    {
        p.Fire(trigger);
        pilot?.FinishModelAction();
    }

    private static GoldfishCard Read(string name, string text, GoldfishCardRules? rules = null, string? type = null)
    {
        var source = Card(name, type ?? (name == Doom ? "Legendary Creature" : "Legendary Artifact — Infinity Stone"),
            text, "{1}{W}", 2) with
        {
            Power = "2",
            Toughness = "2",
            ProducedMana = name switch { Soul => ["B"], Mind => ["W"], _ => [] },
        };
        var (_, cards) = GoldfishCardProfiler.ProfileCards([new DeckCardEntry { Card = source, Quantity = 1 }], rules ?? GoldfishCardRules.Default);
        return Assert.Single(cards);
    }

    private static void Run(GoldfishCard card, bool stack, Action<GoldfishPlayer, GoldfishStackPilot?> check,
        Action<GoldfishPlayer, GoldfishStackPilot>? priority = null, GoldfishCardRules? rules = null, GoldfishCard? fodder = null)
    {
        var creature = TableTestDecks.Creature("Creature", 2) with { ManaValue = 4 };
        var relic = Blank with { Name = "Relic", IsPermanent = true, Types = CardType.Artifact };
        var owner = Deck([Blank], [card, fodder ?? creature, creature, relic]) with { CardRules = rules ?? GoldfishCardRules.Default };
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
        var decks = TableTestDecks.Create();
        decks[0] = owner;
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3], new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true }, stackPilot: pilot);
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
