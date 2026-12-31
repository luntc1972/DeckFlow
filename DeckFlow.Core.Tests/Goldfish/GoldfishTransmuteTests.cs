using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Manabase;
using Xunit;
using ManaColor = DeckFlow.Core.Goldfish.GoldfishCard.ManaColor;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Transmute is a printed ability usable in any deck.</summary>
public sealed class GoldfishTransmuteTests
{
    /// <summary>Each printed cost trades the source for a card of its own mana value.</summary>
    [Theory]
    [InlineData("Brainspoil", "Sorcery", "{3}{B}{B}", 5, "{1}{B}{B}")]
    [InlineData("Clutch of the Undercity", "Instant", "{1}{U}{U}{B}", 4, "{1}{U}{B}")]
    [InlineData("Dimir House Guard", "Creature", "{3}{B}", 4, "{1}{B}{B}")]
    [InlineData("Dimir Infiltrator", "Creature", "{U}{B}", 2, "{1}{U}{B}")]
    [InlineData("Dimir Machinations", "Sorcery", "{2}{B}", 3, "{1}{B}{B}")]
    [InlineData("Dizzy Spell", "Instant", "{U}", 1, "{1}{U}{U}")]
    [InlineData("Drift of Phantasms", "Creature", "{2}{U}", 3, "{1}{U}{U}")]
    [InlineData("Ethereal Usher", "Creature", "{5}{U}", 6, "{1}{U}{U}")]
    [InlineData("Grozoth", "Creature", "{6}{U}{U}{U}", 9, "{1}{U}{U}")]
    [InlineData("Muddle the Mixture", "Instant", "{U}{U}", 2, "{1}{U}{U}")]
    [InlineData("Netherborn Phalanx", "Creature", "{5}{B}", 6, "{1}{B}{B}")]
    [InlineData("Perplex", "Instant", "{1}{U}{B}", 3, "{1}{U}{B}")]
    [InlineData("Shred Memory", "Instant", "{1}{B}", 2, "{1}{B}{B}")]
    [InlineData("Tolaria West", "Land", "", 0, "{1}{U}{U}")]
    public void Activate_PrintedCost_DiscardsAndFindsEqualManaValue(
        string name, string type, string cost, int value, string transmute)
    {
        var source = Profile(Card(name, type, $"Transmute {transmute}", cost, value)).Library[0];
        Assert.Null(GoldfishPlayer.ModelFor(name));
        Assert.Empty(source.Rules);
        Assert.Equal(GoldfishLineStatus.Read, Assert.Single(source.Lines).Status);
        Assert.Contains("Transmutes", source.SimulationNote);
        var player = Open([source], Spell("Miss", value + 1), value == 0 ? Land : Spell("Match", value));
        player.Mana.Float(new Mana(ManaColor.Green, 1));
        foreach (char pip in transmute.Where(c => c is 'U' or 'B'))
        {
            player.Mana.Float(new Mana(pip == 'U' ? ManaColor.Blue : ManaColor.Black, 1));
        }

        player.Policy.Activate();

        Assert.Contains(1, player.Graveyard);
        Assert.DoesNotContain(1, player.Hand);
        Assert.Contains(9, player.Hand);
        Assert.DoesNotContain(8, player.Hand);
        Assert.Equal(0, player.SpellsCastThisTurn);
        Assert.False(player.Mana.Pay(new Cost { Generic = 1 }));
    }

    /// <summary>Failed searches and failed payments leave the hand and available mana intact.</summary>
    [Theory]
    [InlineData(3, ManaColor.Blue, 4)]
    [InlineData(2, ManaColor.Blue, 3)]
    [InlineData(3, ManaColor.Green, 3)]
    public void Activate_NoMatchOrInsufficientMana_KeepsSourceAndFunds(int amount, ManaColor color, int value)
    {
        var player = Open([Drift], Spell("Candidate", value));
        player.Mana.Float(new Mana(color, amount));

        player.Policy.Activate();

        Assert.Contains(1, player.Hand);
        Assert.Empty(player.Graveyard);
        Assert.True(player.Mana.Pay(new Cost { Generic = amount }));
    }

