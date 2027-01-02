using DeckFlow.Core.Goldfish;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Checks printed token abilities, targeting and disabled combo pieces.</summary>
public sealed class GoldfishRosieVendingTests
{
    private const string Rosie = "Rosie Cotton of South Lane";
    private const string Vending = "Nuka-Cola Vending Machine";
    private const string Took = "Peregrin Took";
    private const string Enter = "When Rosie Cotton enters, create a Food token.";
    private const string Counter = "Whenever you create a token, put a +1/+1 counter on target creature you control other than Rosie Cotton.";
    private const string Activate = "{1}, {T}: Create a Food token.";
    private const string Treasure = "Whenever you sacrifice a Food, create a tapped Treasure token.";
    private const string Replacement = "If one or more tokens would be created under your control, those tokens plus an additional Food token are created instead.";
    private const string Draw = "Sacrifice three Foods: Draw a card.";

    private const string FoodReminder = " (It's an artifact with \"{2}, {T}, Sacrifice this token: You gain 3 life.\")";
    private const string TreasureReminder = " (It's an artifact with \"{T}, Sacrifice this token: Add one mana of any color.\")";

    [Theory]
    [InlineData("Spot, Felis catus", "token")]
    [InlineData("Spot, Felis catus", "artifact")]
    [InlineData("Lotho, Corrupt Shirriff", "token")]
    [InlineData("Lotho, Corrupt Shirriff", "artifact")]
    public void Profile_ExactPrintedReminder_AcceptsBothSacrificeWordings(string name, string noun)
    {
        bool food = name == "Spot, Felis catus";
        string line = food
            ? "Whenever Spot or another nontoken legendary permanent you control enters, create a Food token."
            : "Whenever a player casts their second spell each turn, you lose 1 life and create a Treasure token.";
        string reminder = (food ? FoodReminder : TreasureReminder).Replace("Sacrifice this token", $"Sacrifice this {noun}");
        var card = Read(name, "Legendary Creature", line + reminder, "{1}{W}", GoldfishCardRules.Default);

        Assert.True(card.PrintedAbilitiesBound);
        Assert.Single(card.Effects);
        var altered = reminder.Replace($"Sacrifice this {noun}", "Sacrifice an artifact");
        Assert.False(Read(name, "Legendary Creature", line + altered, "{1}{W}", GoldfishCardRules.Default).PrintedAbilitiesBound);
    }

    [Theory]
    [InlineData("Spot, Felis catus",
        "Whenever Spot or another nontoken legendary permanent you control enters, create a Food token.", TreasureReminder)]
    [InlineData("Lotho, Corrupt Shirriff",
        "Whenever a player casts their second spell each turn, you lose 1 life and create a Treasure token.", FoodReminder)]
    public void Profile_CreaturesRejectDifferentTokenReminder(string name, string line, string reminder)
    {
        var card = Read(name, "Legendary Creature", line + reminder, "{1}{W}", GoldfishCardRules.Default);
        Assert.False(card.PrintedAbilitiesBound);
        var other = line + reminder.Replace("Sacrifice this token", "Sacrifice this artifact", StringComparison.Ordinal);
        Assert.False(Read(name, "Legendary Creature", other, "{1}{W}", GoldfishCardRules.Default).PrintedAbilitiesBound);
    }

    [Theory]
    [InlineData(Vending, "Artifact", Activate + FoodReminder + "\n" + Treasure + TreasureReminder, "{3}")]
    [InlineData(Took, "Legendary Creature — Halfling Citizen", Replacement + FoodReminder + "\n" + Draw, "{2}{G}")]
    [InlineData(Rosie, "Legendary Creature — Halfling Peasant", Enter + FoodReminder + "\n" + Counter, "{2}{W}")]
    public void Profile_PrintedTokenReminders_BindsBothEffectsOnce(string name, string type, string text, string cost)
    {
        var card = Read(name, type, text, cost, GoldfishCardRules.Default);
        Assert.True(card.IsModelled);
        Assert.Equal(GoldfishCardStatus.Full, card.ReadingStatus);
        Assert.True(card.PrintedAbilitiesBound);
        Assert.Equal(2, card.Effects.Count);
        Assert.All(card.Lines, line => Assert.False(line.NeedsReading));
        var disabled = LocalRules($$"""{"card":"{{name}}","enabled":false}""");
        Assert.False(Read(name, type, text, cost, disabled).PrintedAbilitiesBound);
    }

