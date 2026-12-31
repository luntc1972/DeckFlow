using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Manabase;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Checks card rules reacting to opponents at cast time.</summary>
public sealed class GoldfishFixedCastRuleTests
{
    private const string Kambal = "Kambal, Consul of Allocation";
    private const string KambalLine = "Whenever an opponent casts a noncreature spell, that player loses 2 life and you gain 2 life.";
    private const string Queen = "The Queen of Dale";
    private const string QueenLine = "Whenever an opponent casts their first noncreature spell each turn, you recruit.";
    private static GoldfishCard Sorcery { get; } = Spell("Test spell", 0) with { Types = GoldfishCard.CardType.Sorcery };

    [Fact]
    public void Cast_KambalAndQueen_DrainOnlyTheCasterAndRecruitOnTheirFirstNoncreature()
    {
        var kambal = Read(Kambal, KambalLine);
        var queen = Read(Queen, QueenLine);
        Assert.Single(kambal.Rules);
        Assert.Single(queen.Rules);
        var (owner, caster, other) = Open(kambal, queen);
        Assert.True(caster.Player.Cast(1));
        Assert.Equal(40, owner.Life);
        Assert.Equal(2, owner.Player.Board.Count);

        Assert.True(caster.Player.Cast(2));
        Assert.True(caster.Player.Cast(3));
        Assert.Equal(44, owner.Life);
        Assert.Equal(36, caster.Life);
        Assert.Equal(40, other.Life);
        Assert.Equal(3, owner.Player.Board.Count);

        Assert.True(other.Player.Cast(2));
        Assert.Equal(46, owner.Life);
        Assert.Equal(38, other.Life);
        Assert.Equal(4, owner.Player.Board.Count);
    }

    [Fact]
    public void Cast_KambalEliminatesCaster_UnpaidDrawAndRecruitStillResolve()
    {
        var tax = Local("Tax", "firstNoncreatureEachTurn", """{"action":"drawUnlessPaid","cost":1,"choice":"required"}""");
        var (owner, caster, _) = Open(Read(Kambal, KambalLine), Read(Queen, QueenLine), tax);
        caster.Life = 2;

        Assert.False(caster.Player.Cast(2));

        Assert.NotNull(caster.Loss);
        Assert.Equal(42, owner.Life);
        Assert.Equal(5, owner.Player.Hand.Count);
        Assert.Equal(4, owner.Player.Board.Count);
    }

    [Fact]
    public void Cast_DisabledKambalAndQueen_DoNotUseNativeFallbacks()
    {
        var (owner, caster, _) = Open(
            Read(Kambal, KambalLine, $$"""{"card":"{{Kambal}}","enabled":false}"""),
            Read(Queen, QueenLine, $$"""{"card":"{{Queen}}","enabled":false}"""));
        Assert.True(caster.Player.Cast(2));
        Assert.Equal(40, owner.Life);
        Assert.Equal(40, caster.Life);
        Assert.Equal(2, owner.Player.Board.Count);
    }

    [Fact]
    public void Cast_FixedAndPaymentRules_EachTriggersInItsOwnScope()
    {
        var gain = Local("Watcher", "any", """{"action":"gainLife","count":2,"choice":"required"}""");
        var food = Local("Vendor", "noncreature", """{"action":"createToken","token":"food","count":1}""");
        var draw = Local("Scholar", "firstNoncreatureEachTurn", """{"action":"draw","count":1,"choice":"accept"}""");
        var tax = Local("Tax", "noncreature", """{"action":"drawUnlessPaid","cost":1,"choice":"required"}""");
        var (owner, caster, _) = Open(gain, food, draw, tax);

        Assert.True(caster.Player.Cast(1));
        Assert.Equal(42, owner.Life);
        Assert.Equal(3, owner.Player.Hand.Count);
        Assert.True(caster.Player.Cast(2));
        Assert.True(caster.Player.Cast(3));
        Assert.Equal(46, owner.Life);
        Assert.Equal(2, owner.Player.TokenCount(GoldfishTokenType.Food));
        Assert.Equal(6, owner.Player.Hand.Count);
    }

    private static GoldfishCard Local(string name, string scope, string action)
    {
        const string line = "Whenever an opponent casts a spell, consult the stars.";
        return Read(name, line, $$"""
            {"card":"{{name}}","note":"Watch spells.","rules":[{"line":"{{line}}",
                "when":"opponentCastsSpell","scope":"{{scope}}","do":[{{action}}]}]}
            """);
    }

    private static GoldfishCard Read(string name, string line, string? document = null)
    {
        var rules = GoldfishCardRules.Default;
        if (document is not null)
        {
            var folder = Directory.CreateTempSubdirectory();
            try
            {
                File.WriteAllText(Path.Combine(folder.FullName, "rule.json"), document);
                rules = GoldfishCardRules.Load(folder.FullName);
            }
            finally
            {
                folder.Delete(recursive: true);
            }
        }

        var deck = GoldfishCardProfiler.Profile([
            new DeckCardEntry { Card = Card("Captain", "Legendary Creature", ""), Quantity = 1, IsCommander = true },
            new DeckCardEntry { Card = Card(name, "Legendary Creature", line, "{W}", 1), Quantity = 1 },
            new DeckCardEntry { Card = Card("Filler", "Artifact", ""), Quantity = 59 },
        ], cardRules: rules);
        return deck.Library.Single(entry => entry.Name == name);
    }

    private static (TableGame.Seat Owner, TableGame.Seat Caster, TableGame.Seat Other) Open(params GoldfishCard[] listeners)
    {
        var decks = Create();
        decks[2] = Deck([Blank], listeners);
        decks[0] = Deck([Blank], [Creature("Bear", 2), Sorcery, Sorcery]);
        decks[3] = decks[0];
        var game = new TableGame(decks, 7, 0, [2, 0, 3, 1], new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true });
        foreach (var seat in game.Seats)
        {
            seat.Player.Open();
        }
        var owner = game.Seats[2].Player;
        for (int id = 1; id <= listeners.Length; id++)
        {
            Assert.True(owner.Hand.Remove(id));
            owner.Resolve(id);
        }
        return (game.Seats[2], game.Seats[0], game.Seats[3]);
    }
}
