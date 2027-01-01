using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Exercises Ral engines through the pilot's ordinary cast, draw and main phase paths.</summary>
public sealed class RalCardModelTests
{
    private static readonly GoldfishCard Instant = Spell("Test instant", 0) with { Types = CardType.Instant };

    /// <summary>The copy triggers magecraft but does not add to the cast count.</summary>
    [Fact]
    public void Cast_GalvanicIterationAndMagecraft_TriggersCopiesWithoutExtraCasts()
    {
        Play([Creature("Archmage Emeritus", 2), Creature("Storm-Kiln Artist", 2),
            Instant with { Name = "Galvanic Iteration" }, Instant], player =>
        {
            PutIntoPlay(player, 1);
            PutIntoPlay(player, 2);
            int initialHand = player.Hand.Count;
            Assert.True(player.Cast(3));
            Assert.True(player.Cast(4));
            Assert.Equal(2, player.SpellsCastThisTurn);
            Assert.Equal(3, player.TokenCount(GoldfishTokenType.Treasure));
            Assert.Equal(initialHand + 1, player.Hand.Count);
        });
    }

    /// <summary>Iteration moves three cards off the top, putting one back on the bottom.</summary>
    [Fact]
    public void Cast_ExpressiveIteration_SeparatesHandExileAndLibrary()
    {
        Play([Instant with { Name = "Expressive Iteration" }], player =>
        {
            int initialHand = player.Hand.Count;
            int remaining = player.Library.Length;
            Assert.True(player.Cast(1));
            Assert.Equal(initialHand, player.Hand.Count);
            Assert.Equal(remaining - 2, player.Library.Length);
            Assert.Contains(8, player.Hand);
            Assert.DoesNotContain(8, player.Library.ToArray());
        });
    }

    /// <summary>Drawing twice with Jace spends one loyalty activation and awards one counter.</summary>
    [Fact]
    public void Activate_JaceDrawsSecondCard_UsesLoyaltyOncePerTurn()
    {
        Play([GoldfishLoyaltyTests.ReadStrategist(),
            Creature("Target", 2)], player =>
        {
            PutIntoPlay(player, 1);
            PutIntoPlay(player, 2);
            player.Draw(1);
            int hand = player.Hand.Count;
            player.Policy.Activate();
            player.Policy.Activate();
            Assert.Equal(hand + 1, player.Hand.Count);
            Assert.Equal(5, player.Board[0].LoyaltyCounters);
            Assert.Equal(1, player.Board[1].PowerCounters);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_ConfiguredNextSpellCopy_UsesNextSpellOnce(bool stack)
    {
        const string line = "When you next cast an instant or sorcery spell this turn, copy that spell. You may choose new targets for the copy.";
        var effect = Read("Repeat once", line, "copyNextSpell");
        var draw = Instant with { Effects = [new Effect(EffectKind.Draw, Trigger.Resolution, 1)] };
        Play([effect, draw, draw], player =>
        {
            int remaining = player.Library.Length;
            Assert.True(player.Cast(1));
            Assert.True(player.Cast(2));
            Assert.True(player.Cast(3));
            Assert.Equal(remaining - 3, player.Library.Length);
            Assert.Equal(3, player.SpellsCastThisTurn);
        }, stack);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_ConfiguredBottomAndDraw_KeepsOneLandAndDrawsAnExtraCard(bool stack)
    {
        const string line = "Put any number of cards from your hand on the bottom of your library, then draw that many cards plus one.";
        var effect = Read("Refresh", line, "bottomAndDraw");
        Play([effect, Land, Land, Land], player =>
        {
            int hand = player.Hand.Count;
            Assert.True(player.Cast(1));
            Assert.Contains(2, player.Hand);
            Assert.DoesNotContain(3, player.Hand);
            Assert.DoesNotContain(4, player.Hand);
            Assert.Equal(hand, player.Hand.Count);
        }, stack);
    }

    [Theory]
    [InlineData("Galvanic Iteration", "When you next cast an instant or sorcery spell this turn, copy that spell. You may choose new targets for the copy.")]
    [InlineData("Valakut Awakening // Valakut Stoneforge", "Put any number of cards from your hand on the bottom of your library, then draw that many cards plus one.")]
    public void Profile_SpellReplacement_OnlyMatchesEnabledPrintedLine(string name, string text)
    {
        var disabled = GoldfishMerchantTests.LocalRules($$"""{"card":"{{name}}","enabled":false}""");
        Assert.Single(Profile(name, text, GoldfishCardRules.Default).Rules);
        Assert.Empty(Profile(name, text, disabled).Rules);
        Assert.Empty(Profile(name, "Gain 1 life.", GoldfishCardRules.Default).Rules);
    }

    [Theory]
    [InlineData("copyNextSpell")]
    [InlineData("bottomAndDraw")]
    public void Read_UnrelatedPrintedInstruction_RejectsLocalSpell(string action)
    {
        Assert.Throws<InvalidDataException>(() => Read("Mismatch", "Name a card.", action));
    }

    private static GoldfishCard Read(string name, string line, string operation)
    {
        var rules = GoldfishMerchantTests.LocalRules($$"""
            {"card":"{{name}}","note":"Alternate spell name.","rules":[
              {"line":"{{line}}","when":"spellResolution","do":[{"action":"{{operation}}"}]}]}
            """);
        return Profile(name, line, rules);
    }

    private static GoldfishCard Profile(string name, string line, GoldfishCardRules rules)
    {
        var card = GoldfishCardProfilerTests.Card(name, "Instant", line);
        if (name == "Valakut Awakening // Valakut Stoneforge")
        {
            card = GoldfishCardProfilerTests.Card(name, "Instant // Land", "", "{2}{R}", 3) with
            {
                Layout = "modal_dfc",
                ProducedMana = ["R"],
                CardFaces =
                [
                    new() { Name = "Valakut Awakening", TypeLine = "Instant", ManaCost = "{2}{R}", OracleText = line },
                    new() { Name = "Valakut Stoneforge", TypeLine = "Land", OracleText = "This land enters tapped.\n{T}: Add {R}." },
                ],
            };
        }
        var (_, cards) = GoldfishCardProfiler.ProfileCards([
            new DeckFlow.Core.Manabase.DeckCardEntry { Card = card, Quantity = 1 },
        ], rules);
        return Assert.Single(cards);
    }

    /// <summary>A fixed opening hand gives each library card a deterministic id.</summary>
    private static void Play(GoldfishCard[] cards, Action<GoldfishPlayer> check, bool stack = false)
    {
        var decks = Create();
        decks[2] = Deck([Blank], cards);
        TableGame game = new(decks, 7, 0, [2, 0, 3, 1], new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true },
            stackPilot: stack ? new GoldfishStackPilot { UseCardModels = true } : null);
        bool ran = false;
        game.Run(default, seat =>
        {
            if (game.Turn == 1)
            {
                check(seat.Player);
                ran = true;
            }
        });
        Assert.True(ran);
    }

    /// <summary>Sets up a permanent without counting a cast.</summary>
    private static void PutIntoPlay(GoldfishPlayer player, int id)
    {
        Assert.True(player.Hand.Remove(id));
        player.Resolve(id);
    }
}
