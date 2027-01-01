using DeckFlow.Core.Goldfish;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Exercises land activation ownership, costs, restrictions and timing.</summary>
public sealed class GoldfishLandActivationTests
{
    private const string Shire = "The Shire";
    private const string CreateFood = "{1}{G}, {T}, Tap an untapped creature you control: Create a Food token.";
    private const string Scry = "{1}{U}, {T}: Scry 2. Activate only if you control a legendary creature.";
    private const string ReturnArtifact = "{1}{U}, {T}: Put target artifact card from your graveyard on top of your library.";
    private const string Proliferate = "{4}, {T}: Proliferate.";
    private static GoldfishCard Hero => Creature("Helper", 1) with { IsLegendary = true };
    private static GoldfishCard Relic => Blank with { Name = "Relic", Types = CardType.Artifact, IsPermanent = true };

    [Theory]
    [InlineData(Shire, CreateFood)]
    [InlineData("Rivendell", Scry)]
    [InlineData("Academy Ruins", ReturnArtifact)]
    public void Profile_SupportedLine_ClaimsOnlyExactEnabledText(string name, string line)
    {
        var card = Read(name, line, GoldfishCardRules.Default);
        Assert.Equal(GoldfishLineStatus.Read, Assert.Single(card.Lines).Status);
        Assert.Empty(card.Effects);
        var disabled = LocalRules($$"""{"card":"{{name}}","enabled":false}""");
        Assert.Equal(GoldfishLineStatus.Unread, Assert.Single(Read(name, line, disabled).Lines).Status);
        var changed = Read(name, line.Replace("{1}", "{3}"), GoldfishCardRules.Default);
        Assert.Equal(GoldfishLineStatus.Unread, Assert.Single(changed.Lines).Status);
    }

    [Fact]
    public void Load_OverrideMissingActivation_RejectsPartialReplacement()
    {
        var error = Assert.Throws<InvalidDataException>(() => LocalRules("""
            {"card":"The Shire","note":"Entry only.","landEntry":{"condition":"legendaryCreature"}}
            """));
        Assert.Contains("landActivation", error.Message);
    }

    [Fact]
    public void Profile_ActivationOverridesGenericEffect_RejectsSecondOwner()
    {
        var rules = LocalRules($$"""
            {"card":"Second Site","note":"Conflicting activation.","landActivation":{
              "line":"{{Proliferate}}","cost":"{4}","tap":true,"action":"scry","count":1} }
            """);
        var error = Assert.Throws<InvalidDataException>(() => Read("Second Site", Proliferate, rules));
        Assert.Contains("landActivation.line", error.Message);
    }

    [Fact]
    public void Activate_OverrideWithNewCostAndAmount_UsesTheCompleteReplacement()
    {
        const string line = "{2}{G}, {T}: Scry 3. Activate only if you control a legendary creature.";
        var rules = LocalRules($$"""
            {"card":"Rivendell","note":"Updated costs.","landEntry":{"condition":"legendaryCreature"},
              "landActivation":{"line":"{{line}}","cost":"{2}{G}","tap":true,
              "condition":"legendaryCreature","action":"scry","count":3} }
            """);
        var player = Open(rules, Read("Rivendell", line, rules), Hero);
        Deploy(player, 2);
        Place(player);
        int top = player.TopCard;
        player.Mana.Float(new Mana(ManaColor.Blue, 2));
        player.Policy.Activate();
        Assert.False(player.Board[1].Tapped);
        player.Mana.Float(new Mana(ManaColor.Green, 1));
        player.Policy.Activate();
        Assert.True(player.Board[1].Tapped);
        Assert.Equal(top + 3, player.TopCard);
    }

    [Theory]
    [InlineData("Karn's Bastion")]
    [InlineData("Test Proliferator")]
    public void Activate_ProliferatingLand_UsesOnlyGenericActivation(string name)
    {
        var source = Read(name, Proliferate, GoldfishCardRules.Default);
        Assert.Equal(EffectKind.Proliferate, Assert.Single(source.Effects).Kind);
        var player = Open(GoldfishCardRules.Default, source, Hero);
        Deploy(player, 2);
        var hero = Assert.Single(player.Board);
        hero.PowerCounters = 1;
        Place(player);
        player.Mana.Float(new Mana(ManaColor.Colorless, 8));
        player.Policy.Activate();
        Assert.True(player.Board[1].Tapped);
        Assert.Equal(2, hero.PowerCounters);
        Assert.Equal(4, player.Mana.Available);
    }

