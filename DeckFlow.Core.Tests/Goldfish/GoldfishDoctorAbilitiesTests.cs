using DeckFlow.Core.Goldfish;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Verifies printed token and explore abilities without a card-name fallback.</summary>
public sealed class GoldfishDoctorAbilitiesTests
{
    private const string Doctor = "The Third Doctor";
    private const string Pump = "The Third Doctor gets +1/+1 for each noncreature token you control.";
    private const string Choice = "When The Third Doctor enters, create your choice of a Clue token, a Food token, or a Treasure token.";
    private const string Astrid = "Astrid Peth";
    private const string CreatesFood = "Whenever Astrid Peth enters or attacks, create a Food token.";
    private const string Explores = "Brand-new Sky — Whenever you sacrifice a Clue or Food, Astrid Peth explores.";

    [Theory]
    [InlineData(Doctor, Pump, Choice)]
    [InlineData(Astrid, CreatesFood, Explores)]
    public void Profile_MissingOrDisabledAbilityBundle_LeavesLinesUnclaimed(string name, string first, string second)
    {
        var disabled = LocalRules($$"""{"card":"{{name}}","enabled":false}""");
        Assert.Empty(Read(name, first + "\n" + second, disabled).Effects);
        Assert.Empty(Read(name, first, GoldfishCardRules.Default).Effects);
        Assert.Empty(Read(name, second, GoldfishCardRules.Default).Effects);
        Assert.True(Read(name, first + "\n" + second, GoldfishCardRules.Default).PrintedAbilitiesBound);
    }

    [Fact]
    public void Resolve_DisabledDoctor_PreservesGenericTrampleOnly()
    {
        var disabled = LocalRules($$"""{"card":"{{Doctor}}","enabled":false}""");
        var card = Read(Doctor, "Trample\n" + Pump + "\n" + Choice, disabled);
        var player = Enter(card, disabled);
        var source = Assert.Single(player.Board);
        Assert.True(source.HasTrample);
        Assert.Equal(0, player.NoncreatureTokenCount());
        player.MakeTokens(GoldfishTokenType.Food, 1);
        Assert.Equal(card.Power, GoldfishEffects.Power(player, source));
    }

    [Fact]
    public void Resolve_LocalChoiceAndPump_CreatesOneTokenAndCountsItOnce()
    {
        const string name = "Treasury Keeper";
        string pump = Pump.Replace(Doctor, name);
        string choice = Choice.Replace(Doctor, name);
        var rules = LocalRules($$"""
            {"card":"{{name}}","note":"Resource choice and pump.","abilities":[
              {"line":"{{pump}}","requires":"creature","when":"continuous","kind":"noncreatureTokenPump","count":1},
              {"line":"{{choice}}","requires":"creature","when":"enters","kind":"chooseClueFoodTreasure","count":1}
            ]}
            """);
        var card = Read(name, pump + "\n" + choice, rules);
        var player = Enter(card, rules);
        Assert.Equal(1, player.ResourceTokenCount(GoldfishTokenType.Treasure));
        Assert.Equal(card.Power + 1, GoldfishEffects.Power(player, Assert.Single(player.Board)));
    }

    [Fact]
    public void Resolve_LocalFoodAndExplore_TriggersOncePerMatchingSacrifice()
    {
        const string name = "Trail Cook";
        string food = CreatesFood.Replace(Astrid, name);
        string explore = Explores.Replace(Astrid, name);
        var rules = LocalRules($$"""
            {"card":"{{name}}","note":"Filtered sacrifice triggers.","abilities":[
              {"line":"{{food}}","requires":"creature","when":"entersOrAttacks","kind":"food","count":1},
              {"line":"{{explore}}","requires":"creature","when":"tokenSacrificed","tokens":["clue","food"],"kind":"explore","count":1}
            ]}
            """);
        var card = Read(name, food + "\n" + explore, rules);
        var player = Enter(card, rules);
        var source = Assert.Single(player.Board);
        player.FireAttackTriggers(source);
        Assert.Equal(2, player.ResourceTokenCount(GoldfishTokenType.Food));
        player.MakeTokens(GoldfishTokenType.Clue, 1);
        player.MakeTokens(GoldfishTokenType.Blood, 1);
        Assert.True(player.TrySacrificeTokens(GoldfishTokenType.Food, 1));
        Assert.Equal(1, source.PowerCounters);
        Assert.True(player.TrySacrificeTokens(GoldfishTokenType.Clue, 1));
        Assert.Equal(2, source.PowerCounters);
        Assert.True(player.TrySacrificeTokens(GoldfishTokenType.Blood, 1));
        Assert.Equal(2, source.PowerCounters);
    }

    [Theory]
    [InlineData(true, true, 0)]
    [InlineData(true, false, 0)]
    [InlineData(false, false, 1)]
    public void Resolve_PendingExploreAfterSourceChanges_StillExplores(bool removed, bool land, int counters)
    {
        var card = Read(Astrid, CreatesFood + "\n" + Explores, GoldfishCardRules.Default);
        var player = Enter(card, GoldfishCardRules.Default, land ? Land : Blank);
        var source = Assert.Single(player.Board);
        int top = player.TopCard;
        player.QueueTrigger(Trigger.ClueSacrificed, tokenType: GoldfishTokenType.Clue);
        if (removed)
        {
            player.RemoveFromBoard(source);
        }
        else
        {
            source.SetFace(card with { IsCreature = false, Types = CardType.Artifact });
            Assert.False(source.Creature);
        }

        player.ResolveTriggers();
        Assert.Equal(land, player.Hand.Contains(top));
        Assert.Equal(counters, source.PowerCounters);
    }

    private static GoldfishCard Read(string name, string text, GoldfishCardRules rules)
    {
        var card = Card(name, "Legendary Creature", text, "{2}", 2) with { Power = "2", Toughness = "2" };
        var (_, library) = GoldfishCardProfiler.ProfileCards([new DeckCardEntry { Card = card, Quantity = 1 }], rules);
        return Assert.Single(library);
    }

    private static GoldfishPlayer Enter(GoldfishCard card, GoldfishCardRules rules, GoldfishCard? top = null)
    {
        var deck = Deck([card], [.. Enumerable.Repeat(Blank, 7), top ?? Blank]) with { CardRules = rules };
        var script = new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true };
        var player = new GoldfishGame(deck, null, 1, 0, new GoldfishStatistics(), script).Player!;
        player.Open();
        player.Resolve(0);
        return player;
    }
}