    /// <summary>A second card may spend only the mana left after reserving a counterspell.</summary>
    [Theory]
    [InlineData(3, false)]
    [InlineData(5, true)]
    public void Activate_HoldingMuddle_ReservesTwoIslands(int lands, bool canSearch)
    {
        var west = Profile(Card("Tolaria West", "Land", "Transmute {1}{U}{U}", "", 0)).Library[0];
        var island = Land with { Name = "Island", LandMana = new Mana(ManaColor.Blue, 1), LandTypes = ManaColor.Blue };
        var player = Open([west, Muddle, .. Enumerable.Repeat(island, 5)], Land);
        ((TableGame.Seat)player.Driver).OwnTurns = 4;
        for (int id = 3; id < 3 + lands; id++)
        {
            player.Hand.Remove(id);
            player.EnterLand(id, forceTapped: false);
        }
        Assert.NotNull(player.Policy.TableReserve());

        player.Policy.Activate();

        Assert.Equal(canSearch, player.Hand.Contains(8));
        Assert.Contains(2, player.Hand);
        Assert.NotNull(player.Policy.TableReserve());
    }

    /// <summary>Discard can draw the chosen card before the search resolves.</summary>
    [Theory]
    [InlineData(3, 2)]
    [InlineData(2, 3)]
    public void Activate_DiscardDraw_CollectsTargetExactlyOnce(int first, int second)
    {
        var listener = Creature("Listener", 1, new Effect(EffectKind.Draw, Trigger.OwnCardDiscarded, 1))
            with
        { EffectLineIndexes = [0] };
        var game = OpenTableWithRival([Drift, listener], [Creature("Archivist of Oghma", 2)], Spell("First", first), Spell("Second", second));
        var player = game.Seats[2].Player;
        game.Seats[2].MainPhase = true;
        var rival = game.Seats[0].Player;
        rival.Open();
        Assert.True(rival.Hand.Remove(1));
        rival.Resolve(1);
        int before = rival.Hand.Count;
        player.Hand.Remove(2);
        player.Board.Add(new GoldfishPlayer.Permanent(player.Card(2), 2, 0, false, false, 1));
        player.Mana.Float(new Mana(ManaColor.Blue, 3));

        player.Policy.Activate();

        Assert.Equal(before + 1, rival.Hand.Count);
        Assert.Single(player.Hand, id => id == 8);
        Assert.Equal(second == 3, player.Hand.Contains(9));
        Assert.Equal(second == 3 ? 51 : 52, player.Library.Length);
    }

    /// <summary>Drift retains priority in either opener and Muddle can follow with spare mana.</summary>
    [Theory]
    [InlineData(true, 3)]
    [InlineData(false, 3)]
    [InlineData(false, 6)]
    public void Activate_MultipleSources_PrefersHigherValue(bool driftFirst, int mana)
    {
        var player = Open(driftFirst ? [Drift, Muddle] : [Muddle, Drift], Spell("Two", 2), Spell("Three", 3));
        player.Mana.Float(new Mana(ManaColor.Blue, mana));

        player.Policy.Activate();

        Assert.Contains(9, player.Hand);
        Assert.Equal(mana == 6, player.Hand.Contains(8));
        Assert.Contains(driftFirst ? 1 : 2, player.Graveyard);
    }

    /// <summary>A second policy pass cannot activate another copy of the same name this turn.</summary>
    [Fact]
    public void Activate_DuplicateNames_UsesOneCopyPerTurn()
    {
        var player = Open([Drift, Drift], Spell("First", 3), Spell("Second", 3));
        player.Mana.Float(new Mana(ManaColor.Blue, 6));

        player.Policy.Activate();
        player.Policy.Activate();

        Assert.Single(player.Graveyard);
        Assert.True(player.Mana.Pay(new Cost { Generic = 3 }));
    }

