using DeckFlow.Core.Goldfish;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishSpellSelectionTests
{
    private const string Augury = "Experimental Augury";
    private const string Iteration = "Expressive Iteration";
    private const string Local = "Local Discovery";
    private const string AuguryLine = "Look at the top three cards of your library. Put one of them into your hand and the rest on the bottom of your library in any order. Proliferate.";
    private const string IterationLine = "Look at the top three cards of your library. Put one of them into your hand, put one of them on the bottom of your library, and exile one of them. You may play the exiled card this turn.";
    private const string LocalLine = "Look at the top four cards of your library. Put one into your hand, exile one to play this turn and put the rest on the bottom in any order. Proliferate.";

    [Theory]
    [InlineData(Augury, false)]
    [InlineData(Augury, true)]
    [InlineData(Iteration, false)]
    [InlineData(Iteration, true)]
    [InlineData(Local, false)]
    [InlineData(Local, true)]
    public void Cast_PrintedSelection_ResolvesEachInstructionOnce(string name, bool stack)
    {
        var rules = name == Local ? ReadLocal() : GoldfishCardRules.Default;
        var spell = Printed(name, rules);
        Assert.DoesNotContain(spell.Effects, effect => effect.Kind == EffectKind.Proliferate);
        Assert.Single(spell.Rules);
        var ship = Blank with
        {
            Name = "Research ship",
            Types = CardType.Artifact | CardType.Spacecraft,
            IsPermanent = true,
            Effects = [new Effect(EffectKind.Draw, Trigger.FirstCharge, 1)],
        };
        var deck = Deck([Blank], [spell, ship, Blank, Blank, Blank, Blank, Blank, Blank, Land]) with { CardRules = rules };
        var game = new TableGame([deck, Deck([Blank], []), Deck([Blank], []), Deck([Blank], [])], 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true },
            stackPilot: stack ? new GoldfishStackPilot { UseCardModels = true } : null);
        bool checkedCast = false;
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            var player = seat.Player;
            Assert.True(player.Hand.Remove(2));
            player.Resolve(2);
            var source = Assert.Single(player.Board);
            source.Charge = 1;
            player.Mana.Float(new Mana(ManaColor.Blue, 1));
            player.Mana.Float(new Mana(ManaColor.Red, 1));
            Assert.True(player.Mana.Pay(spell.CastingCost));
            Assert.True(player.Cast(1));

            Assert.Contains(8, player.Hand);
            Assert.Equal(name == Iteration ? 1 : 2, source.Charge);
            int next = name == Local ? 12 : 11;
            if (name != Iteration)
            {
                // The first-charge trigger draws from the library after the selection.
                Assert.Contains(next, player.Hand);
                next++;
            }
            Assert.Equal(next, player.TopCard);
            if (name == Augury)
            {
                Assert.Empty(player.PlayableExile);
                Assert.Equal(new[] { 10, 9 }, player.Library[..2].ToArray());
            }
            else
            {
                Assert.Equal(9, Assert.Single(player.PlayableExile));
                Assert.Equal(10, player.Library[name == Local ? 1 : 0]);
                Assert.True(player.Policy.PlayLand());
                Assert.Empty(player.PlayableExile);
                Assert.Contains(player.Board, p => p.Id == 9 && p.Land);
            }
            checkedCast = true;
        });
        Assert.True(checkedCast);
    }

    [Theory]
    [InlineData(Augury)]
    [InlineData(Iteration)]
    public void Cast_DisabledPrintedRule_LeavesCardsAndCountersUntouched(string name)
    {
        var rules = LocalRules($$"""{"card":"{{name}}","enabled":false}""");
        var player = Player(rules, Printed(name, rules));
        Assert.True(player.Hand.Remove(2));
        player.Resolve(2, powerCounters: 1);
        var creature = Assert.Single(player.Board);
        int before = creature.PowerCounters;
        var library = player.Library.ToArray();

        Assert.True(player.Cast(1, free: true));

        Assert.Equal(before, creature.PowerCounters);
        Assert.Equal(library, player.Library.ToArray());
        Assert.Empty(player.PlayableExile);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Cast_SparseIterationWithShortLibrary_FillsHandThenBottomBeforeExile(int remaining)
    {
        var player = Player(GoldfishCardRules.Default, Spell(Iteration, 0) with { Types = CardType.Sorcery });
        player.MillFromTop(player.Library.Length - remaining);
        int top = player.TopCard;
        Assert.True(player.Cast(1));
        Assert.Equal(remaining > 0, player.Hand.Contains(top));
        Assert.Equal(remaining >= 2 ? 1 : 0, player.Library.Length);
        if (remaining >= 2)
        {
            Assert.Equal(60, player.TopCard);
        }
        if (remaining == 3)
        {
            Assert.Equal(59, Assert.Single(player.PlayableExile));
            player.BeginTurnState();
        }
        Assert.Empty(player.PlayableExile);
    }

    [Theory]
    [InlineData("Draw a card. " + LocalLine)]
    [InlineData(LocalLine + " Draw a card.")]
    [InlineData("Proliferate. Look at the top four cards of your library.")]
    public void Profile_LocalSelectionWithOtherGenericOwnership_RejectsTransfer(string text)
    {
        var rules = ReadLocal(text);
        Assert.Throws<InvalidDataException>(() => Printed(Local, rules, text));
    }

    [Fact]
    public void Profile_LocalSelectionWithoutProliferate_RejectsPartialOwnership()
    {
        var rules = ReadLocal(proliferate: false);
        Assert.Throws<InvalidDataException>(() => Printed(Local, rules));
    }

    [Fact]
    public void Profile_DisabledAuguryWithChangedText_RetainsGenericProliferate()
    {
        var rules = LocalRules("""{"card":"Experimental Augury","enabled":false}""");
        var changed = Printed(Augury, rules, AuguryLine.Replace("three", "four"));
        Assert.Empty(changed.Rules);
        Assert.Equal(EffectKind.Proliferate, Assert.Single(changed.Effects).Kind);
    }

    [Theory]
    [InlineData("1", "any", "bottom", 2)]
    [InlineData("2", "any", "bottom", 3)]
    [InlineData("1", "any", "bottomRandom", 3)]
    [InlineData("1", "artifact", "bottom", 3)]
    public void Load_InvalidExileSelection_RejectsAction(string exile, string find, string rest, int count)
    {
        var selector = find == "any" ? "\"any\"" : """{"types":["artifact"]}""";
        var error = Assert.Throws<InvalidDataException>(() => LocalRules($$"""
            { "card":"Local Discovery", "note":"Invalid selection.",
              "rules":[{ "when":"spellResolution", "line":"{{LocalLine}}", "do":[
                { "action":"lookAtTop", "count":{{count}}, "find":{{selector}}, "pick":"first",
                  "take":1, "exileToPlay":{{exile}}, "rest":"{{rest}}" }
              ] }] }
            """));
        Assert.Contains("exileToPlay", error.Message);
    }

    private static GoldfishCardRules ReadLocal(string text = LocalLine, bool proliferate = true)
    {
        string followup = proliferate ? """, { "action":"proliferate" }""" : "";
        return LocalRules($$"""
            { "card":"Local Discovery", "note":"Choose, exile and proliferate.",
              "rules":[{ "when":"spellResolution", "line":"{{text}}", "do":[
                { "action":"lookAtTop", "count":4, "find":"any", "pick":"first", "take":1, "exileToPlay":1, "rest":"bottom" }
                {{followup}}
              ] }] }
            """);
    }

    private static GoldfishCard Printed(string name, GoldfishCardRules rules, string? text = null)
    {
        var source = name switch
        {
            Augury => Card(name, "Instant", text ?? AuguryLine, "{1}{U}", 2),
            Iteration => Card(name, "Sorcery", IterationLine, "{U}{R}", 2),
            _ => Card(name, "Sorcery", text ?? LocalLine, "{U}{R}", 2),
        };
        var deck = GoldfishCardProfiler.Profile([
            new DeckCardEntry { Card = Card("Captain", "Legendary Creature", ""), Quantity = 1, IsCommander = true },
            new DeckCardEntry { Card = source, Quantity = 1 },
            new DeckCardEntry { Card = Card("Filler", "Artifact", ""), Quantity = 59 },
        ], cardRules: rules);
        return Assert.Single(deck.Library, card => card.Name == name);
    }

    private static GoldfishPlayer Player(GoldfishCardRules rules, GoldfishCard spell)
    {
        var deck = Deck([Blank], [spell, TableTestDecks.Creature("Test creature", 1)]) with { CardRules = rules };
        var script = new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true };
        var player = new GoldfishGame(deck, null, 1, 0, new GoldfishStatistics(), script).Player!;
        player.Open();
        return player;
    }
}
