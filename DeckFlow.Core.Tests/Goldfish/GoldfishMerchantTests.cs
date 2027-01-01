using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Manabase;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Checks ownership of The Cabbage Merchant's separate cast and combat triggers.</summary>
public sealed class GoldfishMerchantTests
{
    private const string Merchant = "The Cabbage Merchant";
    private const string CastLine = "Whenever an opponent casts a noncreature spell, create a Food token.";
    private const string DamageLine = "Whenever a creature deals combat damage to you, sacrifice a Food token.";
    private const string ManaLine = "Tap two untapped Foods you control: Add one mana of any color.";

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Cast_OpponentNoncreatureSpell_OnlyEnabledRulesCreateAndConsumeFood(bool stack, bool disabled)
    {
        var merchant = ProfileMerchant(disabled
            ? LocalRules($$"""{"card":"{{Merchant}}","enabled":false}""")
            : GoldfishCardRules.Default);
        var observed = new List<int>();
        GoldfishPlayer? observer = null;
        var sorcery = Spell("Test spell", 0) with { Types = CardType.Sorcery };
        var decks = Create();
        decks[0] = Deck([Blank], [merchant, sorcery]);
        decks[1] = Deck([Blank], [Creature("Bear", 2) with { HasHaste = true }, sorcery]);
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true },
            stackPilot: stack ? new GoldfishStackPilot
            {
                UseCardModels = true,
                BeforePriority = _ =>
                {
                    if (observer is not null)
                    {
                        observed.Add(observer.ResourceTokenCount(GoldfishTokenType.Food));
                    }
                },
            } : null);

        var owner = game.Seats[0].Player;
        int Food() => owner.ResourceTokenCount(GoldfishTokenType.Food);
        bool checkedDamage = false;
        game.Run(default, active =>
        {
            if (game.Turn == 1)
            {
                Assert.True(owner.Cast(1, free: true));
                Assert.True(owner.Cast(2, free: true));
                Assert.Equal(0, Food());
            }
            if (game.Turn == 2)
            {
                Assert.True(active.Player.Cast(1, free: true));
                Assert.Equal(0, Food());
                observer = owner;
                Assert.True(active.Player.Cast(2, free: true));
                observer = null;
                if (stack && !disabled)
                {
                    // Players get priority before the Food trigger resolves and again above the original spell.
                    Assert.NotEmpty(observed);
                    Assert.Equal(0, observed[0]);
                    Assert.Equal(1, observed[^1]);
                }
                Assert.Equal(disabled ? 0 : 1, Food());

                // A disabled card must leave even a pre-existing token alone.
                owner.MakeTokens(GoldfishTokenType.Food, 1);
                // The Merchant is the largest threat, but cannot block while tapped.
                owner.Tap(owner.Board.Single(piece => piece.Card.Name == Merchant));
                double before = game.Seats[0].Life;
                TableCombat.Attack(game, active, [active.Player.Board.Single(piece => piece.Card.Name == "Bear")]);
                Assert.Equal(before - 2, game.Seats[0].Life);
                Assert.Equal(1, Food());
                checkedDamage = true;
            }
        });

        Assert.True(checkedDamage);
        if (disabled)
        {
            Assert.Empty(merchant.Rules);
        }
        else
        {
            Assert.Equal([CastLine, DamageLine, ManaLine], merchant.Rules.Select(rule => rule.Line));
        }
    }

    [Fact]
    public void Cast_MerchantFlashedInResponse_OnlySeesLaterSpells()
    {
        var merchant = ProfileMerchant(GoldfishCardRules.Default) with { CastingCost = new GoldfishCard.Cost() };
        var sorcery = Spell("Test spell", 0) with { Types = CardType.Sorcery };
        var decks = Create();
        decks[0] = Deck([Blank], [sorcery, sorcery]);
        decks[1] = Deck([Blank], [GoldfishStaticGrantTests.FlashSource, merchant]);
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true });

        bool checkedResponse = false;
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            var owner = game.Seats[1].Player;
            Assert.True(owner.Cast(1, free: true));
            Assert.True(active.Player.Cast(1, free: true));
            Assert.Contains(owner.Board, piece => piece.Card.Name == Merchant);
            Assert.Equal(0, owner.ResourceTokenCount(GoldfishTokenType.Food));
            Assert.True(active.Player.Cast(2, free: true));
            Assert.Equal(1, owner.ResourceTokenCount(GoldfishTokenType.Food));
            checkedResponse = true;
        });
        Assert.True(checkedResponse);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Combat_TwoCreaturesConnect_QueuesOneTypedSacrificeForEach(bool stack)
    {
        const string name = "Mysterious Curator";
        const string line = "Whenever a creature deals combat damage to you, sacrifice a Clue token.";
        var rules = LocalRules($$"""
            {
              "card": "{{name}}",
              "note": "Lose one Clue for each creature that connects.",
              "rules": [
                { "line": "{{line}}", "when": "creatureDealsCombatDamageToYou",
                  "do": [{ "action": "sacrificeToken", "token": "clue" }] }
              ]
            }
            """);
        var listener = ProfileListener(rules, name, line);
        var decks = Create();
        decks[0] = Deck([Blank], [listener]);
        decks[1] = Deck([Blank], [Creature("Bear", 2) with { HasHaste = true }, Creature("Cat", 1) with { HasHaste = true }]);
        var observed = new List<int>();
        GoldfishPlayer? observer = null;
        var pilot = new GoldfishStackPilot
        {
            UseCardModels = true,
            BeforePriority = _ =>
            {
                if (observer is not null)
                {
                    int clues = observer.ResourceTokenCount(GoldfishTokenType.Clue);
                    observed.Add(clues);
                    // Both abilities are already on the stack. Removing the listener cannot undo the second.
                    if (clues == 2 && observer.Board.FirstOrDefault(piece => piece.Card.Name == name) is { } source)
                    {
                        observer.Remove(source);
                    }
                }
            },
        };
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: stack ? pilot : null);
        var owner = game.Seats[0].Player;
        bool checkedDamage = false;
        game.Run(default, active =>
        {
            if (game.Turn == 1)
            {
                Assert.True(owner.Cast(1, free: true));
                owner.Tap(owner.Board.Single(piece => piece.Card.Name == name));
                owner.MakeTokens(GoldfishTokenType.Clue, 3);
                owner.MakeTokens(GoldfishTokenType.Food, 1);
            }
            if (game.Turn == 2)
            {
                Assert.True(active.Player.Cast(1, free: true));
                Assert.True(active.Player.Cast(2, free: true));
                double before = game.Seats[0].Life;
                observer = owner;
                TableCombat.Attack(game, active, active.Player.Board.Where(piece => piece.Card.Name is "Bear" or "Cat").ToArray());
                observer = null;
                Assert.Equal(before - 3, game.Seats[0].Life);
                Assert.Equal(1, owner.ResourceTokenCount(GoldfishTokenType.Clue));
                Assert.Equal(1, owner.ResourceTokenCount(GoldfishTokenType.Food));
                if (stack)
                {
                    Assert.Equal([3, 2, 1], observed.Distinct());
                }
                checkedDamage = true;
            }
        });
        Assert.True(checkedDamage);
    }

    [Fact]
    public void Load_OverrideOmitsOnlyCombatTrigger_RejectsPartialDefinition()
    {
        var error = Assert.Throws<InvalidDataException>(() => LocalRules($$"""
            {
              "card": "{{Merchant}}",
              "note": "Omit combat damage.",
              "rules": [
                { "line": "{{CastLine}}", "when": "opponentCastsSpell", "scope": "noncreature",
                  "do": [{ "action": "createToken", "token": "food", "count": 1 }] },
                { "line": "{{ManaLine}}", "when": "manaAbility",
                  "do": [{ "action": "tapArtifactsForMana", "subtype": "food", "count": 2 }] }
              ]
            }
            """));
        Assert.Contains("partial override removes", error.Message);
        Assert.Contains(DamageLine, error.Message);
    }

    [Theory]
    [InlineData("""{"action":"sacrificeToken","token":"creature"}""")]
    [InlineData("""{"action":"sacrificeToken","token":"food","count":2}""")]
    [InlineData("""{"action":"sacrificeToken","token":"food"},{"action":"sacrificeToken","token":"clue"}""")]
    public void Load_UnsupportedDamageAction_RejectsRule(string actions)
    {
        var error = Assert.Throws<InvalidDataException>(() => LocalRules($$"""
            {
              "card": "Faulty Curator",
              "note": "Invalid token sacrifice.",
              "rules": [
                { "line": "{{DamageLine}}", "when": "creatureDealsCombatDamageToYou", "do": [{{actions}}] }
              ]
            }
            """));
        Assert.Contains("rules[0].do", error.Message);
    }

    internal static GoldfishCard ProfileMerchant(GoldfishCardRules rules) =>
        ProfileListener(rules, Merchant, CastLine + "\n" + DamageLine + "\n" + ManaLine);

    private static GoldfishCard ProfileListener(GoldfishCardRules rules, string name, string text)
    {
        var source = Card(name, "Legendary Creature — Human Citizen", text, "{2}{G}", 3) with
        {
            Power = "2",
            Toughness = "2",
        };
        var deck = GoldfishCardProfiler.Profile([
            new DeckCardEntry { Card = Card("Captain", "Legendary Creature", ""), Quantity = 1, IsCommander = true },
            new DeckCardEntry { Card = source, Quantity = 1 },
            new DeckCardEntry { Card = Card("Filler", "Artifact", ""), Quantity = 59 },
        ], cardRules: rules);
        return deck.Library.Single(card => card.Name == name);
    }

    internal static GoldfishCardRules LocalRules(string json)
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            File.WriteAllText(Path.Combine(folder.FullName, "rule.json"), json);
            return GoldfishCardRules.Load(folder.FullName);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }
}