    [Fact]
    public void Activate_CopyWithExtraTapCost_UsesSickHelperAndExcludesBothTapCosts()
    {
        const string name = "Community Farm";
        const string line = "{1}{G}, {T}, Tap an untapped creature you control: Create two Food tokens.";
        var rules = LocalRules($$"""
            {"card":"{{name}}","note":"Food activation.","landActivation":{
              "line":"{{line}}","cost":"{1}{G}","tap":true,"tapCreature":true,"action":"createToken","token":"food","count":2} }
            """);
        var helper = Hero with { PermanentMana = new Mana(ManaColor.Green, 1) };
        var player = Open(rules, Read(name, line, rules), helper);
        Deploy(player, 2);
        Place(player);
        Assert.False(player.Ready(player.Board[0]));
        player.Mana.Float(new Mana(ManaColor.Green, 1));
        player.Policy.Activate();
        Assert.All(player.Board, source => Assert.False(source.Tapped));
        Assert.Equal(0, player.ResourceTokenCount(GoldfishTokenType.Food));
        player.Mana.Float(new Mana(ManaColor.Green, 1));
        player.Policy.Activate();
        Assert.All(player.Board, source => Assert.True(source.Tapped));
        Assert.Equal(2, player.ResourceTokenCount(GoldfishTokenType.Food));
    }