    /// <summary>The spell mode still counters only instants and sorceries.</summary>
    [Fact]
    public void Profile_MuddleWithReminder_RetainsCounterPredicate()
    {
        var card = Muddle;
        Assert.Equal(GoldfishLineStatus.Read, card.Lines[1].Status);
        Assert.True(TableCounterspell.Matches(card, Spell("Fast", 1) with { Types = CardType.Instant }));
        Assert.True(TableCounterspell.Matches(card, Spell("Slow", 1) with { Types = CardType.Sorcery }));
        Assert.False(TableCounterspell.Matches(card, Creature("Body", 1)));
    }

    /// <summary>Names alone and non-standalone or ambiguous text grant no ability.</summary>
    [Theory]
    [InlineData("Drift of Phantasms", "Flying\nDefender")]
    [InlineData("Muddle the Mixture", "Counter target instant or sorcery spell.")]
    [InlineData("Invalid", "Transmute {1}{U}{U} and draw a card.")]
    [InlineData("Invalid", "Transmute {1}{U}{U")]
    [InlineData("Invalid", "Transmute {1}{U}{U}\nTransmute {1}{B}{B}")]
    [InlineData("Invalid", "Other cards have Transmute {1}{U}{U}")]
    public void Profile_NoUniquePrintedAbility_DoesNotGrantTransmute(string name, string oracle)
    {
        var source = Profile(Card(name, "Instant", oracle, "{2}{U}", 3)).Library[0];
        Assert.Null(source.TransmuteCost);
        var player = Open([source], Spell("Two", 2), Spell("Three", 3));
        player.Mana.Float(new Mana(ManaColor.Blue, 3));
        player.Policy.Activate();
        Assert.Contains(1, player.Hand);
    }

    /// <summary>A back face is unavailable in hand.</summary>
    [Fact]
    public void Profile_TransmuteOnBackFace_IgnoresAbility()
    {
        var modal = Card("Front // Back", "Sorcery // Land", "", "{2}{U}", 3) with
        {
            Layout = "modal_dfc",
            CardFaces =
            [
                new ScryfallFaceData { Name = "Front", TypeLine = "Sorcery", ManaCost = "{2}{U}", OracleText = "Draw a card." },
                new ScryfallFaceData { Name = "Back", TypeLine = "Land", OracleText = "Transmute {1}{U}{U}" },
            ],
        };

        Assert.Null(Profile(modal).Library[0].TransmuteCost);
    }

    private static GoldfishCard Drift => Profile(Card("Drift of Phantasms", "Creature",
        "Defender\nFlying\nTransmute {1}{U}{U}", "{2}{U}", 3)).Library[0];

    private static GoldfishCard Muddle => Profile(Card("Muddle the Mixture", "Instant",
        "Counter target instant or sorcery spell.\nTransmute {1}{U}{U} ({1}{U}{U}, Discard this card: "
        + "Search your library for a card with the same mana value as this card, reveal it, put it into your hand, "
        + "then shuffle. Transmute only as a sorcery.)", "{U}{U}", 2)).Library[0];

    private static GoldfishPlayer Open(GoldfishCard[] sources, params GoldfishCard[] library) =>
        OpenTable(sources, library).Seats[2].Player;

    private static TableGame OpenTable(GoldfishCard[] sources, params GoldfishCard[] library) =>
        OpenTableWithRival(sources, [], library);

    private static TableGame OpenTableWithRival(GoldfishCard[] sources, GoldfishCard[] rival, params GoldfishCard[] library)
    {
        var decks = Create();
        if (rival.Length > 0)
        {
            decks[0] = Deck([Blank], rival);
        }
        // The default padding has mana value zero and would compete with Tolaria West's target.
        var padding = Enumerable.Repeat(Spell("Padding", 15), 60 - 7 - library.Length);
        decks[2] = Deck([Blank], [.. sources, .. Enumerable.Repeat(Blank, 7 - sources.Length), .. library, .. padding]);
        TableGame game = new(decks, 7, 0, [2, 0, 3, 1], new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true });
        var player = game.Seats[2].Player;
        player.Open();
        return game;
    }
}
