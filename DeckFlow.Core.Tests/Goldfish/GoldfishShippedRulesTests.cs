using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Manabase;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Checks exact embedded line readings with the same profile used by both schedulers.</summary>
public sealed class GoldfishShippedRulesTests
{
    [Theory]
    [InlineData("Enthusiastic Mechanaut", true, true)]
    [InlineData("Etherium Sculptor", true, false)]
    [InlineData("Foundry Inspector", true, true)]
    [InlineData("Geist of Saint Thalia", false, false)]
    [InlineData("Iron Lad, Young Avenger", false, true)]
    [InlineData("Longshot, Rebel Bowman", false, false)]
    public void Profile_CostReducer_DiscountsOnlyMatchingSpellsOnce(string name, bool artifact, bool stack)
    {
        string line = (artifact ? "Artifact" : "Noncreature") + " spells you cast cost {1} less to cast.";
        var deck = Profile(Card(name, "Artifact Creature", line, "{1}", 1));
        var reducer = deck.Library.Single(c => c.Name == name);
        Assert.Contains(deck.CardRules.Describe(deck), detail => detail.Contains(name) && detail.Contains("matched continuous"));
        Assert.Equal(EffectKind.SpellsCostLess, Assert.Single(reducer.Effects).Kind);
        Assert.Equal(0, Assert.Single(reducer.EffectLineIndexes));
        Assert.Equal(GoldfishLineStatus.Read, Assert.Single(reducer.Lines).Status);
        Assert.Empty(Profile(Card(name, "Artifact Creature", line.Replace("{1}", "{2}"), "{1}", 1))
            .Library.Single(c => c.Name == name).Effects);

        var decks = TableTestDecks.Create();
        var creature = TableAnswerTestDecks.Body("Artifact", 1, 3) with { Types = CardType.Creature | CardType.Artifact };
        var spell = TableAnswerTestDecks.Body("Enchantment", 1, 3) with { IsCreature = false, Types = CardType.Enchantment };
        decks[0] = Deck([Blank], [reducer, creature, spell]);
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true },
            stackPilot: stack ? new GoldfishStackPilot { UseCardModels = true } : null);
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            active.Player.Hand.Remove(1);
            active.Player.Resolve(1);
            Assert.Equal(artifact ? 2 : 3, active.Player.CostToPay(2, out _).Generic);
            Assert.Equal(artifact ? 3 : 2, active.Player.CostToPay(3, out _).Generic);
        });
    }

    [Theory]
    [InlineData("Sapphire Medallion", "Blue", "{U}", true)]
    [InlineData("Sapphire Medallion", "Blue", "{U}", false)]
    [InlineData("Pearl Medallion", "White", "{W}", true)]
    [InlineData("Jet Medallion", "Black", "{B}", false)]
    [InlineData("Ruby Medallion", "Red", "{R}", true)]
    [InlineData("Emerald Medallion", "Green", "{G}", false)]
    public void CostToPay_ColorReducer_UsesSpellColorAndOnlyReducesGenericMana(string name, string color, string pip, bool stack)
    {
        string line = color + " spells you cast cost {1} less to cast.";
        var deck = Profile(Card(name, "Artifact", line, "{2}", 2),
            Card("Matching", "Sorcery", "", "{2}" + pip, 3),
            Card("Uncolored", "Artifact", "", "{2}", 2),
            Card("Devoid", "Creature", "Devoid", "{2}" + pip, 3),
            Card("Mixed", "Creature", "", "{2}{W}{U}{B}{R}{G}", 7),
            Card("Other", "Instant", "", pip == "{U}" ? "{2}{R}" : "{2}{U}", 3));
        var reducer = deck.Library[0];
        Assert.Equal(EffectKind.SpellsCostLess, Assert.Single(reducer.Effects).Kind);

        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], deck.Library.Take(6).ToArray());
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true },
            stackPilot: stack ? new GoldfishStackPilot { UseCardModels = true } : null);
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            var player = active.Player;
            player.Hand.Remove(1);
            player.Resolve(1);
            var cost = player.CostToPay(2, out _);
            Assert.Equal(1, cost.Generic);
            Assert.Single(cost.Symbols);
            Assert.Equal(2, player.CostToPay(3, out _).Generic);
            Assert.Equal(2, player.CostToPay(4, out _).Generic);
            Assert.Equal(1, player.CostToPay(5, out _).Generic);
            Assert.Equal(2, player.CostToPay(6, out _).Generic);
            player.Remove(Assert.Single(player.Board, piece => piece.Card.Name == name));
            Assert.Equal(2, player.CostToPay(2, out _).Generic);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CostToPay_SapphireMedallion_OnlyActiveJsonReducesCommanderTax(bool disabled)
    {
        var rules = disabled
            ? GoldfishMerchantTests.LocalRules("""{"card":"Sapphire Medallion","enabled":false}""")
            : GoldfishCardRules.Default;
        var source = Card("Sapphire Medallion", "Artifact", "Blue spells you cast cost {1} less to cast.", "{2}", 2);
        var (commanders, library) = GoldfishCardProfiler.ProfileCards([
            new DeckCardEntry { Card = Card("Captain", "Legendary Creature", "", "{U}", 1), Quantity = 1, IsCommander = true },
            new DeckCardEntry { Card = source, Quantity = 1 },
        ], rules);
        var player = new GoldfishGame(Deck(commanders.ToArray(), library.ToArray()), null, 1, 0, new GoldfishStatistics(),
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }).Player!;
        player.Open();
        player.Hand.Remove(1);
        player.Resolve(1);
        player.TakeFromOrigin(0);
        var cost = player.CostToPay(0, out int tax);
        Assert.Equal(disabled ? 2 : 1, cost.Generic + tax);
        Assert.Single(cost.Symbols);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Resolve_HotDogCart_ProducesOneFood(bool stack)
    {
        var card = Profile(Card("Hot Dog Cart", "Artifact", "When this artifact enters, create a Food token.", "{2}", 2))
            .Library.Single(c => c.Name == "Hot Dog Cart");
        Assert.Equal(EffectKind.Food, Assert.Single(card.Effects).Kind);
        Assert.Empty(card.Rules);

        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [card]);
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true },
            stackPilot: stack ? new GoldfishStackPilot { UseCardModels = true } : null);
        game.Run(default, active =>
        {
            if (game.Turn == 1)
            {
                active.Player.Hand.Remove(1);
                active.Player.Resolve(1);
                Assert.Equal(1, active.Player.ResourceTokenCount(GoldfishTokenType.Food));
            }
        });
    }

    [Theory]
    [InlineData("Corsair Captain", "Pirate", "Other Pirates you control get +1/+1.", 1, false)]
    [InlineData("Corsair Captain", "Pirate", "Other Pirates you control get +1/+1.", 1, true)]
    [InlineData("Imperious Perfect", "Elf", "Other Elves you control get +1/+1.", 1, false)]
    [InlineData("Imperious Perfect", "Elf", "Other Elves you control get +1/+1.", 1, true)]
    [InlineData("Legion Lieutenant", "Vampire", "Other Vampires you control get +1/+1.", 1, false)]
    [InlineData("Legion Lieutenant", "Vampire", "Other Vampires you control get +1/+1.", 1, true)]
    [InlineData("Crucible of Fire", "Dragon", "Dragon creatures you control get +3/+3.", 3, false)]
    [InlineData("Crucible of Fire", "Dragon", "Dragon creatures you control get +3/+3.", 3, true)]
    public void Resolve_TypedPump_AffectsMatchingCreaturesOnlyWhileSourceRemains(string name, string subtype, string line, int amount, bool stack)
    {
        bool captain = name == "Corsair Captain";
        bool enchantment = name == "Crucible of Fire";
        string type = enchantment ? "Enchantment" : $"Creature — {subtype}";
        string text = captain ? $"When this creature enters, create a Treasure token.\n{line}" : line;
        bool perfect = name == "Imperious Perfect";
        if (perfect)
        {
            text += "\n{G}, {T}: Create a 1/1 green Elf Warrior creature token.";
        }
        var deck = Profile(Card(name, type, text, "{2}", 2));
        var source = deck.Library.Single(c => c.Name == name) with { Power = 2, Toughness = 2 };
        var pump = Assert.Single(source.Effects, effect => effect.Kind == EffectKind.TeamPump);
        Assert.Equal(!enchantment, pump.ExcludesSource);
        Assert.All(source.Lines, detail => Assert.Equal(GoldfishLineStatus.Read, detail.Status));

        var matching = TableAnswerTestDecks.Body("Matching", 2, 2) with { CreatureSubtypes = [subtype], Toughness = 3 };
        var other = matching with { Name = "Other", CreatureSubtypes = ["Human"] };
        var changeling = other with { Name = "Shapeshifter", OracleText = "Changeling" };
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [source, matching, other, changeling, perfect ? source : Blank]);
        bool checkedBoard = false;
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true },
            stackPilot: stack ? new GoldfishStackPilot { UseCardModels = true } : null);
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            var player = active.Player;
            for (int id = 1; id <= 4; id++)
            {
                player.Hand.Remove(id);
                player.Resolve(id);
                if (captain && stack && id == 1)
                {
                    Assert.Equal(0, player.ResourceTokenCount(GoldfishTokenType.Treasure));
                }
                game.StackPilot?.FinishModelAction();
            }

            Assert.Equal(captain ? 1 : 0, player.ResourceTokenCount(GoldfishTokenType.Treasure));
            var lord = player.Board.Single(p => p.Card.Name == name);
            var target = player.Board.Single(p => p.Card.Name == matching.Name);
            Assert.Equal(2, GoldfishEffects.Power(player, lord));
            Assert.Equal(2 + amount, GoldfishEffects.Power(player, target));
            Assert.Equal(3 + amount, GoldfishEffects.Toughness(player, target));
            Assert.Equal(2, GoldfishEffects.Power(player, player.Board.Single(p => p.Card.Name == other.Name)));
            Assert.Equal(2 + amount, GoldfishEffects.Power(player, player.Board.Single(p => p.Card.Name == changeling.Name)));
            if (perfect)
            {
                player.Hand.Remove(5);
                player.Resolve(5);
                var second = player.Board.Single(p => p.Id == 5);
                Assert.Equal(3, GoldfishEffects.Power(player, lord));
                Assert.Equal(3, GoldfishEffects.Power(player, second));
                var tokenEffect = Assert.Single(source.Effects, effect => effect.Kind == EffectKind.Tokens);
                GoldfishEffects.ApplyEffect(player, tokenEffect, lord);
                var elf = player.Board.Single(p => p.Card.CreatureSubtypes.Contains("Warrior"));
                Assert.Equal(3, GoldfishEffects.Power(player, elf));
                player.Remove(second);
                Assert.Equal(2, GoldfishEffects.Power(player, elf));
            }

            player.Remove(lord);
            Assert.Equal(2, GoldfishEffects.Power(player, target));
            Assert.Equal(3, GoldfishEffects.Toughness(player, target));
            checkedBoard = true;
        });
        Assert.True(checkedBoard);
    }

    [Theory]
    [InlineData("foundry-inspector.json")]
    [InlineData("imperious-perfect.json")]
    public void Read_ExactEmbeddedEffect_RemainsUnavailableToLocalAndPublicReaders(string file)
    {
        using var stream = typeof(GoldfishCardRules).Assembly.GetManifestResourceStream("DeckFlow.Core.Goldfish.CardRules." + file)!;
        using var reader = new StreamReader(stream);
        var result = GoldfishReadingReader.Read(reader.ReadToEnd());
        Assert.Empty(result.Readings);
        Assert.NotEmpty(result.Errors);

        stream.Position = 0;
        var errors = new List<string>();
        new GoldfishCardRuleReader(file, errors).Read(stream, local: true);
        Assert.NotEmpty(errors);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("elf")]
    [InlineData("Elf Warrior")]
    public void Read_InvalidEmbeddedPumpSubtype_RejectsReading(string? subtype)
    {
        const string file = "imperious-perfect.json";
        using var original = typeof(GoldfishCardRules).Assembly.GetManifestResourceStream("DeckFlow.Core.Goldfish.CardRules." + file)!;
        var json = System.Text.Json.Nodes.JsonNode.Parse(original)!;
        var effect = json[0]!["effects"]![0]!.AsObject();
        effect.Remove("creatureType");
        if (subtype is not null)
        {
            effect["creatureType"] = subtype;
        }

        using var stream = new MemoryStream(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(json));
        var errors = new List<string>();
        Assert.Null(new GoldfishCardRuleReader(file, errors).Read(stream, local: false));
        Assert.Contains("creatureType", Assert.Single(errors));
    }

    [Fact]
    public void Read_EmbeddedReading_IncludesEffectInCanonicalDigest()
    {
        static string Digest(string json)
        {
            using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json));
            var errors = new List<string>();
            var rule = new GoldfishCardRuleReader("test.json", errors).Read(stream, local: false);
            Assert.Empty(errors);
            return rule!.Digest;
        }

        using var stream = typeof(GoldfishCardRules).Assembly.GetManifestResourceStream(
            "DeckFlow.Core.Goldfish.CardRules.foundry-inspector.json")!;
        using var reader = new StreamReader(stream);
        string text = reader.ReadToEnd();
        Assert.Equal(Digest(text), Digest(text.Replace("\n", "")));
        Assert.NotEqual(Digest(text), Digest(text.Replace("artifact", "noncreature")));
    }

    [Fact]
    public void Bind_ExistingEffectOwnsLine_RejectsSecondOwner()
    {
        const string text = "Artifact spells you cast cost {1} less to cast.";
        var card = Profile(Card("Foundry Inspector", "Artifact Creature", text, "{3}", 3)).Library
            .Single(c => c.Name == "Foundry Inspector");
        Assert.Throws<InvalidDataException>(() => GoldfishCardRules.Default.Bind(card, 1, text));
    }
}
