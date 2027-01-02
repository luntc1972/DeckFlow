using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Manabase;
using ManaColor = DeckFlow.Core.Goldfish.GoldfishCard.ManaColor;
using Xunit;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Exercises printed token factories through the profiler and battlefield events.</summary>
public sealed class GoldfishScalingTokenTests
{
    private static readonly ScryfallCardData Urza = new()
    {
        Name = "Urza, Lord High Artificer",
        TypeLine = "Legendary Creature — Human Artificer",
        ManaCost = "{2}{U}{U}",
        Cmc = 4,
        Power = "1",
        Toughness = "4",
        Layout = "normal",
        ProducedMana = ["U"],
        ColorIdentity = ["U"],
        OracleId = "e87906d2-db1a-4e19-b910-adb4eb339945",
        OracleText = """
            When Urza enters, create a 0/0 colorless Construct artifact creature token with "This token gets +1/+1 for each artifact you control."
            Tap an untapped artifact you control: Add {U}.
            {5}: Shuffle your library, then exile the top card. Until end of turn, you may play that card without paying its mana cost.
            """,
    };

    private static readonly ScryfallCardData Smithy = new()
    {
        Name = "Thousand Moons Smithy // Barracks of the Thousand",
        TypeLine = "Legendary Artifact // Legendary Artifact Land",
        Cmc = 4,
        Layout = "transform",
        Keywords = ["Transform"],
        ProducedMana = ["W"],
        ColorIdentity = ["W"],
        OracleId = "32af5f7b-a970-484a-9aff-226749551d32",
        CardFaces =
        [
            new ScryfallFaceData
            {
                Name = "Thousand Moons Smithy",
                ManaCost = "{2}{W}{W}",
                TypeLine = "Legendary Artifact",
                OracleText = """
                    When Thousand Moons Smithy enters, create a white Gnome Soldier artifact creature token with "This token's power and toughness are each equal to the number of artifacts and/or creatures you control."
                    At the beginning of your first main phase, you may tap five untapped artifacts and/or creatures you control. If you do, transform Thousand Moons Smithy.
                    """,
            },
            new ScryfallFaceData
            {
                Name = "Barracks of the Thousand",
                ManaCost = "",
                TypeLine = "Legendary Artifact Land",
                OracleText = """
                    (Transforms from Thousand Moons Smithy.)
                    {T}: Add {W}.
                    Whenever you cast an artifact or creature spell using mana produced by Barracks of the Thousand, create a white Gnome Soldier artifact creature token with "This token's power and toughness are each equal to the number of artifacts and/or creatures you control."
                    """,
            },
        ],
    };

    /// <summary>Both artifacts count themselves once. Only the Gnome counts a nonartifact creature.</summary>
    [Fact]
    public void Resolve_PrintedFactories_CreateOneEachAndRecalculateBothStats()
    {
        var player = Open(Read(Urza), Read(Smithy)).Player!;
        Deploy(player, 1);
        var construct = Assert.Single(player.Board, p => p.Id < 0);
        AssertToken(construct, ManaColor.None, "Construct");
        AssertSize(player, construct, 1);

        Deploy(player, 2);
        var gnome = Assert.Single(player.Board, p => p.Id < 0 && p != construct);
        AssertToken(gnome, ManaColor.White, "Gnome", "Soldier");
        AssertSize(player, construct, 3);
        AssertSize(player, gnome, 4);

        player.Remove(player.Board.Single(p => p.Id == 1));
        AssertSize(player, construct, 3);
        AssertSize(player, gnome, 3);
        player.Remove(player.Board.Single(p => p.Id == 2));
        AssertSize(player, construct, 2);
        AssertSize(player, gnome, 2);
    }

    /// <summary>Gandalf doubles each eligible entry once, including the legendary artifact.</summary>
    [Fact]
    public void Resolve_GandalfInPlay_MakesTwoTokensPerFactory()
    {
        var gandalf = GoldfishStaticGrantTests.EntrySource;
        var player = Open(gandalf, Read(Urza), Read(Smithy)).Player!;
        Deploy(player, 1);
        Deploy(player, 2);
        Deploy(player, 3);

        var tokens = player.Board.Where(p => p.Id < 0).ToArray();
        Assert.Equal(4, tokens.Length);
        Assert.Equal(2, tokens.Count(p => p.Card.Name == "Construct"));
        Assert.Equal(2, tokens.Count(p => p.Card.Name == "Gnome Soldier"));

        player.CopyAttacking(player.Board.Single(p => p.Id == 2));

        Assert.Equal(4, player.Board.Count(p => p.Card.Name == "Construct"));
    }

