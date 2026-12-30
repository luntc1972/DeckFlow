using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Manabase;
using ManaColor = DeckFlow.Core.Goldfish.GoldfishCard.ManaColor;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Exercises opponent payments through actual spell casts on a four-seat table.</summary>
public sealed class GoldfishOpponentCastRuleTests
{
    private const string StudyLine = "Whenever an opponent casts a spell, you may draw a card unless that player pays {1}.";
    private const string SentinelLine = "Whenever an opponent casts their first noncreature spell each turn, " +
        "draw a card unless that player pays {X}, where X is this creature's power.";
    private static GoldfishCard Study { get; } = Read(Card("Rhystic Study", "Enchantment", StudyLine, "{2}{U}", 3));
    private static GoldfishCard Sentinel { get; } = Read(Card("Esper Sentinel", "Artifact Creature — Human Soldier",
        SentinelLine, "{W}", 1) with
    { Power = "1" });
    private static GoldfishCard Sorcery { get; } = Spell("Test spell", 0) with { Types = CardType.Sorcery };
    private static GoldfishCard Bear { get; } = Creature("Bear", 2);

    /// <summary>Each Study charges only the caster, once per spell, including creatures.</summary>
    [Theory]
    [InlineData(0, 2)]
    [InlineData(1, 1)]
    [InlineData(2, 0)]
    public void Cast_TwoStudies_SplitsPaymentsAndDraws(int available, int draws)
    {
        var (owner, caster, other) = Open([Study, Study, Sorcery], [Bear]);
        Deploy(owner, 1);
        Deploy(owner, 2);
        Assert.True(owner.Cast(3));
        Assert.Equal(4, owner.Hand.Count);

        caster.Mana.Float(new Mana(ManaColor.Green, available));
        other.Mana.Float(new Mana(ManaColor.Green, 2));
        Assert.True(caster.Cast(1));
        Assert.Equal(4 + draws, owner.Hand.Count);
        Assert.Equal(0, caster.Mana.Available);
        Assert.Equal(2, other.Mana.Available);
    }

    /// <summary>The first noncreature is tracked per opponent even on somebody else's turn.</summary>
    [Fact]
    public void Cast_CreaturesAndRepeatedSpells_SentinelResetsForEveryOpponentEachTurn()
    {
        var (owner, caster, other) = Open([Sentinel, Sorcery], [Bear, Sorcery, Bear, Sorcery, Sorcery], [Sorcery, Sorcery]);
        Deploy(owner, 1);
        Assert.True(owner.Cast(2));
        Assert.True(caster.Cast(1));
        Assert.Equal(5, owner.Hand.Count);
        Assert.True(caster.Cast(2));
        Assert.Equal(6, owner.Hand.Count);
        Assert.True(caster.Cast(3));
        Assert.True(caster.Cast(4));
        Assert.Equal(6, owner.Hand.Count);
        Assert.True(other.Cast(1));
        Assert.Equal(7, owner.Hand.Count);

        foreach (var player in new[] { owner, caster, other })
        {
            player.BeginTurnState();
        }

        Assert.True(other.Cast(2));
        Assert.True(caster.Cast(5));
        Assert.Equal(9, owner.Hand.Count);
    }

    /// <summary>Entering late cannot grant an extra first spell, even when the first was countered.</summary>
    [Fact]
    public void Cast_CounteredFirstNoncreature_TriggersStudyAndConsumesSentinelOpportunity()
    {
        var counter = TableAnswerTestDecks.Interaction("Counter target spell.");
        var (owner, caster, _) = Open([Study, counter, Sentinel], [Creature("Threat", 10), Sorcery with { ManaValue = 5 }, Sorcery]);
        Deploy(owner, 1);
        Deploy(caster, 1);
        owner.Mana.Float(new Mana(ManaColor.Blue, 1));

        Assert.False(caster.Cast(2, free: true));
        Assert.Equal(1, ((TableGame.Seat)caster.Driver).SpellsCountered);
        Assert.DoesNotContain(2, owner.Hand);
        Assert.Equal(6, owner.Hand.Count);

        Deploy(owner, 3);
        Assert.True(caster.Cast(3));
        Assert.Equal(6, owner.Hand.Count);
    }