    [Theory]
    [InlineData(TreasureReminder, TreasureReminder)]
    [InlineData(FoodReminder, FoodReminder)]
    [InlineData(" (It's an artifact with \"Draw a card.\")", "")]
    [InlineData("", " \"{T}, Sacrifice this token: Add one mana of any color.\"")]
    [InlineData(FoodReminder + " (\"Draw a card.\")", "")]
    public void Profile_WrongOrUnrelatedQuotes_RejectsEntirePair(string food, string treasure)
    {
        var card = Read(Vending, "Artifact", Activate + food + "\n" + Treasure + treasure, "{3}", GoldfishCardRules.Default);
        Assert.False(card.PrintedAbilitiesBound);
        Assert.Empty(card.Effects);
    }

    [Theory]
    [InlineData(Rosie)]
    [InlineData(Vending)]
    [InlineData(Took)]
    [InlineData(null)]
    public void TookVendingPayoffs_DisabledEnginePart_RequiresAllThreeEnabled(string? disabled)
    {
        var rules = disabled is null ? GoldfishCardRules.Default : LocalRules($$"""{"card":"{{disabled}}","enabled":false}""");
        var rosie = Read(Rosie, "Legendary Creature — Halfling Peasant", Enter + "\n" + Counter, "{2}{W}", rules);
        var vending = Read(Vending, "Artifact", Activate + "\n" + Treasure, "{3}", rules);
        var took = Read(Took, "Legendary Creature — Halfling Citizen", Replacement + "\n" + Draw, "{2}{G}", rules);
        foreach (var card in new[] { rosie, vending, took })
        {
            Assert.Equal(disabled == card.Name ? 0 : 2, card.Effects.Count);
        }
        Assert.Equal(disabled is null, HasPayoff(took, vending, rosie));

        var player = Player(rosie, vending);
        Assert.Equal(disabled == Rosie ? 0 : 1, player.TokenCount(GoldfishTokenType.Food));
        if (disabled == Rosie)
        {
            player.MakeTokens(GoldfishTokenType.Food, 1);
        }
        Assert.True(player.TrySacrificeTokens(GoldfishTokenType.Food, 1));
        Assert.Equal(disabled == Vending ? 0 : 1, player.ResourceTokenCount(GoldfishTokenType.Treasure));
        Assert.Equal(0, player.Mana.Treasure);
    }

    [Theory]
    [InlineData(2, 1)]
    [InlineData(3, 2)]
    public void TookVendingPayoffs_ModifiedDrawRate_RejectsShortcut(int food, int count)
    {
        var rules = LocalRules($$"""
            {
              "card":"{{Took}}", "note":"Different draw rate.",
              "abilities":[
                {"line":"{{Replacement}}","requires":"creature","when":"continuous","kind":"addFoodToTokenCreation"},
                {"line":"{{Draw}}","requires":"creature","when":"activation","kind":"draw","sacrificeFood":{{food}},"count":{{count}} }
              ]
            }
            """);
        var took = Read(Took, "Legendary Creature", Replacement + "\n" + Draw, "{2}{G}", rules);
        var rosie = Read(Rosie, "Legendary Creature", Enter + "\n" + Counter, "{2}{W}", rules);
        var vending = Read(Vending, "Artifact", Activate + "\n" + Treasure, "{3}", rules);
        Assert.False(HasPayoff(took, vending, rosie));
    }

