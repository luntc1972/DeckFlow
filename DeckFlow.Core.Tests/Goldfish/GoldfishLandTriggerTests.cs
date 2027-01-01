using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishLandTriggerTests
{
    private static readonly GoldfishCard Spring = Land with { Name = "Local Spring", IsBasicLand = false };

    [Fact]
    public void EnterLand_LocalTrigger_GainsLifeEvenWhenForcedTapped()
    {
        var rules = LocalRules("""
            { "card":"Local Spring", "note":"Gain life.", "landTrigger":{
                "when":"enters", "action":"gainLife", "count":2 } }
            """);
        var deck = Deck([Blank], [Spring]) with { CardRules = rules };
        var script = new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true };
        var player = new GoldfishGame(deck, null, 1, 0, new GoldfishStatistics(), script).Player!;
        player.Open();
        double life = player.Driver.Life;

        Assert.True(player.Hand.Remove(1));
        player.EnterLand(1, forceTapped: true);
        Assert.True(Assert.Single(player.Board).Tapped);
        Assert.Equal(life + 2, player.Driver.Life);
    }

    [Fact]
    public void PlayLand_StackPilot_ResolvesGainBeforeNextDecision()
    {
        double? beforeResolution = null;
        OnTable(true, GoldfishCardRules.Default, Spring with { Name = "Earth, Sector 001" }, player =>
        {
            player.Hand.RemoveAll(id => id != 1);
            Assert.Equal(1, Assert.Single(player.Hand));
            double life = player.Driver.Life;

            Assert.True(player.Policy.PlayLand());

            Assert.Equal(life, beforeResolution);
            Assert.Equal(life + 1, player.Driver.Life);
        }, player => beforeResolution ??= player.Driver.Life);
    }

    [Theory]
    [InlineData(false, "Local Spring", 2)]
    [InlineData(true, "Local Spring", 2)]
    [InlineData(false, "Earth, Sector 001", 1)]
    [InlineData(true, "Earth, Sector 001", 1)]
    public void EnterLand_GainLife_WaitsForPriorityAndSurvivesSourceRemoval(bool stack, string name, int gain)
    {
        var rules = name == Spring.Name
            ? LocalRules("""
                { "card":"Local Spring", "note":"Gain life.", "landTrigger":{
                    "when":"enters", "action":"gainLife", "count":2 } }
                """)
            : GoldfishCardRules.Default;
        bool removed = false;
        double life = 0;
        OnTable(stack, rules, Spring with { Name = name }, player =>
        {
            life = player.Driver.Life;
            Place(player, 1);
            Assert.Equal(stack, removed);
            Assert.Equal(life + gain, player.Driver.Life);
        }, player =>
        {
            if (!removed)
            {
                Assert.Equal(life, player.Driver.Life);
                removed = true;
                player.Remove(Assert.Single(player.Board));
            }
        });
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    public void EnterLand_CombinedRule_GainsLifeOnlyWhenActuallyUntapped(bool stack, bool hasLand, bool forceTapped)
    {
        var rules = LocalRules("""
            { "card":"Local Spring", "note":"Gain life if untapped.",
              "landEntry":{ "condition":"minimumLands", "count":1 },
              "landTrigger":{ "when":"entersUntapped", "action":"gainLife", "count":3 } }
            """);
        OnTable(stack, rules, Spring, player =>
        {
            if (hasLand)
            {
                Place(player, 2);
            }
            double life = player.Driver.Life;
            Place(player, 1, forceTapped);
            bool tapped = !hasLand || forceTapped;
            Assert.Equal(tapped, player.Board[^1].Tapped);
            Assert.Equal(tapped ? life : life + 3, player.Driver.Life);
        });
    }

    [Theory]
    [InlineData(false, "Temple of Mystery", "scry")]
    [InlineData(true, "Temple of Mystery", "scry")]
    [InlineData(false, "Shadowy Backstreet", "surveil")]
    [InlineData(true, "Shadowy Backstreet", "surveil")]
    [InlineData(false, "Local Spring", "scry")]
    [InlineData(true, "Local Spring", "scry")]
    [InlineData(false, "Local Spring", "surveil")]
    [InlineData(true, "Local Spring", "surveil")]
    public void EnterLand_TappedLand_OrdersTopCardOnResolution(bool stack, string name, string action)
    {
        var rules = name == Spring.Name
            ? LocalRules($$"""
                { "card":"Local Spring", "note":"Check the top card.",
                  "landTrigger":{ "when":"enters", "action":"{{action}}", "count":1 } }
                """)
            : GoldfishCardRules.Default;
        int top = -1;
        int? observed = null;
        OnTable(stack, rules, Spring with { Name = name }, player =>
        {
            int remaining = player.Library.Length;
            top = player.TopCard;
            int next = player.Library[^2];
            Place(player, 1, forceTapped: true);

            if (stack)
            {
                Assert.Equal(top, observed);
            }
            Assert.Equal(next, player.TopCard);
            if (action == "surveil")
            {
                Assert.Equal(remaining - 1, player.Library.Length);
                Assert.Contains(top, player.Graveyard);
            }
            else
            {
                Assert.Equal(remaining, player.Library.Length);
                Assert.Equal(top, player.Library[0]);
                Assert.DoesNotContain(top, player.Graveyard);
            }
        }, player => observed ??= player.TopCard);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EnterLand_DisabledTemple_SkipsScry(bool stack)
    {
        var rules = LocalRules("""{"card":"Temple of Mystery","enabled":false}""");
        OnTable(stack, rules, Spring with { Name = "Temple of Mystery" }, player =>
        {
            int top = player.TopCard;
            Place(player, 1);
            Assert.Equal(top, player.TopCard);
        });
    }

    [Theory]
    [InlineData(false, false, 1, false, 40, 40, false)]
    [InlineData(true, false, 1, false, 40, 40, false)]
    [InlineData(false, false, 2, false, 40, 42, false)]
    [InlineData(true, false, 2, false, 40, 42, false)]
    [InlineData(false, false, 2, true, 9, 9, true)]
    [InlineData(true, false, 2, true, 9, 9, true)]
    [InlineData(false, false, 2, true, 8, 10, false)]
    [InlineData(true, false, 2, true, 8, 10, false)]
    [InlineData(false, true, 1, false, 40, 40, false)]
    [InlineData(true, true, 1, false, 40, 40, false)]
    public void EnterLand_FederationOutpost_ChoosesOneModeWithBothRulesEnabled(
        bool stack, bool disabled, int others, bool descend, int life, int expectedLife, bool surveil)
    {
        var rules = disabled
            ? LocalRules("""{"card":"Federation Outpost","enabled":false}""")
            : GoldfishCardRules.Default;
        OnTable(stack, rules, Spring with { Name = "Federation Outpost" }, player =>
        {
            for (int id = 2; id <= others + 1; id++)
            {
                Place(player, id);
            }
            ((TableGame.Seat)player.Driver).Life = life;
            int top = player.TopCard;
            Assert.Equal(descend, player.DescendShortfall > 0);
            Place(player, 1);

            Assert.Equal(!disabled && others < 2, player.Board[^1].Tapped);
            Assert.Equal((double)expectedLife, player.Driver.Life);
            Assert.Equal(surveil, player.Graveyard.Contains(top));
            Assert.Equal(surveil, player.TopCard != top);
        }, descend: descend);
    }

    [Theory]
    [InlineData(false, true, 13, 17, false)]
    [InlineData(true, true, 13, 17, false)]
    [InlineData(false, true, 14, 14, true)]
    [InlineData(true, true, 14, 14, true)]
    [InlineData(false, false, 14, 18, false)]
    [InlineData(true, false, 14, 18, false)]
    public void EnterLand_LocalModalTrigger_UsesConfiguredThresholdAndDescend(
        bool stack, bool descend, int life, int expectedLife, bool surveil)
    {
        var rules = LocalRules("""
            { "card":"Moonlit Station", "note":"Gain four or surveil.",
              "landEntry":{ "condition":"minimumLands", "count":1 },
              "landTrigger":{ "when":"entersUntapped", "action":"gainLife", "count":4,
                "onDescendShortfall":{ "action":"surveil", "count":1, "lifeAbove":13 } } }
            """);
        OnTable(stack, rules, Spring with { Name = "Moonlit Station" }, player =>
        {
            Place(player, 2);
            ((TableGame.Seat)player.Driver).Life = life;
            int top = player.TopCard;
            Place(player, 1);

            Assert.False(player.Board[^1].Tapped);
            Assert.Equal((double)expectedLife, player.Driver.Life);
            Assert.Equal(surveil, player.Graveyard.Contains(top));
            Assert.Equal(surveil, player.TopCard != top);
        }, descend: descend);
    }

    [Fact]
    public void Load_OverrideDropsFederationOutpostTrigger_RejectsPartialReplacement()
    {
        var error = Assert.Throws<InvalidDataException>(() => LocalRules("""
            { "card":"Federation Outpost", "note":"Only entry.",
              "landEntry":{ "condition":"minimumLands", "count":2 } }
            """));
        Assert.Contains("landTrigger", error.Message);
    }

    [Theory]
    [InlineData("""{"when":"enters","action":"scry","count":2}""")]
    [InlineData("""{"when":"enters","action":"surveil","count":0}""")]
    [InlineData("""{"when":"enters","action":"gainLife","count":101}""")]
    [InlineData("""{"when":"enters","action":"gainLife","count":0}""")]
    [InlineData("""{"when":"untaps","action":"gainLife","count":1}""")]
    [InlineData("""{"when":"enters","action":"unknown","count":1}""")]
    [InlineData("""{"when":"enters","action":"scry","count":1,"extra":true}""")]
    [InlineData("""{"action":"surveil","count":1}""")]
    [InlineData("""{"when":"enters","action":"surveil"}""")]
    public void Load_InvalidLandTrigger_RejectsDefinition(string trigger)
    {
        var error = Assert.Throws<InvalidDataException>(() => LocalRules($$"""
            { "card":"Local Spring", "note":"Invalid trigger.", "landTrigger":{{trigger}} }
            """));
        Assert.Contains("landTrigger", error.Message);
    }

    private static void Place(GoldfishPlayer player, int id, bool forceTapped = false)
    {
        Assert.True(player.Hand.Remove(id));
        player.EnterLand(id, forceTapped);
        ((TableGame.Seat)player.Driver).Game.StackPilot?.FinishModelAction();
    }

    private static void OnTable(bool stack, GoldfishCardRules rules, GoldfishCard land,
        Action<GoldfishPlayer> check, Action<GoldfishPlayer>? beforePriority = null, bool descend = false)
    {
        var decks = TableTestDecks.Create();
        var payoff = descend
            ? Blank with { Effects = [new Effect(EffectKind.LifeGain, Trigger.Resolution, 1) { MinimumGraveyardPermanents = 8 }] }
            : Blank;
        decks[0] = Deck([Blank], [land, Land, Land, payoff]) with { CardRules = rules };
        GoldfishPlayer? observer = null;
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true },
            stackPilot: stack ? new GoldfishStackPilot
            {
                UseCardModels = true,
                BeforePriority = _ =>
                {
                    if (observer is not null)
                    {
                        beforePriority?.Invoke(observer);
                    }
                },
            } : null);

        bool checkedEntry = false;
        game.Run(default, active =>
        {
            if (game.Turn == 1)
            {
                observer = active.Player;
                check(active.Player);
                observer = null;
                checkedEntry = true;
            }
        });
        Assert.True(checkedEntry);
    }
}