    [Fact]
    public void Activate_ShireWithCreatureToken_AsksOtherTokensForGreen()
    {
        var player = Open(GoldfishCardRules.Default, Land with { Name = Shire }, GoldfishJaheiraTests.Jaheira);
        Deploy(player, 2);
        Place(player);
        player.Tap(player.Board[0]);
        var helper = GoldfishEffects.CreateToken(player, 1);
        player.MakeTokens(GoldfishTokenType.Clue, 2);

        player.Policy.Activate();

        Assert.True(helper.Tapped);
        Assert.All(player.Board.Where(piece => piece.ResourceToken == GoldfishTokenType.Clue), piece => Assert.True(piece.Tapped));
        Assert.Equal(1, player.ResourceTokenCount(GoldfishTokenType.Food));
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public void PayLandActivation_TreasureHelper_NeverSpendsThatTreasure(int count, bool payable)
    {
        var player = Open(GoldfishCardRules.Default, Land with { Name = Shire }, Hero);
        Deploy(player, 2);
        Place(player);
        var source = player.Board[1];
        player.MakeTokens(GoldfishTokenType.Treasure, count, tapped: true);
        var tokens = player.Board.Where(piece => piece.ResourceToken == GoldfishTokenType.Treasure).ToArray();
        foreach (var token in tokens)
        {
            token.Tapped = false;
        }
        var helper = tokens[^1];
        helper.AnimatedBasePower = 1;
        helper.SetFace(helper.Card with { HasHaste = true });
        Assert.True(player.Ready(helper));
        player.Mana.Float(new Mana(ManaColor.Green, 1));
        var choice = new GoldfishPlayer.LandActivationChoice(source, source.Card.LandActivation!, helper, null);

        Assert.Equal(payable, player.PayLandActivation(choice, spend: false));
        Assert.False(helper.Tapped);
        Assert.Equal(count, player.ResourceTokenCount(GoldfishTokenType.Treasure));
        Assert.Equal(payable, player.PayLandActivation(choice, spend: true));
        Assert.Contains(helper, player.Board);
        Assert.Equal(payable, helper.Tapped);
        Assert.Equal(payable, source.Tapped);
        Assert.Equal(1, player.ResourceTokenCount(GoldfishTokenType.Treasure));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(3, true)]
    public void PayLandActivation_FoodHelper_LeavesOtherFoodAvailableForGroupCosts(int count, bool payable)
    {
        var player = Open(GoldfishCardRules.Default, Land with { Name = Shire }, ProfileMerchant(GoldfishCardRules.Default));
        Deploy(player, 2);
        Place(player);
        var source = player.Board[1];
        player.MakeTokens(GoldfishTokenType.Food, count);
        var foods = player.Board.Where(piece => piece.ResourceToken == GoldfishTokenType.Food).ToArray();
        var helper = foods[0];
        helper.AnimatedBasePower = 1;
        player.Mana.Float(new Mana(ManaColor.Colorless, 1));
        var choice = new GoldfishPlayer.LandActivationChoice(source, source.Card.LandActivation!, helper, null);

        Assert.Equal(payable, player.PayLandActivation(choice, spend: true));
        Assert.All(foods, piece => Assert.Equal(payable, piece.Tapped));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PayLandActivation_AdditionalCreatureTap_RequiresASecondToken(bool second)
    {
        var drum = Blank with { Name = "Springleaf Drum", IsPermanent = true, Types = CardType.Artifact };
        var player = Open(GoldfishCardRules.Default, Land with { Name = Shire }, Hero, drum);
        Deploy(player, 2);
        Deploy(player, 3);
        Place(player);
        player.Tap(player.Board[0]);
        var source = player.Board[2];
        var helper = GoldfishEffects.CreateToken(player, 1);
        var other = second ? GoldfishEffects.CreateToken(player, 1) : null;
        player.Mana.Float(new Mana(ManaColor.Colorless, 1));
        var choice = new GoldfishPlayer.LandActivationChoice(source, source.Card.LandActivation!, helper, null);

        Assert.Equal(second, player.PayLandActivation(choice, spend: true));
        Assert.Equal(second, helper.Tapped);
        Assert.Equal(second, player.Board[1].Tapped);
        if (other is not null)
        {
            Assert.True(other.Tapped);
        }
    }

    [Theory]
    [InlineData(3, false)]
    [InlineData(4, true)]
    public void Activate_UnblockableToken_ReservesAttackerAndTapsOtherTokens(int clueCount, bool payable)
    {
        var player = Open(GoldfishCardRules.Default, Land with { Name = "Rogue's Passage" }, GoldfishJaheiraTests.Jaheira);
        Deploy(player, 2);
        Place(player);
        player.Tap(player.Board[0]);
        var attacker = GoldfishEffects.CreateToken(player, 3);
        attacker.SetFace(attacker.Card with { HasHaste = true });
        player.MakeTokens(GoldfishTokenType.Clue, clueCount);

        player.Policy.Activate();

        Assert.Equal(payable, attacker.TemporaryUnblockable);
        Assert.False(attacker.Tapped);
        Assert.All(player.Board.Where(piece => piece.ResourceToken == GoldfishTokenType.Clue), piece => Assert.Equal(payable, piece.Tapped));
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public void PayLandActivation_TokenCopy_ReservesOnlyTheSourceLand(int clueCount, bool payable)
    {
        var player = Open(GoldfishCardRules.Default, Land with { Name = Shire }, GoldfishJaheiraTests.Jaheira);
        Deploy(player, 2);
        Place(player);
        var source = new GoldfishPlayer.Permanent(player.Board[1].Card, -1, player.Driver.Turn, true, false, 0);
        player.Board[1] = source;
        var helper = player.Board[0];
        player.MakeTokens(GoldfishTokenType.Clue, clueCount);
        var choice = new GoldfishPlayer.LandActivationChoice(source, source.Card.LandActivation!, helper, null);

        Assert.Equal(payable, player.PayLandActivation(choice, spend: true));
        Assert.Equal(payable, source.Tapped);
        Assert.Equal(payable, helper.Tapped);
        Assert.All(player.Board.Where(piece => piece.ResourceToken == GoldfishTokenType.Clue), piece => Assert.Equal(payable, piece.Tapped));
    }

    [Fact]
    public void Pay_ReservedToken_OnlyOtherTokenCanConvoke()
    {
        var player = Open(GoldfishCardRules.Default, Land);
        var helper = GoldfishEffects.CreateToken(player, 1);
        var other = GoldfishEffects.CreateToken(player, 1);
        var reserved = new GoldfishMana.ReservedPermanents(null, helper);

        Assert.False(player.Mana.Pay(new Cost { Generic = 2 }, convoke: true, reserved: reserved));
        Assert.False(player.Mana.Pay(new Cost { Generic = 1 }, convoke: true, unavailable: [-1]));
        Assert.True(player.Mana.Pay(new Cost { Generic = 1 }, convoke: true, reserved: reserved));
        Assert.False(helper.Tapped);
        Assert.True(other.Tapped);
    }

    [Fact]
    public void PayLandActivation_HelperBecomesTappedAfterPreflight_DoesNotSpendMana()
    {
        var player = Open(GoldfishCardRules.Default, Land with { Name = Shire }, Hero);
        Deploy(player, 2);
        Place(player);
        var helper = player.Board[0];
        var source = player.Board[1];
        var choice = new GoldfishPlayer.LandActivationChoice(source, source.Card.LandActivation!, helper, null);
        player.Mana.Float(new Mana(ManaColor.Green, 2));
        int available = player.Mana.Available;
        Assert.True(player.PayLandActivation(choice, spend: false));
        Assert.Equal(available, player.Mana.Available);
        Assert.False(helper.Tapped);
        player.Tap(helper);
        Assert.False(player.PayLandActivation(choice, spend: true));
        Assert.False(source.Tapped);
        Assert.Equal(available, player.Mana.Available);
    }

    [Fact]
    public void Activate_LegendaryCreatureLeavesBeforeActivation_WaitsForAnotherToScry()
    {
        var player = Open(GoldfishCardRules.Default, Land with { Name = "Rivendell" }, Hero, Hero);
        Deploy(player, 2);
        Place(player);
        var source = player.Board[1];
        player.Remove(player.Board[0]);
        int top = player.TopCard;
        player.Mana.Float(new Mana(ManaColor.Blue, 2));
        player.Policy.Activate();
        Assert.False(source.Tapped);
        Assert.Equal(top, player.TopCard);
        Deploy(player, 3);
        player.Policy.Activate();
        Assert.True(source.Tapped);
        Assert.Equal(top + 2, player.TopCard);
    }

    [Fact]
    public void Activate_AnimatedLandWithSummoningSickness_DoesNotPayTapCost()
    {
        var player = Open(GoldfishCardRules.Default, Land with { Name = Shire }, Hero);
        Deploy(player, 2);
        Place(player);
        var shire = player.Board[1];
        shire.AnimatedBasePower = 2;
        Assert.False(player.Ready(shire));
        player.Mana.Float(new Mana(ManaColor.Green, 2));
        player.Policy.Activate();
        Assert.All(player.Board, piece => Assert.False(piece.Tapped));
        Assert.Equal(0, player.ResourceTokenCount(GoldfishTokenType.Food));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Activate_RecoverArtifact_TargetIsChosenBeforePriorityAndRechecked(bool remove, bool returnToGraveyard)
    {
        var deck = Deck([Blank], [Land with { Name = "Academy Ruins" }, Relic with { ManaValue = 7 }, Relic]);
        GoldfishPlayer? pending = null;
        bool responded = false;
        var pilot = new GoldfishStackPilot
        {
            UseCardModels = true,
            BeforePriority = _ =>
            {
                if (pending is null || responded)
                {
                    return;
                }
                Assert.True(Assert.Single(pending.Board).Tapped);
                Assert.Equal(0, pending.Mana.Available);
                Assert.Contains(2, pending.Graveyard);
                if (remove)
                {
                    Assert.True(pending.TakeFromGraveyard(2));
                    if (returnToGraveyard)
                    {
                        pending.RecordGraveyardCard(2);
                    }
                }
                responded = true;
            },
        };
        var decks = Create();
        decks[0] = deck;
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            var player = seat.Player;
            Place(player);
            foreach (int id in new[] { 2, 3 })
            {
                Assert.True(player.Hand.Remove(id));
                player.RecordGraveyardCard(id);
            }
            int top = player.TopCard;
            player.Mana.Float(new Mana(ManaColor.Blue, 2));
            pending = player;
            player.Policy.Activate();
            pending = null;
            Assert.Equal(remove ? top : 2, player.TopCard);
            Assert.Contains(3, player.Graveyard);
            Assert.Equal(returnToGraveyard, player.Graveyard.Contains(2));
        });
        Assert.True(responded);
    }

    [Theory]
    [InlineData("{G}", true)]
    [InlineData("{1}{G}", false)]
    [InlineData("{X}", true)]
    public void Load_InconsistentAdditionalCost_RejectsRule(string mana, bool tapCreature)
    {
        var error = Assert.Throws<InvalidDataException>(() => LocalRules($$"""
            {"card":"Farm","note":"Invalid costs.","landActivation":{
              "line":"{{CreateFood}}","cost":"{{mana}}","tap":true,"tapCreature":{{(tapCreature ? "true" : "false")}},
              "action":"createToken","token":"food","count":1} }
            """));
        Assert.Contains("landActivation", error.Message);
    }

    private static GoldfishCard Read(string name, string text, GoldfishCardRules rules)
    {
        var source = Card(name, "Land", text) with { ProducedMana = ["G"] };
        var (_, library) = GoldfishCardProfiler.ProfileCards([new DeckCardEntry { Card = source, Quantity = 1 }], rules);
        return Assert.Single(library);
    }

    private static GoldfishPlayer Open(GoldfishCardRules rules, params GoldfishCard[] cards)
    {
        var deck = Deck([Blank], cards) with { CardRules = rules };
        var script = new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true };
        var player = new GoldfishGame(deck, null, 1, 0, new GoldfishStatistics(), script).Player!;
        player.Open();
        return player;
    }

    private static void Place(GoldfishPlayer player)
    {
        Assert.True(player.Hand.Remove(1));
        player.EnterLand(1);
    }

    private static void Deploy(GoldfishPlayer player, int id)
    {
        Assert.True(player.Hand.Remove(id));
        player.Resolve(id);
    }
}
