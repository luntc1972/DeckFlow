using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Exercises scratch payments where one artifact can fund different mana abilities.</summary>
public sealed class GoldfishManaForecastTests
{
    private static readonly GoldfishCard Merchant = GoldfishMerchantTests.ProfileMerchant(GoldfishCardRules.Default);
    private static readonly GoldfishCard Ritual = new()
    {
        Name = "Test ritual",
        Types = CardType.Instant,
        CastingCost = Pips(ManaColor.Black),
        RitualMana = new Mana(ManaColor.Black, 3),
    };

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void PlanRituals_AdditionalTapCost_ExcludesCreatureFromLaterGroup(int foods)
    {
        var drum = Blank with { Name = "Springleaf Drum", IsPermanent = true, Types = CardType.Artifact };
        var player = Player(false, Ritual, drum, food: foods);
        foreach (var creature in player.Board.Where(p => p.Creature))
        {
            player.Tap(creature);
        }
        var ration = Assert.Single(Profile(Card("Ration", "Artifact Creature — Food", "", "{1}", 1) with
        {
            Power = "1",
            Toughness = "1",
        }).Library, c => c.Name == "Ration");
        var helper = new GoldfishPlayer.Permanent(ration, 6, 0, false, false, 1);
        player.Board.Add(helper);

        var target = Pips(ManaColor.Black, ManaColor.Black, ManaColor.Black, ManaColor.Red);
        var plan = player.Mana.PlanRituals(target);
        Assert.False(helper.Tapped);
        if (foods == 1)
        {
            Assert.Null(plan);
            Assert.Contains(3, player.Hand);
            return;
        }
        Assert.NotNull(plan);
        Assert.True(player.Mana.CastRituals(plan));
        Assert.True(helper.Tapped);
        Assert.True(player.Mana.Pay(target));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PlanRituals_GenericSeedUsesFirstGreenSource_OnlyPromisesAnIntactPair(bool forestFirst)
    {
        var ritual = Ritual with
        {
            Name = "Cabal Ritual",
            CastingCost = new Cost { Generic = 1, Symbols = [new Symbol(ManaColor.Black)] },
        };
        var player = Player(false, ritual, food: forestFirst ? 0 : 2);
        var swamp = new GoldfishCard { Name = "Swamp", IsLand = true, LandMana = new Mana(ManaColor.Black, 1) };
        var forest = new GoldfishCard { Name = "Forest", IsLand = true, LandMana = new Mana(ManaColor.Green, 1) };
        player.Board.Add(new GoldfishPlayer.Permanent(swamp, 5, 0, true, false, 0));
        player.Board.Add(new GoldfishPlayer.Permanent(forest, 6, 0, true, false, 0));
        if (forestFirst)
        {
            player.MakeTokens(GoldfishTokenType.Food, 2);
        }

        var target = Pips(ManaColor.Black, ManaColor.Black, ManaColor.Black, ManaColor.Red);
        var plan = player.Mana.PlanRituals(target);
        AssertUnchanged(player, 4);
        if (!forestFirst)
        {
            Assert.Null(plan);
            return;
        }

        Assert.Equal(new[] { 3 }, plan);
        Assert.True(player.Mana.CastRituals(plan!));
        Assert.True(player.Mana.Pay(target));
        Assert.Equal(0, player.Mana.Available);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void PlanRituals_TwoRituals_ReusesFloatingManaButNotTappedFood(int food)
    {
        var second = Ritual with { Name = "Second ritual", CastingCost = Pips(ManaColor.Black, ManaColor.Black) };
        var player = Player(false, Ritual, food: food, second: second);
        var target = Pips(ManaColor.Black, ManaColor.Black, ManaColor.Black, ManaColor.Black, ManaColor.Red);

        var plan = player.Mana.PlanRituals(target);
        Assert.Equal(new[] { 3, 5 }, player.Hand);
        Assert.Equal(food, player.Mana.Available);
        Assert.All(player.Board, permanent => Assert.False(permanent.Tapped));
        if (food == 2)
        {
            Assert.Null(plan);
            return;
        }

        Assert.Equal(new[] { 3, 5 }, plan);
        Assert.True(player.Mana.CastRituals(plan!));
        Assert.True(player.Mana.Pay(target));
        Assert.Equal(0, player.Mana.Available);
    }

    [Fact]
    public void PlanRituals_GenericTarget_StillTriesGroupForColoredRitual()
    {
        var player = Player(false, Ritual);
        var target = new Cost { Generic = 3 };

        var plan = player.Mana.PlanRituals(target);
        Assert.Equal(new[] { 3 }, plan);
        AssertUnchanged(player, 2);
        Assert.True(player.Mana.CastRituals(plan!));
        Assert.True(player.Mana.Pay(target));
        Assert.Equal(0, player.Mana.Available);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PlanRituals_CompetingFoodPaysSeedAndFollowup_RequiresTwoPairs(bool blue)
    {
        var player = Player(blue, Ritual);
        var target = Pips(ManaColor.Black, ManaColor.Black, ManaColor.Black, ManaColor.Red);

        Assert.Null(player.Mana.PlanRituals(target));
        AssertUnchanged(player, 2);
        player.MakeTokens(GoldfishTokenType.Food, 2);
        Assert.Null(player.Mana.PlanRituals(Pips(ManaColor.Red)));
        var plan = player.Mana.PlanRituals(target);
        Assert.Equal(new[] { 3 }, plan);
        AssertUnchanged(player, 4);
        Assert.True(player.Mana.CastRituals(plan!));
        Assert.True(player.Mana.Pay(target));
        Assert.Equal(0, player.Mana.Available);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CanPayAfterDiscardMana_GroupPaysOnlyRed_DoesNotAlsoFundReserve(bool blue)
    {
        var skirge = Profile(Card("Skirge Familiar", "Creature", "Discard a card: Add {B}.", "{4}{B}", 5)).Library[0];
        var player = Player(blue, Blank, skirge);
        var target = Pips(ManaColor.Red, ManaColor.Black);

        Assert.False(player.Mana.CanPayAfterDiscardMana(Pips(ManaColor.Red)));
        Assert.False(player.Mana.CanPayAfterDiscardMana(target, reserve: Pips(blue ? ManaColor.Blue : ManaColor.Green)));
        Assert.True(player.Mana.CanPayAfterDiscardMana(target));
        AssertUnchanged(player, 2);
        Assert.True(player.Mana.TryActivateDiscardManaFor(target));
        Assert.True(player.Mana.Pay(target));
        Assert.Equal(0, player.Mana.Available);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CanPayAfterDiscardMana_GroupFundsWitchSeed_OnlyAnotherPairPaysForRed(bool blue)
    {
        var witch = Profile(Card("Bog Witch", "Creature", "{B}, {T}, Discard a card: Add {B}{B}{B}.", "{2}{B}", 3)).Library[0];
        var player = Player(blue, Blank, witch with { HasHaste = true });
        var target = Pips(ManaColor.Black, ManaColor.Black, ManaColor.Black, ManaColor.Red);

        Assert.False(player.Mana.TryActivateDiscardManaFor(target));
        AssertUnchanged(player, 2);
        player.MakeTokens(GoldfishTokenType.Food, 2);
        Assert.True(player.Mana.CanPayAfterDiscardMana(target));
        AssertUnchanged(player, 4);
        Assert.True(player.Mana.TryActivateDiscardManaFor(target));
        Assert.True(player.Mana.Pay(target));
        Assert.Equal(0, player.Mana.Available);
    }

    private static Cost Pips(params ManaColor[] colors) =>
        new() { Symbols = colors.Select(color => new Symbol(color)).ToArray() };

    private static GoldfishPlayer Player(bool blue, GoldfishCard hand, GoldfishCard? source = null,
        int food = 2, GoldfishCard? second = null)
    {
        var grant = blue
            ? Profile(Card("Mana fixture", "Creature", "Tap an untapped artifact you control: Add {U}.", "{2}{U}{U}", 4)).Library[0]
            : GoldfishJaheiraTests.Jaheira;
        var script = new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true };
        var deck = Deck([Blank], [Merchant, grant, hand, source ?? Blank, second ?? Blank]);
        var player = new GoldfishGame(deck, null, 1, 0, new GoldfishStatistics(), script).Player!;
        player.Open();
        player.Hand.Clear();
        player.Hand.Add(3);
        if (second is not null)
        {
            player.Hand.Add(5);
        }
        player.Resolve(1);
        player.Resolve(2);
        if (source is not null)
        {
            player.Resolve(4);
        }
        player.MakeTokens(GoldfishTokenType.Food, food);
        return player;
    }

    private static void AssertUnchanged(GoldfishPlayer player, int available)
    {
        Assert.Equal(new[] { 3 }, player.Hand);
        Assert.Equal(available, player.Mana.Available);
        Assert.All(player.Board, permanent => Assert.False(permanent.Tapped));
    }
}
