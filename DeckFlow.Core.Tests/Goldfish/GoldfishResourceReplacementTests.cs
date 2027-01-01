using DeckFlow.Core.Goldfish;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishResourceReplacementTests
{
    private const string Academy = "Academy Manufactor";
    private const string OneEach = "If you would create a Clue, Food, or Treasure token, instead create one of each.";
    private const string Double = "If you would create a Food token, instead create a Food token and a Treasure token.";
    private const string Batch = "If one or more tokens would be created under your control, those tokens plus an additional Food token are created instead.";
    private const string Pump = "The Third Doctor gets +1/+1 for each noncreature token you control.";
    private const string Preference = "When The Third Doctor enters, create your choice of a Clue token, a Food token, or a Treasure token.";
    private const string Swap = """
        {"card":"Kitchen","note":"Create two resources instead.","abilities":[
          {"line":"If you would create a Food token, instead create a Food token and a Treasure token.",
           "requires":"creature","when":"continuous","kind":"replaceTokens","scope":"each","from":["food"],
           "to":["food","treasure"],"order":15}]}
        """;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MakeTokens_AppliesEachSourceOnceInRuleOrder_IndependentOfBoardOrder(bool reversed)
    {
        var cards = new[]
        {
            Read(Academy, OneEach, artifact: true), Read("Assembly", OneEach, artifact: true),
            Read("Bilbo, Fellow Conspirator", Double), Read("Peregrin Took", Batch + "\nSacrifice three Foods: Draw a card."),
        };
        var player = Open(reversed ? cards.Reverse().ToArray() : cards);
        player.MakeTokens(GoldfishTokenType.Clue, 2, tapped: true);
        Assert.Equal(9, player.ResourceTokenCount(GoldfishTokenType.Clue));
        Assert.Equal(9, player.ResourceTokenCount(GoldfishTokenType.Food));
        Assert.Equal(18, player.ResourceTokenCount(GoldfishTokenType.Treasure));
        Assert.Equal(36, player.Board.Count(p => p.ResourceToken is not null && p.Tapped));
    }

    [Fact]
    public void MakeTokens_PriorityMovesFoodReplacementBeforeExpansion()
    {
        var rules = LocalRules(Swap);
        var player = Open([Read(Academy, OneEach, artifact: true), Read("Kitchen", Double, rules)], rules);
        player.MakeTokens(GoldfishTokenType.Food, 2);
        Assert.Equal(4, player.ResourceTokenCount(GoldfishTokenType.Clue));
        Assert.Equal(4, player.ResourceTokenCount(GoldfishTokenType.Food));
        Assert.Equal(4, player.ResourceTokenCount(GoldfishTokenType.Treasure));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MakeTokens_DisabledOrStaleSource_DoesNotExpand(bool disabled)
    {
        var rules = disabled ? LocalRules("""{"card":"Academy Manufactor","enabled":false}""") : GoldfishCardRules.Default;
        var source = Read(Academy, disabled ? OneEach : OneEach + " Draw a card.", rules, artifact: true);
        var player = Open([source], rules);
        player.MakeTokens(GoldfishTokenType.Food, 1);
        Assert.Equal(0, player.ResourceTokenCount(GoldfishTokenType.Clue));
        Assert.Equal(1, player.ResourceTokenCount(GoldfishTokenType.Food));
        Assert.Equal(0, player.ResourceTokenCount(GoldfishTokenType.Treasure));
    }

    [Fact]
    public void MakeTokens_CreatureBatch_AddsOneResourceBeforeApplyingPerTokenRules()
    {
        var rules = LocalRules("""
            {"card":"Donor","note":"Add an extra Treasure.","abilities":[
              {"line":"If one or more tokens would be created under your control, those tokens plus an additional Treasure token are created instead.",
               "requires":"creature","when":"continuous","kind":"replaceTokens","scope":"batch","to":["treasure"],"order":10}]}
            """);
        var donor = Read("Donor", Batch.Replace("Food", "Treasure"), rules);
        var player = Open([donor, Read(Academy, OneEach, artifact: true)], rules);
        GoldfishEffects.ApplyEffect(player, new Effect(EffectKind.Tokens, Trigger.Resolution, 3) { TokenPower = 1 }, null);
        Assert.Equal(1, player.ResourceTokenCount(GoldfishTokenType.Clue));
        Assert.Equal(1, player.ResourceTokenCount(GoldfishTokenType.Food));
        Assert.Equal(1, player.ResourceTokenCount(GoldfishTokenType.Treasure));
    }

    [Fact]
    public void Investigate_AdditionalResourcesPerEvent_StopsWhenSourceLeaves()
    {
        var player = Open([Read("Peregrin Took", Batch + "\nSacrifice three Foods: Draw a card.")]);
        var source = Assert.Single(player.Board);
        player.Investigate(3);
        Assert.Equal(3, player.ResourceTokenCount(GoldfishTokenType.Food));
        player.Remove(source);
        player.Investigate(2);
        Assert.Equal(3, player.ResourceTokenCount(GoldfishTokenType.Food));
        Assert.Equal(5, player.ResourceTokenCount(GoldfishTokenType.Clue));
    }

    [Fact]
    public void BoardStats_TokenPump_MatchesDirectPowerAndToughness()
    {
        var player = Open([Read("The Third Doctor", Pump + "\n" + Preference)]);
        var source = Assert.Single(player.Board);
        player.MakeTokens(GoldfishTokenType.Food, 3);
        var stats = new GoldfishEffects.BoardStats(player);
        Assert.Equal(5, GoldfishEffects.Power(player, source));
        Assert.Equal(5, stats.Power(source));
        Assert.Equal(GoldfishEffects.Toughness(player, source), stats.Toughness(source));
    }

    [Fact]
    public void Resolve_OrderedResourceChoice_UsesConfiguredFallback()
    {
        var rules = LocalRules("""
            {"card":"Chooser","note":"Choose a resource.","abilities":[
              {"line":"When Chooser enters, create your choice of a Clue token, a Food token, or a Treasure token.",
               "requires":"creature","when":"enters","kind":"chooseResource","count":1,
               "choices":[{"token":"treasure","minMana":3},{"token":"clue","emptyHand":true},{"token":"food"}]}]}
            """);
        var source = Read("Chooser", Preference.Replace("The Third Doctor", "Chooser"), rules);
        var player = Open([source], rules);
        GoldfishEffects.ApplyEffect(player, Assert.Single(source.Effects), Assert.Single(player.Board));
        Assert.Equal(1, player.ResourceTokenCount(GoldfishTokenType.Food));
        player.Hand.Clear();
        GoldfishEffects.ApplyEffect(player, Assert.Single(source.Effects), player.Board[0]);
        Assert.Equal(1, player.ResourceTokenCount(GoldfishTokenType.Clue));
        player.Mana.Float(new Mana(ManaColor.White, 3));
        GoldfishEffects.ApplyEffect(player, Assert.Single(source.Effects), player.Board[0]);
        Assert.Equal(1, player.ResourceTokenCount(GoldfishTokenType.Treasure));
    }

    [Theory]
    [InlineData("15", "0")]
    [InlineData("\"from\":[\"food\"]", "\"from\":[\"clue\"]")]
    [InlineData("\"food\",\"treasure\"", "\"food\",\"food\"")]
    [InlineData("\"food\",\"treasure\"", "\"food\",\"blood\"")]
    [InlineData("\"scope\":\"each\"", "\"scope\":\"batch\"")]
    public void ReplaceTokens_IncompatibleRule_RejectsAtLoad(string before, string after) =>
        Assert.Throws<InvalidDataException>(() => LocalRules(Swap.Replace(before, after)));

    private static GoldfishCard Read(string name, string text, GoldfishCardRules? rules = null, bool artifact = false)
    {
        var fact = Card(name, artifact ? "Artifact Creature" : "Creature", text, "{2}", 2)
            with
        {
            Power = "2",
            Toughness = "3",
        };
        var (_, cards) = GoldfishCardProfiler.ProfileCards([new DeckCardEntry { Card = fact, Quantity = 1 }],
            rules ?? GoldfishCardRules.Default);
        return Assert.Single(cards);
    }

    private static GoldfishPlayer Open(GoldfishCard[] cards, GoldfishCardRules? rules = null)
    {
        var deck = Deck([Blank], cards) with { CardRules = rules ?? GoldfishCardRules.Default };
        var player = new GoldfishGame(deck, null, 1, 0, new GoldfishStatistics(),
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }).Player!;
        player.Open();
        for (int i = 0; i < cards.Length; i++)
        {
            player.Board.Add(new GoldfishPlayer.Permanent(cards[i], i + 1, 0, false, false, 2, 0));
        }
        return player;
    }
}
