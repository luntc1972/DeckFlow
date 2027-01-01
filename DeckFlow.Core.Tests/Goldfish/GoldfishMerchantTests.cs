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
    public void Cast_OpponentNoncreatureSpell_OnlyEnabledRuleCreatesFoodAndDamageStillConsumesIt(bool stack, bool disabled)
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

                // Seed an extra token so the disabled case still tests the independent damage ability.
                owner.MakeTokens(GoldfishTokenType.Food, 1);
                // Make the Merchant's controller the only lethal target and leave no blocker.
                owner.Tap(owner.Board.Single(piece => piece.Card.Name == Merchant));
                game.Seats[0].Life = 2;
                TableCombat.Attack(game, active, [active.Player.Board.Single(piece => piece.Card.Name == "Bear")]);
                Assert.True(game.Seats[0].Life <= 0);
                Assert.Equal(disabled ? 0 : 1, Food());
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
            Assert.Equal(CastLine, Assert.Single(merchant.Rules).Line);
        }
    }

    [Fact]
    public void Cast_MerchantFlashedInResponse_OnlySeesLaterSpells()
    {
        var merchant = ProfileMerchant(GoldfishCardRules.Default) with { CastingCost = new GoldfishCard.Cost() };
        var sorcery = Spell("Test spell", 0) with { Types = CardType.Sorcery };
        var decks = Create();
        decks[0] = Deck([Blank], [sorcery, sorcery]);
        decks[1] = Deck([Blank], [Creature("High Fae Trickster", 4), merchant]);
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

    [Fact]
    public void Profile_LocalOverrideCannotClaimDamageLine_RejectsDuplicateOwner()
    {
        var rules = LocalRules($$"""
            {
              "card": "{{Merchant}}",
              "note": "Attempts to take over a native combat trigger.",
              "rules": [
                { "line": "{{CastLine}}", "when": "opponentCastsSpell", "scope": "noncreature",
                  "do": [{ "action": "createToken", "token": "food", "count": 1 }] },
                { "line": "{{DamageLine}}", "when": "enters", "do": [{ "action": "draw", "count": 1, "choice": "required" }] }
              ]
            }
            """);
        var error = Assert.Throws<InvalidDataException>(() => ProfileMerchant(rules));
        Assert.Contains("native ability owns this line", error.Message);
    }

    private static GoldfishCard ProfileMerchant(GoldfishCardRules rules)
    {
        string text = CastLine + "\n" + DamageLine + "\n" + ManaLine;
        var source = Card(Merchant, "Legendary Creature — Human Citizen", text, "{2}{G}", 3) with
        {
            Power = "2",
            Toughness = "2",
        };
        var deck = GoldfishCardProfiler.Profile([
            new DeckCardEntry { Card = Card("Captain", "Legendary Creature", ""), Quantity = 1, IsCommander = true },
            new DeckCardEntry { Card = source, Quantity = 1 },
            new DeckCardEntry { Card = Card("Filler", "Artifact", ""), Quantity = 59 },
        ], cardRules: rules);
        return deck.Library.Single(card => card.Name == Merchant);
    }

    private static GoldfishCardRules LocalRules(string json)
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