    [Fact]
    public void Profile_ChangedOrMissingSecondLine_LeavesBothAbilitiesUnbound()
    {
        var rules = GoldfishCardRules.Default;
        Assert.Empty(Read(Rosie, "Legendary Creature", Enter, "{2}{W}", rules).Effects);
        Assert.Empty(Read(Rosie, "Legendary Creature", Enter + "\n" + Counter + " changed", "{2}{W}", rules).Effects);
        Assert.Empty(Read(Vending, "Artifact", Activate, "{3}", rules).Effects);
        Assert.Empty(Read(Vending, "Artifact", Activate + "\n" + Treasure + " changed", "{3}", rules).Effects);
    }

    [Theory]
    [InlineData("Protection from green", false)]
    [InlineData("Protection from white", true)]
    [InlineData("Protection from red and from white", true)]
    [InlineData("Protection from green and from red", false)]
    [InlineData("Protection from everything", false)]
    [InlineData("Protection from mana value 2 or greater", false)]
    [InlineData("Protection from creatures", false)]
    [InlineData("Protection from legendary creatures", true)]
    [InlineData("Protection from Wizards", false)]
    [InlineData("Protection from mana value 3 or greater", true)]
    [InlineData("Hexproof", true)]
    [InlineData("Shroud", false)]
    [InlineData("Protection from black, from blue, and from green", false)]
    [InlineData("Protection from black, from green, and from white", false)]
    [InlineData("Protection from black, from blue, and from white", true)]
    [InlineData("Protection from blue, shroud", false)]
    [InlineData("Protection from colored spells", true)]
    [InlineData("Protection from green spells", true)]
    [InlineData("Protection from Elves", false, "Elf")]
    [InlineData("Protection from Elves", true, "Wizard")]
    [InlineData("Protection from Vampires, from Werewolves, and from Zombies", false, "Werewolf")]
    [InlineData("Protection from Vampires, from Werewolves, and from Zombies", false, "Zombie")]
    [InlineData("Protection from Vampires, from Werewolves, and from Zombies", true, "Wizard")]
    public void Resolve_LocalCounterAbility_UsesActualSourceForProtection(string protection, bool legal, string subtype = "Wizard")
    {
        const string name = "Celebrant";
        string enter = Enter.Replace("Rosie Cotton", name);
        string counter = Counter.Replace("Rosie Cotton", name);
        var rules = LocalRules($$"""
            {
              "card":"{{name}}","note":"Test source.",
              "abilities":[
                {"line":"{{enter}}","requires":"creature","when":"enters","kind":"food","count":1},
                {"line":"{{counter}}","requires":"creature","when":"anyTokenMade","kind":"otherCreatureCounter","count":1}
              ]
            }
            """);
        var source = Read(name, $"Creature — {subtype}", enter + "\n" + counter, "{1}{G}", rules, 2);
        var target = TableTestDecks.Creature("Target", 1) with { OracleText = protection };
        var player = Player(target, source);
        Assert.Equal(1, player.TokenCount(GoldfishTokenType.Food));
        Assert.Equal(legal ? 1 : 0, player.Board[0].PowerCounters);
        Assert.Equal(0, player.Board[1].PowerCounters);
    }

    [Theory]
    [InlineData("Protection from blue", false)]
    [InlineData("Protection from green", true)]
    [InlineData("Protection from artifacts", false)]
    [InlineData("Protection from creatures", true)]
    [InlineData("Hexproof", true)]
    [InlineData("Shroud", false)]
    public void CanTargetForCounter_NoncreatureArtifact_UsesPermanentColors(string protection, bool legal)
    {
        const string line = "Sacrifice an artifact: Put a +1/+1 counter on target creature.";
        var rules = LocalRules($$"""
            {"card":"Engine","note":"A blue artifact.","abilities":[
                {"line":"{{line}}","requires":"artifact","when":"activation","kind":"targetCreatureCounter","sacrifice":"artifact","count":1}
            ]}
            """);
        var source = Read("Engine", "Artifact", line, "{1}{U}", rules, 2);
        var target = TableTestDecks.Creature("Target", 1) with { OracleText = protection };
        var player = Player(target, source);
        Assert.Equal(legal, GoldfishCounterEngineCards.CanTargetForCounter(player.Board[1], player.Board[0]));
    }

