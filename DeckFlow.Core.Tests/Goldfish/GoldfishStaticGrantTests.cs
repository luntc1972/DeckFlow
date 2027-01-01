using System.Text.Json;
using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishStaticGrantTests
{
    private const string Restriction = "You may cast legendary spells and artifact spells as though they had flash.";
    private const string Additional = "If a legendary permanent or an artifact entering or leaving the battlefield causes a triggered "
        + "ability of a permanent you control to trigger, that ability triggers an additional time.";
    private const string Flash = "You may cast spells as though they had flash.";
    private const string Protected = "Spells you control can't be countered.";
    private const string Gandalf = "Gandalf the White";
    private const string Trickster = "High Fae Trickster";
    private const string Chimil = "Chimil, the Inner Sun";
    private const string PrintedGandalf = "Flash\n" + Restriction + "\n" + Additional;
    private const string PrintedTrickster = "Flash\nFlying\n" + Flash;
    private const string PrintedChimil = Protected + "\nAt the beginning of your end step, discover 5.";

    // Restricted scheduler fixtures isolate one compiled effect and exclude flash entirely.
    internal static GoldfishCard EntrySource => TableTestDecks.Creature("Entry guide", 4,
        Assert.Single(Read("Entry guide", Additional, Rules("Entry guide", Additional)).Effects)) with
    {
        IsLegendary = true,
    };

    internal static GoldfishCard FlashSource => Read(Trickster, PrintedTrickster);

    [Theory]
    [InlineData(Gandalf, PrintedGandalf, 2)]
    [InlineData(Trickster, PrintedTrickster, 1)]
    [InlineData(Chimil, PrintedChimil, 1)]
    public void Profile_StaticGrants_RequireEnabledExactFrontText(string name, string oracle, int grants)
    {
        var printed = Read(name, oracle);
        Assert.True(printed.PrintedAbilitiesBound);
        Assert.Equal(grants, printed.Effects.Count(effect => effect.Trigger == Trigger.Continuous));
        if (name != Chimil)
        {
            Assert.Equal(grants, printed.Lines.Count(line => line.Status == GoldfishLineStatus.PartlyRead));
        }
        var disabled = GoldfishMerchantTests.LocalRules(JsonSerializer.Serialize(new { card = name, enabled = false }));
        Assert.False(Read(name, oracle, disabled).PrintedAbilitiesBound);
        Assert.False(Read(name, oracle.Replace(".", "!")).PrintedAbilitiesBound);
        Assert.False(Read(name, "").PrintedAbilitiesBound);
    }

    [Fact]
    public void Load_LocalStaticGrants_RejectWrongScopeSourceOrDuplicateText()
    {
        var rules = Rules("Guide", Additional);
        Assert.Throws<InvalidDataException>(() => Read("Guide", Additional, rules, "Artifact"));
        Assert.Throws<InvalidDataException>(() => Read("Guide", Additional + "\n" + Additional, rules));
        Assert.Throws<InvalidDataException>(() => Rules("Guide", Restriction, all: true));
        Assert.Throws<InvalidDataException>(() => Read("Guide", Additional.Replace("leaving", "exiting"), rules));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Resolve_TwoEntrySources_TriggerThreeTimesForLegendaryArtifact(bool pilot)
    {
        var source = Read("Guide", Additional, Rules("Guide", Additional));
        const string trigger = "When Legend enters, celebrate.";
        var rules = GoldfishMerchantTests.LocalRules($$"""
            {
              "card": "Legend", "note": "Test life award.",
              "rules": [{
                "line": "{{trigger}}", "when": "enters",
                "do": [{ "action": "gainLife", "count": 1, "choice": "required" }]
              }]
            }
            """);
        var entry = Read("Legend", trigger, rules, "Legendary Artifact Creature");
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [source, Read(Gandalf, PrintedGandalf), entry]);
        Play(decks, pilot, (game, active) =>
        {
            var player = active.Player;
            Assert.True(player.Cast(1, free: true));
            Assert.True(player.Cast(2, free: true));
            double life = active.Life;
            Assert.True(player.Cast(3, free: true));
            Assert.Equal(life + 3, active.Life);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Resolve_EntryMultiplier_QueuesListenerForEachQualifyingObjectOncePerSource(bool pilot)
    {
        const string life = "Whenever Haliya or another creature or artifact you control enters, you gain 1 life.\n"
            + "At the beginning of your end step, draw a card if you've gained 3 or more life this turn.";
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [
            Read(Gandalf, PrintedGandalf),
            Read("Haliya, Guided by Light", life),
            Read("Altar of the Brood", "Whenever another permanent you control enters, each opponent mills a card.", type: "Artifact"),
            Read("Vessel", "", type: "Artifact"),
            Read("Monument", "", type: "Legendary Enchantment"),
            Read("Automaton", "", type: "Artifact Creature"),
            Read("Banner", "", type: "Enchantment"),
        ]);
        Play(decks, pilot, (game, active) =>
        {
            var player = active.Player;
            var rival = game.Seats[1].Player;
            Assert.True(player.Cast(1, free: true));
            Assert.True(player.Cast(2, free: true));
            Assert.True(player.Cast(3, free: true));

            Check(4, 2, 2);
            Check(5, 0, 2);
            Check(6, 2, 2);
            Check(7, 0, 1);
            Check(0, 4, 4);

            void Check(int id, int gained, int milled)
            {
                double before = active.Life;
                int cards = rival.Library.Length;
                if (id == 0)
                {
                    player.MakeTokens(GoldfishTokenType.Treasure, 2);
                    game.StackPilot?.FinishModelAction();
                }
                else
                {
                    Assert.True(player.Cast(id, free: true));
                }
                Assert.Equal(before + gained, active.Life);
                Assert.Equal(cards - milled, rival.Library.Length);
            }
        });
    }

    [Theory]
    [InlineData(false, "any", true)]
    [InlineData(true, "any", true)]
    [InlineData(false, "restricted", false)]
    [InlineData(true, "restricted", false)]
    [InlineData(true, "artifact", true)]
    [InlineData(true, "legendary", true)]
    [InlineData(false, "unpaid", false)]
    [InlineData(true, "unpaid", false)]
    [InlineData(false, "removed", false)]
    [InlineData(true, "removed", false)]
    [InlineData(true, "blocked", false)]
    [InlineData(true, "disabled", false)]
    [InlineData(true, "sparse", false)]
    public void Respond_FlashGrant_RequiresLivePermissionAndPaymentOncePerTurn(bool pilot, string scenario, bool casts)
    {
        var source = scenario switch
        {
            "any" => Read("Guide", Flash, Rules("Guide", Flash, all: true)),
            "restricted" or "artifact" or "legendary" => Read(Gandalf, PrintedGandalf),
            "sparse" => TableTestDecks.Creature(Trickster, 4),
            "disabled" => Read(Trickster, PrintedTrickster,
                GoldfishMerchantTests.LocalRules(JsonSerializer.Serialize(new { card = Trickster, enabled = false }))),
            _ => FlashSource,
        };
        var response = TableTestDecks.Creature("Candidate", 2) with
        {
            CastingCost = new Cost { Generic = 1 },
            IsLegendary = scenario == "legendary",
            Types = scenario == "artifact" ? CardType.Artifact | CardType.Creature : CardType.Creature,
        };
        var spell = Spell("Fixture", 0) with { Types = CardType.Sorcery };
        var lockPiece = Read("Grand Abolisher", "During your turn, your opponents can't cast spells or activate abilities of artifacts, creatures, or enchantments.");
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [spell, spell, lockPiece]);
        decks[1] = Deck([Blank], [source, response, response]);
        Play(decks, pilot, (game, active) =>
        {
            if (scenario == "blocked")
            {
                Assert.True(active.Player.Cast(3, free: true));
            }
            var owner = game.Seats[1].Player;
            Assert.True(owner.Hand.Remove(1));
            owner.Resolve(1);
            if (scenario == "removed")
            {
                owner.RemoveFromBoard(Assert.Single(owner.Board));
            }

            int available = scenario == "unpaid" ? 0 : 2;
            owner.Mana.Float(new Mana(ManaColor.Blue, available));
            Assert.True(active.Player.Cast(1, free: true));
            Assert.True(active.Player.Cast(2, free: true));
            Assert.Equal(casts ? 1 : 0, owner.Board.Count(piece => piece.Card.Name == "Candidate"));
            Assert.Equal(available - (casts ? 1 : 0), owner.Mana.Available);
        });
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public void Respond_Counterspell_OnlySpendAgainstUnprotectedSpell(bool pilot, bool enabled)
    {
        var decks = RemovalDecks(enabled ? Read(Chimil, PrintedChimil) : Read(Chimil, ""));
        Play(decks, pilot, (game, active) =>
        {
            var owner = game.Seats[1];
            owner.Player.Resolve(0);
            var target = Assert.Single(owner.Player.Board);
            owner.Player.Mana.Float(new Mana(ManaColor.Blue, 1));
            Assert.True(active.Player.Hand.Remove(1));
            active.Player.Resolve(1);
            var exile = active.Player.Card(2);
            active.Player.Cast(2, free: true, target: new TableRemoval.Target(owner, target, exile.TableInteraction, active));
            Assert.Equal(enabled, target.Removed);
            Assert.Equal(enabled, owner.Player.Hand.Contains(1));
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Resolve_CounterChecksLiveGrantAfterPriority(bool remove)
    {
        var decks = RemovalDecks(Read("Shield", Protected, Rules("Shield", Protected), "Artifact"));
        TableGame game = null!;
        var pilot = new GoldfishStackPilot(new StackAnswer(1, 1, 1))
        {
            UseCardModels = true,
            BeforePriority = _ =>
            {
                if (remove && !game.Seats[1].Player.Hand.Contains(1)
                    && game.Seats[0].Player.Board.Find(piece => piece.Id == 1) is { } shield)
                {
                    game.Seats[0].Player.RemoveFromBoard(shield);
                }
            },
        };
        game = Game(decks, pilot);
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            var owner = game.Seats[1];
            owner.Player.Resolve(0);
            var target = Assert.Single(owner.Player.Board);
            owner.Player.Mana.Float(new Mana(ManaColor.Blue, 1));
            Assert.True(active.Player.Hand.Remove(1));
            active.Player.Resolve(1);
            var exile = active.Player.Card(2);
            active.Player.Cast(2, free: true, target: new TableRemoval.Target(owner, target, exile.TableInteraction, active));
            Assert.Equal(0, pilot.UnusedAnswers);
            Assert.Equal(!remove, target.Removed);
            Assert.DoesNotContain(1, owner.Player.Hand);
        });
    }

    private static GoldfishDeck[] RemovalDecks(GoldfishCard source)
    {
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [source, TableAnswerTestDecks.Interaction("Exile target creature.")]);
        decks[1] = Deck([TableTestDecks.Creature("Leader", 2)], [TableAnswerTestDecks.Interaction("Counter target spell.")]);
        return decks;
    }

    private static void Play(GoldfishDeck[] decks, bool pilot, Action<TableGame, TableGame.Seat> act)
    {
        var stack = pilot ? new GoldfishStackPilot { UseCardModels = true } : null;
        stack?.UseTablePolicy();
        var game = Game(decks, stack);
        game.Run(default, active =>
        {
            if (game.Turn == 1)
            {
                act(game, active);
                Assert.Null(stack?.StopReason);
            }
        });
    }

    private static TableGame Game(GoldfishDeck[] decks, GoldfishStackPilot? pilot) =>
        new(decks, 7, 0, [0, 1, 2, 3], new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnswerSpell_SoloProtectedSpell_LeavesCounterAvailableAfterGrantLeaves(bool combo)
    {
        var script = new GoldfishScript
        {
            KeepDeckOrder = true,
            KeepOpeningHand = true,
            RivalRoll = _ => 0,
            RivalAnswers = [[GoldfishRival.Answer.Counterspell], [], []],
        };
        var spell = TableTestDecks.Creature("Threat", 4) with { ManaValue = 6 };
        var stats = new GoldfishStatistics();
        var game = new GoldfishGame(Deck([Blank], [Read(Chimil, PrintedChimil), spell]), PodProfile.ForBracket(3),
            1, 0, stats, script);
        var player = game.Player!;
        player.Resolve(1);
        var source = Assert.Single(player.Board);
        if (combo)
        {
            Assert.True(player.Driver.ResolveComboPieces([2], null, []));
        }
        else
        {
            Assert.False(player.Driver.AnswerSpell(spell, commander: false));
        }
        Assert.Equal(0, stats.Counters);
        player.Remove(source);
        Assert.True(player.Driver.AnswerSpell(spell, commander: false));
        Assert.Equal(1, stats.Counters);
    }

    private static GoldfishCardRules Rules(string name, string line, bool all = false)
    {
        object grant = line == Protected
            ? new { line, requires = "artifact", when = "continuous", kind = "spellsUncounterable" }
            : new
            {
                line,
                requires = "creature",
                when = "continuous",
                kind = line == Additional ? "additionalEntryTrigger" : "grantFlash",
                scope = all ? "all" : "legendaryOrArtifact",
            };
        return GoldfishMerchantTests.LocalRules(JsonSerializer.Serialize(new { card = name, note = "Fixture.", abilities = new[] { grant } }));
    }

    private static GoldfishCard Read(string name, string oracle, GoldfishCardRules? rules = null, string? type = null)
    {
        type ??= name == Chimil ? "Legendary Artifact" : "Legendary Creature — Wizard";
        var deck = GoldfishCardProfiler.Profile([
            new DeckCardEntry { Card = Card("Leader", "Legendary Creature", ""), IsCommander = true, Quantity = 1 },
            new DeckCardEntry { Card = Card(name, type, oracle), Quantity = 1 },
            new DeckCardEntry { Card = Card("Filler", "Artifact", ""), Quantity = 59 },
        ], cardRules: rules ?? GoldfishCardRules.Default);
        return deck.Library.Single(card => card.Name == name);
    }
}
