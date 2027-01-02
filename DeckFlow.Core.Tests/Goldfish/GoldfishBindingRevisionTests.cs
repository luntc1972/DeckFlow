using System.Text.Json;
using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Manabase;
using Xunit;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishBindingRevisionTests
{
    private const string Urza = "Urza, Lord High Artificer";
    private const string Sisay = "Captain Sisay";
    private const string UrzaMana = "Tap an untapped artifact you control: Add {U}.";
    private const string UrzaPlay = "{5}: Shuffle your library, then exile the top card. Until end of turn, you may play that card without paying its mana cost.";
    private const string SisaySearch = "{T}: Search your library for a legendary card, reveal that card, put it into your hand, then shuffle.";

    private static string Construct(string subject) =>
        $"When {subject} enters, create a 0/0 colorless Construct artifact creature token with \"This token gets +1/+1 for each artifact you control.\"";

    private static object Token(string line, string token = "construct") =>
        new { line, when = "enters", @do = new[] { new { action = "createToken", token } } };

    private static object Search(string line) =>
        new { line, when = "enters", @do = new[] { new { action = "searchLibrary", find = new { types = new[] { "artifact" } }, to = "hand" } } };

    private static GoldfishCard Profile(string name, string text, params object[] rules)
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var json = name == Urza
                ? JsonSerializer.Serialize(new
                {
                    card = name,
                    note = "Test.",
                    rules,
                    artifactMana = new { line = UrzaMana, color = "blue" },
                    shuffleExile = new { line = UrzaPlay, cost = "{5}", duration = "untilEndOfTurn", playFree = true },
                })
                : name == Sisay
                    ? JsonSerializer.Serialize(new
                    {
                        card = name,
                        note = "Test.",
                        rules,
                        activation = new
                        {
                            line = SisaySearch,
                            tap = true,
                            action = "searchLibrary",
                            find = new { supertypes = new[] { "legendary" } },
                            to = "hand",
                        },
                    })
                    : JsonSerializer.Serialize(new { card = name, note = "Test.", rules });
            File.WriteAllText(Path.Combine(folder.FullName, "test.json"), json);
            var deck = GoldfishCardProfiler.Profile([
                new DeckCardEntry { Card = GoldfishCardProfilerTests.Card("Leader", "Creature", ""), IsCommander = true, Quantity = 1 },
                new DeckCardEntry { Card = GoldfishCardProfilerTests.Card(name, "Legendary Creature", text), Quantity = 1 },
                new DeckCardEntry { Card = GoldfishCardProfilerTests.Card("Filler", "Creature", ""), Quantity = 59 }
            ], cardRules: GoldfishCardRules.Load(folder.FullName));
            return deck.Library[0];
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [Theory]
    [InlineData("Scout, the Wise")]
    [InlineData("Scout")]
    [InlineData("this creature")]
    public void Profile_SelfEntrySubject_BindsConstructExactlyOnce(string subject)
    {
        string line = Construct(subject);
        var card = Profile("Scout, the Wise", line, Token(line));

        Assert.Equal(GoldfishScalingToken.All["construct"], Assert.Single(Assert.Single(card.Rules).Actions).Token);
        Assert.DoesNotContain(card.Effects, effect => effect.Kind == GoldfishCard.EffectKind.Tokens);
        Assert.Throws<InvalidDataException>(() => Profile("Scout, the Wise", line, Token(line, "gnomeSoldier")));
    }

    [Theory]
    [InlineData("this creature")]
    [InlineData("Scout, the Wise")]
    public void Profile_ChangedSizingClause_DoesNotDisplaceGenericEffect(string subject)
    {
        string line = Construct(subject).Replace("+1/+1", "+2/+2");
        Assert.Throws<InvalidDataException>(() => Profile("Scout, the Wise", line, Token(line)));
    }

    [Fact]
    public void Profile_SisayWithUnrelatedLine_BindsSearchAndEntryOnce()
    {
        string line = Construct(Sisay);
        var card = Profile(Sisay, $"{line}\n{SisaySearch}", Token(line));
        Assert.Equal(line, Assert.Single(card.Rules).Line);
        Assert.False(GoldfishRuleOwnership.OwnsNativeLine(card, SisaySearch));
        Assert.Single(card.Effects, effect => effect.ActivationCost is not null);
        Assert.Throws<InvalidDataException>(() => Profile(Sisay, SisaySearch, Search(SisaySearch)));
    }

    [Fact]
    public void Resolve_SisayWithConstruct_TriggersOnceAndKeepsPaidSearch()
    {
        string line = Construct("this creature");
        var sisay = Profile(Sisay, $"{line}\n{SisaySearch}", Token(line)) with { HasHaste = true };
        var decks = Create();
        decks[2] = Deck([Blank], [sisay, Blank, Blank, Blank, Blank, Blank, Blank, Land with { IsLegendary = true }]);
        var game = new TableGame(decks, 7, 0, [2, 0, 3, 1], new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true });
        var player = game.Seats[2].Player;
        player.Open();
        player.Hand.Remove(1);
        player.Resolve(1);
        player.Policy.Activate();

        Assert.Single(player.Board, p => p.Card.Name == "Construct");
        Assert.Contains(8, player.Hand);
        Assert.True(player.Board[0].Tapped);
    }

    [Fact]
    public void Load_UrzaOverrideMissingLibraryAbility_RejectsPartialReplacement()
    {
        var json = JsonSerializer.Serialize(new
        {
            card = Urza,
            note = "Missing activation.",
            rules = new[] { Token(Construct("Urza")) },
            artifactMana = new { line = UrzaMana, color = "blue" },
        });
        var error = Assert.Throws<InvalidDataException>(() => GoldfishMerchantTests.LocalRules(json));
        Assert.Contains("shuffleExile", error.Message);
    }

    [Fact]
    public void Profile_UrzaWithUnrelatedLine_BindsBothActivationsOnce()
    {
        string token = Construct("Urza");
        const string other = "When Urza enters, consult the stars.";
        string oracle = $"{token}\n{UrzaMana}\n{UrzaPlay}\n{other}";
        var card = Profile(Urza, oracle, Token(token), Search(other));

        Assert.Equal(2, card.Rules.Count);
        foreach (string line in new[] { UrzaMana, UrzaPlay })
        {
            Assert.False(GoldfishRuleOwnership.OwnsNativeLine(card, line));
            Assert.Throws<InvalidDataException>(() => Profile(Urza, oracle, Token(token), Search(line)));
        }

        Assert.Throws<InvalidDataException>(() => Profile(Urza, oracle, Token(token, "gnomeSoldier")));
        Assert.Throws<InvalidDataException>(() => Profile(Urza, oracle, Search(token)));
    }
}