    [Theory]
    [InlineData("""{"when":"activation","kind":"food","cost":"{1}","count":1}""")]
    [InlineData("""{"when":"activation","kind":"food","cost":"{1}","tap":false,"count":1}""")]
    [InlineData("""{"when":"activation","kind":"food","cost":"{2}","tap":true,"count":1}""")]
    [InlineData("""{"when":"tokenSacrificed","kind":"treasure","tokens":["clue"],"tapped":true,"count":1}""")]
    [InlineData("""{"when":"tokenSacrificed","kind":"treasure","tokens":["food"],"tapped":false,"count":1}""")]
    public void Load_UnsupportedTapOrTrigger_RejectsRule(string fields)
    {
        string payload = fields[1..^1];
        Assert.Throws<InvalidDataException>(() => LocalRules($$"""
            {"card":"Machine","note":"Invalid ability.","abilities":[
                {"line":"{{Activate}}","requires":"artifact",{{payload}} }
            ]}
            """));
    }

    [Theory]
    [InlineData(Activate + "\n" + Treasure)]
    [InlineData(Activate + FoodReminder + "\n" + Treasure + TreasureReminder)]
    public void Resolve_LocalFoodMachine_CreatesTappedTreasureOnlyForFood(string text)
    {
        var rules = LocalRules($$"""
            {
              "card":"Test machine","note":"Test activation and sacrifice listener.",
              "abilities":[
                {"line":"{{Activate}}","requires":"artifact","when":"activation","kind":"food","cost":"{1}","tap":true,"count":1},
                {"line":"{{Treasure}}","requires":"artifact","when":"tokenSacrificed","tokens":["food"],"kind":"treasure","tapped":true,"count":1}
              ]
            }
            """);
        var machine = Read("Test machine", "Artifact", text, "{3}", rules);
        var player = Player(machine);
        player.Mana.Float(new Mana(ManaColor.Colorless, 1));
        player.Policy.Activate();
        Assert.True(player.Board[0].Tapped);
        Assert.Equal(1, player.TokenCount(GoldfishTokenType.Food));
        player.MakeTokens(GoldfishTokenType.Clue, 1);
        Assert.True(player.TrySacrificeTokens(GoldfishTokenType.Clue, 1));
        Assert.Equal(0, player.ResourceTokenCount(GoldfishTokenType.Treasure));
        Assert.True(player.TrySacrificeTokens(GoldfishTokenType.Food, 1));
        Assert.Equal(1, player.ResourceTokenCount(GoldfishTokenType.Treasure));
        Assert.Equal(0, player.Mana.Available);
    }

    private static bool HasPayoff(GoldfishCard took, GoldfishCard vending, GoldfishCard rosie)
    {
        var ballista = Read("Walking Ballista", "Artifact Creature — Construct",
            "This creature enters with X +1/+1 counters on it.\nRemove a +1/+1 counter from this creature: It deals 1 damage to any target.",
            "{X}{X}", GoldfishCardRules.Default, 0);
        var combo = new GoldfishCombo([Took, Vending], GoldfishComboResult.CardDraw);
        return TableGame.LoopPayoffs(GoldfishCardRules.Default.ComboPolicy.FindLoop(combo.CardNames)!, [took, vending, rosie, ballista]).Contains(ballista.Name);
    }

    private static GoldfishCard Read(string name, string type, string text, string mana, GoldfishCardRules rules, int value = 3)
    {
        var source = Card(name, type, text, mana, value) with { Power = "1", Toughness = "2" };
        var (_, library) = GoldfishCardProfiler.ProfileCards([new DeckCardEntry { Card = source, Quantity = 1 }], rules);
        return Assert.Single(library);
    }

    private static GoldfishPlayer Player(params GoldfishCard[] cards)
    {
        var script = new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true };
        var player = new GoldfishGame(Deck([Blank], cards), null, 1, 0, new GoldfishStatistics(), script).Player!;
        player.Open();
        for (int id = 1; id <= cards.Length; id++)
        {
            player.Hand.Remove(id);
            player.Resolve(id);
        }
        return player;
    }
}