    /// <summary>The extra payment must not overwrite the colors used for Sunburst.</summary>
    [Fact]
    public void Cast_PentadPrismPaysStudy_RetainsOriginalSunburst()
    {
        var prism = Read(Card("Pentad Prism", "Artifact", "Sunburst", "{2}", 2));
        var (owner, caster, _) = Open([Study], [prism]);
        Deploy(owner, 1);
        caster.Mana.Float(new Mana(ManaColor.Green, 1));
        caster.Mana.Float(new Mana(ManaColor.White, 1));
        caster.Mana.Float(new Mana(ManaColor.Blue, 1));
        Assert.True(caster.Mana.Pay(prism.CastingCost));
        Assert.Equal(2, caster.Mana.PaidColorCount);

        Assert.True(caster.Cast(1));

        Assert.Equal(2, Assert.Single(caster.Board).Charge);
        Assert.Equal(2, caster.Mana.Available); // Only the two Prism counters remain.
        Assert.Equal(6, owner.Hand.Count);
    }

    /// <summary>Payment uses current power and never partially spends insufficient mana.</summary>
    [Theory]
    [InlineData(-1, 0, 0, 0)]
    [InlineData(0, 1, 0, 0)]
    [InlineData(2, 2, 2, 1)]
    [InlineData(2, 4, 1, 0)]
    public void Cast_SentinelPowerChanges_ChargesActualPower(int boost, int available, int left, int draws)
    {
        var (owner, caster, _) = Open([Sentinel], [Sorcery, Sorcery]);
        Deploy(owner, 1);
        caster.Mana.Float(new Mana(ManaColor.Green, available));
        Assert.Single(owner.Board).TemporaryPower = boost;
        Assert.True(caster.Cast(1));
        Assert.True(caster.Cast(2));

        Assert.Equal(6 + draws, owner.Hand.Count);
        Assert.Equal(left, caster.Mana.Available);
    }

    /// <summary>The payment sees both creatures before a spell can remove them in either order.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Cast_SentinelAndAnthemLeave_UsesPowerBeforeResolution(bool anthemFirst)
    {
        var anthem = Creature("Banner bearer", 2, new Effect(EffectKind.TeamPump, Trigger.Continuous, 2));
        var (owner, caster, _) = Open(anthemFirst ? [anthem, Sentinel] : [Sentinel, anthem], [Sorcery]);
        Deploy(owner, 1);
        Deploy(owner, 2);
        caster.Mana.Float(new Mana(ManaColor.Green, 2));
        using (caster.Driver.DeferCastTriggers())
        {
            Assert.True(caster.Cast(1));
            owner.RemoveFromBoard(owner.Board[0]);
            owner.RemoveFromBoard(Assert.Single(owner.Board));
        }

        Assert.Equal(6, owner.Hand.Count);
        Assert.Equal(2, caster.Mana.Available);
    }

    /// <summary>Neither the spell nor the spell it discovers can pay with Treasure made later.</summary>
    [Fact]
    public void Cast_DiscoverThenMakeTreasure_CannotPayEitherTriggerWithFutureMana()
    {
        var discover = Sorcery with
        {
            Effects = [new Effect(EffectKind.Discover, Trigger.Resolution, 2), new Effect(EffectKind.Treasure, Trigger.Resolution, 2)],
        };
        var (owner, caster, _) = Open([Study], [discover, Blank, Blank, Blank, Blank, Blank, Blank, Bear]);
        Deploy(owner, 1);
        Assert.True(caster.Cast(1));
        Assert.Equal(2, caster.SpellsCastThisTurn);
        Assert.Equal(8, owner.Hand.Count);
        Assert.Equal(2, caster.Mana.Available);
    }