    /// <summary>The listener sees every Urza and every Construct, including an attacking copy's entry.</summary>
    [Fact]
    public void CopyAttacking_UrzaAfterReplay_CreatesAndReportsAnotherConstruct()
    {
        var attendant = Read(Card("Soul's Attendant", "Creature — Human Cleric",
            "Whenever another creature enters, you may gain 1 life.", "{W}", 1));
        var game = Open(attendant, Read(Urza));
        var player = game.Player!;
        Deploy(player, 1);
        Deploy(player, 2);
        Assert.Equal(42, game.Life);
        player.ReturnToHand(player.Board.Single(p => p.Id == 2));
        Deploy(player, 2);
        Assert.Equal(44, game.Life);

        player.CopyAttacking(player.Board.Single(p => p.Id == 2));

        Assert.Equal(46, game.Life);
        var constructs = player.Board.Where(p => p.Card.Name == "Construct").ToArray();
        Assert.Equal(3, constructs.Length);
        Assert.All(constructs, token => AssertSize(player, token, 3));
    }

    /// <summary>Urza still taps a new artifact for blue and spends five mana to access the library.</summary>
    [Fact]
    public void Resolve_PrintedUrza_RetainsBothActivatedAbilities()
    {
        var player = Open(Read(Urza)).Player!;
        Deploy(player, 1);
        Assert.True(player.Mana.Pay(new Cost { Symbols = [new Symbol(ManaColor.Blue)] }));
        Assert.True(Assert.Single(player.Board, p => p.Id < 0).Tapped);

        int before = player.Library.Length;
        player.Mana.Float(new Mana(ManaColor.Colorless, 5));
        player.Policy.Activate();

        Assert.Equal(before - 1, player.Library.Length);
        Assert.Single(player.PlayableExile);
    }

    /// <summary>A new local definition uses the same scaling behavior with pooled artifacts.</summary>
    [Fact]
    public void Resolve_UnrecognizedLocalLine_CreatesConstructAndCountsPooledClues()
    {
        const string line = "When Test enters, assemble the guard.";
        var folder = Directory.CreateTempSubdirectory();
        GoldfishCardRules rules;
        try
        {
            File.WriteAllText(Path.Combine(folder.FullName, "test.json"), $$"""
                {"card":"Test","note":"Create a Construct on entry.","rules":[
                  {"line":"{{line}}","when":"enters","do":[{"action":"createToken","token":"construct"}]}]}
                """);
            rules = GoldfishCardRules.Load(folder.FullName);
        }
        finally
        {
            folder.Delete(recursive: true);
        }

        var test = Card("Test", "Creature", line, "{W}", 1);
        var deck = GoldfishCardProfiler.Profile([
            new DeckCardEntry { Card = Card("Captain", "Legendary Creature", ""), Quantity = 1, IsCommander = true },
            new DeckCardEntry { Card = test, Quantity = 1 },
            new DeckCardEntry { Card = Card("Filler", "Artifact", ""), Quantity = 59 },
        ], cardRules: rules);
        var player = Open(deck.Library.Single(c => c.Name == test.Name), Read(Smithy)).Player!;
        Deploy(player, 1);
        var construct = Assert.Single(player.Board, p => p.Id < 0);
        AssertToken(construct, ManaColor.None, "Construct");
        Deploy(player, 2);
        var gnome = player.Board.Single(p => p.Card.Name == "Gnome Soldier");

        player.MakeTokens(GoldfishTokenType.Clue, 2);
        Assert.Equal(4, player.Board.Count);
        AssertSize(player, construct, 5);
        AssertSize(player, gnome, 6);
        Assert.True(player.TrySacrificeTokens(GoldfishTokenType.Clue, 2));
        AssertSize(player, construct, 3);
        AssertSize(player, gnome, 4);
    }

    /// <summary>A Construct creates one extra Food under Took, and immediately counts it.</summary>
    [Fact]
    public void Resolve_UrzaWithPeregrinTook_CountsReplacementFoodOnce()
    {
        var took = Read(Card("Peregrin Took", "Legendary Creature — Halfling Citizen",
            "If one or more tokens would be created under your control, those tokens plus an additional Food token are created instead.\nSacrifice three Foods: Draw a card.",
            "{2}{G}", 2));
        var player = Open(took, Read(Urza)).Player!;
        Deploy(player, 1);
        Deploy(player, 2);

        Assert.Equal(1, player.ResourceTokenCount(GoldfishTokenType.Food));
        AssertSize(player, Assert.Single(player.Board, p => p.Card.Name == "Construct"), 2);
    }

