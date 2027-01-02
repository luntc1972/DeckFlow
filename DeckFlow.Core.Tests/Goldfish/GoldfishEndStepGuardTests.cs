using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishEndStepGuardTests
{
    private const string Prefix = "At the beginning of your end step, ";

    [Theory]
    [InlineData("if you control a Swamp, this enchantment deals 2 damage to each opponent.")]
    [InlineData("if you control a Demon, scry 1 and draw a card. Draw a card.")]
    [InlineData("you gain 3 life if you control a Swamp.")]
    [InlineData("draw two cards if you control a Demon.")]
    [InlineData("draw a card if you control a creature with the greatest power among creatures on the battlefield.")]
    [InlineData("draw two cards unless you control a Demon.")]
    [InlineData("draw a card for each opponent who drew two or more cards this turn, then create a Treasure token for each opponent who had two or more lands enter the battlefield under their control this turn.")]
    [InlineData("draw a card if you've gained 2 or more life this turn, then create a Treasure token.")]
    [InlineData("if you put a counter on a creature this turn, this enchantment deals 2 damage to each opponent.")]
    [InlineData("if a planeswalker entered the battlefield under your control this turn, this enchantment deals 2 damage to each opponent.")]
    [InlineData("if there are thirty or more counters among artifacts and creatures you control, this artifact deals 10 damage to each opponent.")]
    [InlineData("you may sacrifice a creature. When you do, this enchantment deals 2 damage to each opponent.")]
    [InlineData("you may discard a card. When you do, scry 1 and draw a card.")]
    [InlineData("you may sacrifice an artifact, creature, enchantment, land, or planeswalker. If you do, each opponent may sacrifice a permanent of their choice that shares a card type with it. For each opponent who doesn't, that player loses 2 life and you draw a card.")]
    public void Read_UnsupportedCondition_DoesNotExecuteBarePrefix(string action)
    {
        var card = Read(action);
        Assert.Empty(card.Effects);
        Assert.True(Assert.Single(card.Lines).NeedsReading);
    }

    [Theory]
    [InlineData("draw a card. If you control a Demon, each opponent loses 2 life and you gain 2 life. Otherwise, you lose 2 life.", 1)]
    [InlineData("draw a card, then discard a card. Then if there are fifteen or more artifact cards in your graveyard, target opponent loses the game.", 1)]
    [InlineData("draw two cards. If you control a Demon, scry 1 and draw a card.", 2)]
    [InlineData("draw a card, then create a Treasure token for each opponent who drew two cards.", 1)]
    public void Read_UnknownLaterSentence_PreservesStandaloneDraw(string action, int amount)
    {
        var card = Read(action);
        var effect = Assert.Single(card.Effects);
        Assert.Equal(EffectKind.Draw, effect.Kind);
        Assert.Equal(amount, effect.Amount);
        Assert.Equal(Trigger.EndStep, effect.Trigger);
        Assert.True(Assert.Single(card.Lines).NeedsReading);
    }

    [Fact]
    public void Read_ConditionBelongsToToken_CreatesTokenWithoutApplyingItsAbility()
    {
        var card = Read("create a 1/1 red Goblin creature token with \"This token gets +1/+1 for each artifact you control. Draw a card.\"");
        Assert.Equal(EffectKind.Tokens, Assert.Single(card.Effects).Kind);
    }

    [Fact]
    public void Read_RecognizedGainRider_StillChecksLifeGained()
    {
        var draw = Assert.Single(Read("draw a card if you've gained 3 or more life this turn.").Effects);
        Assert.Equal(3, draw.MinimumLifeGained);
        Assert.Equal(EffectKind.Draw, draw.Kind);
    }

    [Fact]
    public void Effects_SkippedSentence_PreservesRepeatedDrawSpan()
    {
        const string draw = "Draw a card";
        const string text = "Scry 1 if you control a Demon, then " + draw + ". " + draw + ".";
        int start = text.LastIndexOf(draw, StringComparison.Ordinal);
        var effects = GoldfishOracle.Effects([(Trigger.EndStep, text, 0, 0, false)], "Deferred draw", false,
            out var indexes, out var reads, GoldfishCardRules.Default, out _);

        Assert.Equal(EffectKind.Draw, Assert.Single(effects).Kind);
        Assert.Equal(0, Assert.Single(indexes));
        Assert.Equal((start, start + draw.Length), Assert.Single(reads[0]));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PlayOwnTurn_UnmetConditionAndSeparateLifeGain_OnlyActivePlayerGains(bool stack)
    {
        var conditional = Read("if you control a Demon, this enchantment deals 5 damage to each opponent.");
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [conditional, Read("you gain 3 life.", "Benefit")]);
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true },
            stackPilot: stack ? new GoldfishStackPilot { UseCardModels = true } : null);
        int turns = 0;
        game.Run(default, active =>
        {
            if (game.Turn > 2)
            {
                return;
            }
            if (game.Turn == 1)
            {
                foreach (int id in new[] { 1, 2 })
                {
                    Assert.True(active.Player.Hand.Remove(id));
                    active.Player.Resolve(id);
                }
            }
            active.Player.PlayOwnTurn();
            Assert.Equal(43, game.Seats[0].Life);
            Assert.Equal(40, game.Seats[1].Life);
            turns++;
        });
        Assert.Equal(2, turns);
    }

    private static GoldfishCard Read(string action, string name = "Deferred draw") =>
        Profile(Card(name, "Enchantment", Prefix + action, "{1}", 1)).Library.Single(card => card.Name == name);
}