    /// <summary>A local fixed amount is independent of the bundled name and cost.</summary>
    [Theory]
    [InlineData(1, 1, 1)]
    [InlineData(3, 1, 0)]
    public void Cast_CustomTwoManaRule_UsesConfiguredCost(int available, int left, int draws)
    {
        const string line = "Whenever an opponent casts a spell, draw a card unless that player pays {2}.";
        var rules = LocalRules($$"""
            {"card":"Toll Keeper","note":"Charge two.","rules":[
              {"line":"{{line}}","when":"opponentCastsSpell","scope":"any",
               "do":[{"action":"drawUnlessPaid","cost":2,"choice":"required"}]}]}
            """);
        var keeper = Read(Card("Toll Keeper", "Enchantment", line, "{2}", 2), rules);
        var (owner, caster, _) = Open([keeper], [Sorcery]);
        Deploy(owner, 1);
        caster.Mana.Float(new Mana(ManaColor.Green, available));
        Assert.True(caster.Cast(1));
        Assert.Equal(6 + draws, owner.Hand.Count);
        Assert.Equal(left, caster.Mana.Available);
    }

    /// <summary>Overriding or disabling Study must also suppress any native fallback.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Cast_DeclinedOrDisabledStudy_NeitherChargesNorDraws(bool disabled)
    {
        var rules = LocalRules(disabled ? """{"card":"Rhystic Study","enabled":false}""" : $$"""
            {"card":"Rhystic Study","note":"Decline the draw.","rules":[
              {"line":"{{StudyLine}}","when":"opponentCastsSpell","scope":"any",
               "do":[{"action":"drawUnlessPaid","cost":1,"choice":"decline"}]}]}
            """);
        var study = Read(Card("Rhystic Study", "Enchantment", StudyLine, "{2}{U}", 3), rules);
        var (owner, caster, _) = Open([study], [Sorcery, Sorcery]);
        Deploy(owner, 1);
        Assert.True(caster.Cast(1));
        Assert.Equal(6, owner.Hand.Count);
        caster.Mana.Float(new Mana(ManaColor.Green, 1));
        Assert.True(caster.Cast(2));
        Assert.Equal(1, caster.Mana.Available);
    }

    private static GoldfishCardRules LocalRules(string document)
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            File.WriteAllText(Path.Combine(folder.FullName, "rule.json"), document);
            return GoldfishCardRules.Load(folder.FullName);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    private static GoldfishCard Read(ScryfallCardData card, GoldfishCardRules? rules = null)
    {
        var deck = GoldfishCardProfiler.Profile([
            new DeckCardEntry { Card = Card("Captain", "Legendary Creature", ""), Quantity = 1, IsCommander = true },
            new DeckCardEntry { Card = card, Quantity = 1 },
            new DeckCardEntry { Card = Card("Filler", "Artifact", ""), Quantity = 59 },
        ], cardRules: rules);
        return deck.Library.Single(entry => entry.Name == card.Name);
    }

    private static (GoldfishPlayer Owner, GoldfishPlayer Caster, GoldfishPlayer Other) Open(
        GoldfishCard[] owner, GoldfishCard[] caster, GoldfishCard[]? other = null)
    {
        var decks = Create();
        decks[2] = Deck([Blank], owner);
        decks[0] = Deck([Blank], caster);
        decks[3] = Deck([Blank], other ?? []);
        var game = new TableGame(decks, 7, 0, [2, 0, 3, 1], new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true });
        foreach (var seat in game.Seats)
        {
            seat.Player.Open();
        }

        return (game.Seats[2].Player, game.Seats[0].Player, game.Seats[3].Player);
    }

    private static void Deploy(GoldfishPlayer player, int id)
    {
        Assert.True(player.Hand.Remove(id));
        player.Resolve(id);
    }
}