    /// <summary>Disabling the bundle removes the library activation and never restores the generic zero-power token.</summary>
    [Fact]
    public void Resolve_DisabledUrza_HasNoLibraryActivationOrToken()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            File.WriteAllText(Path.Combine(folder.FullName, "disable.json"),
                """{"card":"Urza, Lord High Artificer","enabled":false}""");
            var deck = GoldfishCardProfiler.Profile([
                new DeckCardEntry { Card = Card("Captain", "Legendary Creature", ""), Quantity = 1, IsCommander = true },
                new DeckCardEntry { Card = Urza, Quantity = 1 },
                new DeckCardEntry { Card = Card("Filler", "Artifact", ""), Quantity = 59 },
            ], cardRules: GoldfishCardRules.Load(folder.FullName));
            var card = deck.Library.Single(c => c.Name == Urza.Name);
            Assert.Empty(card.Rules);
            Assert.DoesNotContain(card.Effects, effect => effect.Kind == EffectKind.Tokens);
            Assert.Null(card.SimulationNote);
            var player = Open(card).Player!;
            Deploy(player, 1);
            player.Mana.Float(new Mana(ManaColor.Blue, 5));
            player.Policy.Activate();
            Assert.Empty(player.PlayableExile);
            Assert.Equal(5, player.Mana.Available);
            Assert.Single(player.Board);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    /// <summary>Saved readings may carry the old normalized prefix or the complete quoted token ability.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Apply_SavedUrzaEntry_RejectsDuplicateOwnership(bool shortened)
    {
        var deck = Profile(Urza);
        var card = deck.Library.Single(c => c.Name == Urza.Name);
        string line = Assert.Single(card.Rules).Line;
        Assert.Contains("This token gets", line);
        var reading = new GoldfishReading(Urza.Name, shortened ? GoldfishCardProfiler.RuleLine(line) : line,
            GoldfishReadingOutcome.NoEffectThatMatters, []);

        Assert.Throws<InvalidDataException>(() => GoldfishReadingApplicator.Apply(deck, new([reading], [])));
    }

    [Fact]
    public void Resolve_CreatureOnlyTemplate_UsesCompiledColorsSubtypesAndFilter()
    {
        using var input = System.Text.Json.JsonDocument.Parse("""
            {"tokens":[{"id":"newGuard","colors":["blue","green"],"subtypes":["Bird","Scout"],"countAnyOf":["creature"]}]}
            """);
        var template = GoldfishCardRuleReader.CompileScalingTokens(input.RootElement)["newGuard"];
        var action = new GoldfishRuleAction(GoldfishOperation.CreateToken) { Token = template };
        var factory = Blank with
        {
            Name = "Training Grounds",
            IsPermanent = true,
            Types = CardType.Artifact,
            Rules = [new GoldfishCardRule("When this artifact enters, create a token.", GoldfishRuleEvent.Enters, null, [action])],
        };
        var ally = Blank with { Name = "Scout", IsPermanent = true, IsCreature = true, Power = 2, Toughness = 2, Types = CardType.Creature };
        var player = Open(factory, ally).Player!;
        Deploy(player, 1);
        var token = Assert.Single(player.Board, p => p.Id < 0);
        AssertToken(token, ManaColor.Blue | ManaColor.Green, "Bird", "Scout");
        AssertSize(player, token, 1);
        Deploy(player, 2);
        AssertSize(player, token, 2);
        player.Remove(player.Board.Single(p => p.Id == 2));
        AssertSize(player, token, 1);
    }

    internal static GoldfishCard GnomeCard()
    {
        var player = Open(Read(Smithy)).Player!;
        Deploy(player, 1);
        return Assert.Single(player.Board, piece => piece.Id < 0).Card;
    }

    private static GoldfishCard Read(ScryfallCardData card) =>
        Profile(card).Library.Single(c => c.Name == card.Name);

    private static GoldfishGame Open(params GoldfishCard[] cards)
    {
        var game = new GoldfishGame(Deck([Blank], cards), null, 1, 0, null,
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true });
        game.Player!.Open();
        return game;
    }

    private static void Deploy(GoldfishPlayer player, int id)
    {
        Assert.True(player.Hand.Remove(id));
        player.Resolve(id);
    }

    private static void AssertToken(GoldfishPlayer.Permanent token, ManaColor color, params string[] subtypes)
    {
        Assert.True(token.Artifact && token.Creature);
        Assert.Equal(string.Join(" ", subtypes), token.Card.Name);
        Assert.Equal(subtypes, token.Card.CreatureSubtypes);
        Assert.Equal(subtypes, token.Card.Subtypes);
        Assert.Equal(color, token.Card.CreatureColors);
        Assert.Equal(color, token.Card.PermanentColors);
    }

    private static void AssertSize(GoldfishPlayer player, GoldfishPlayer.Permanent token, int size)
    {
        Assert.Equal(size, GoldfishEffects.Power(player, token));
        Assert.Equal(size, GoldfishEffects.Toughness(player, token));
    }
}
