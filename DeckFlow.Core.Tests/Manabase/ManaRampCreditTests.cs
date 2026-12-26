using System.Collections.Generic;

using DeckFlow.Core.Manabase;

using Xunit;

namespace DeckFlow.Core.Tests;

/// <summary>
/// MQ-03 (rampCreditV2): the Karsten ramp/draw land-target credit (RampAndDrawUnderThree, −0.28
/// each) must, when the flag is on, count only REPEATABLE ramp + true card draw — not one-shot
/// rituals or Treasure-makers. Flag-off must match the historic broad predicate exactly.
/// </summary>
public sealed class ManaRampCreditTests
{
    private static CardFact Fact(string name, double mv, string typeLine, string oracle) => new()
    {
        Name = name,
        Quantity = 1,
        ManaValue = mv,
        TypeLine = typeLine,
        OracleText = oracle,
    };

    private static int Credit(CardFact card, bool v2) =>
        ManabaseClassifier.Classify(new[] { card }, isSingleton: true, rampCreditV2: v2).RampAndDrawUnderThree;

    public static IEnumerable<object[]> Cards() => new[]
    {
        // name, mv, typeLine, oracle, creditedV2, creditedBroad
        new object[] { "Dark Ritual", 1.0, "Instant", "Add {B}{B}{B}.", false, true },               // one-shot ritual: dropped in v2
        new object[] { "Jeska's Will", 3.0, "Sorcery", "Add {R} for each card...", false, false },    // MV>2: never counted (either way)
        new object[] { "Sol Ring", 1.0, "Artifact", "{T}: Add {C}{C}.", true, true },                 // mana permanent: kept
        new object[] { "Utopia Sprawl", 1.0, "Enchantment — Aura", "Enchant Forest ... Add {G}.", true, true }, // enchantment ramp: kept (broader than rock/dork)
        new object[] { "Rampant Growth", 2.0, "Sorcery", "Search your library for a basic land card, put it onto the battlefield tapped...", true, true }, // land-to-battlefield: kept even though sorcery
        new object[] { "Three Visits", 2.0, "Sorcery", "Search your library for a Forest card, put it onto the battlefield, then shuffle.", true, false }, // typed land search: the frozen flag-off rule still misses it
        new object[] { "Land Grant", 1.0, "Sorcery", "Search your library for a basic land card, reveal it, and put it into your hand.", false, true },        // land-to-HAND: dropped in v2
        new object[] { "Ponder", 1.0, "Sorcery", "Look at the top three cards ... draw a card.", true, true }, // cantrip: kept
        new object[] { "Wily Goblin", 2.0, "Creature — Goblin", "When Wily Goblin enters, create a Treasure token.", false, true }, // one-shot Treasure: dropped in v2
        // M4: an ETB-Treasure permanent carries the token's REMINDER text ("(...Add one mana...)").
        // That parenthetical must not read as the card's own repeatable mana ability → dropped in v2.
        new object[] { "Prosperous Innkeeper", 2.0, "Creature — Halfling Citizen", "When this creature enters, create a Treasure token. (It's an artifact with \"{T}, Sacrifice this token: Add one mana of any color.\")\nWhenever another creature you control enters, you gain 1 life.", false, true },
        // M4b: a permanent whose ONLY mana ability is a one-shot sacrifice ("{T}, Sacrifice ...: Add")
        // gives no persistent mana → dropped in v2 (Lotus Bloom, Lion's Eye Diamond, Chromatic Star).
        new object[] { "Lotus Bloom", 0.0, "Artifact", "Suspend 3—{0} (Rather than cast this card from your hand, pay {0} and exile it with three time counters on it. At the beginning of your upkeep, remove a time counter. When the last is removed, you may cast it without paying its mana cost.)\n{T}, Sacrifice this artifact: Add three mana of any one color.", false, true },
    };

    [Theory]
    [MemberData(nameof(Cards))]
    public void Credit_NarrowsInV2_MatchesBroadWhenOff(string name, double mv, string type, string oracle, bool v2, bool broad)
    {
        CardFact card = Fact(name, mv, type, oracle);
        Assert.Equal(v2 ? 1 : 0, Credit(card, v2: true));
        Assert.Equal(broad ? 1 : 0, Credit(card, v2: false));
    }

    [Fact]
    public void MultiFacePermanent_WithOneShotManaBack_NotCreditedInV2()
    {
        // Adventure/MDFC: front face is a permanent with no mana, the back/adventure adds one-shot
        // mana. Joined oracle leaks "Add" (broad keeps it), but the FRONT face is not repeatable ramp.
        var card = new CardFact
        {
            Name = "Adventure Creature",
            Quantity = 1,
            ManaValue = 2,
            TypeLine = "Creature — Giant",
            FrontFaceOracleText = "Trample",                 // front: no mana production
            OracleText = "Trample\nStomp {1}{R} — Add {R}{R}.", // joined: leaks one-shot mana
        };

        Assert.Equal(0, Credit(card, v2: true));   // front-face has no "Add" → dropped in v2
        Assert.Equal(1, Credit(card, v2: false));  // broad reads joined "Add" → credited
    }

    [Theory]
    [InlineData("You draw two cards and you lose 2 life.", true)]        // Night's Whisper: you-draw
    [InlineData("Draw a card.", true)]                                   // imperative = you
    [InlineData("When this creature enters, you may draw a card.", true)] // "you may draw"
    [InlineData("{1}, {T}, Sacrifice this artifact: Draw a card.", true)] // activated "<cost>: Draw"
    [InlineData("Each player draws two cards.", true)]                   // wheel: you are a player too
    [InlineData("Target player draws two cards.", false)]               // indeterminate other: excluded
    [InlineData("Target opponent draws a card.", false)]                // opponent-only: excluded
    [InlineData("Whenever you draw your second card each turn, ...", false)] // "draw your second card" ≠ a/N cards
    [InlineData("Whenever you draw a card, you gain 1 life.", false)]    // draw-as-trigger payoff, not a draw source
    [InlineData("If you would draw a card this turn, skip that draw instead.", false)] // draw-as-replacement condition
    [InlineData("When this creature enters, draw a card.", true)]        // ETB draw effect: no "you" before draw → kept
    [InlineData("Whenever you gain life, you may pay that much life. If you do, draw that many cards.", true)]
    [InlineData("you may draw two additional cards", true)]
    [InlineData("At the beginning of your draw step, draw an additional card.", true)]
    public void M7_YouAnchoredDraw_V2AndBudgetAgree(string oracle, bool isDraw)
    {
        CardFact card = Fact("Draw Test", 2, "Artifact", oracle);

        // For literal draw the two agree; the budget also counts connive, Clue tokens, and impulse draw.
        Assert.Equal(isDraw ? 1 : 0, Credit(card, v2: true));
        double drawPieces = ManabaseClassifier
            .Classify(new[] { card }, isSingleton: true, rampCreditV2: true).DrawPieceCount;
        Assert.Equal(isDraw ? 1.0 : 0.0, drawPieces);
    }

    [Fact]
    public void TreasureMaker_WithOwnRepeatableManaAbility_StillCreditedInV2()
    {
        // M4 strip must be surgical, not blanket: a permanent that BOTH makes a Treasure (reminder
        // parenthetical) AND has its own bare "{T}: Add" ability outside parens keeps the v2 credit —
        // the real ability survives the reminder strip.
        var card = Fact(
            "Manaphile",
            2,
            "Artifact",
            "{T}: Add {C}.\nWhen Manaphile enters, create a Treasure token. (It's an artifact with \"{T}, Sacrifice this artifact: Add one mana of any color.\")");

        Assert.Equal(1, Credit(card, v2: true));   // own "{T}: Add {C}" survives the strip → credited
        Assert.Equal(1, Credit(card, v2: false));  // broad also credits
    }

    [Fact]
    public void RampCreditV2_Off_MatchesBroadPredicate_OnMixedDeck()
    {
        var deck = new[]
        {
            Fact("Dark Ritual", 1, "Instant", "Add {B}{B}{B}."),
            Fact("Sol Ring", 1, "Artifact", "{T}: Add {C}{C}."),
            Fact("Land Grant", 1, "Sorcery", "Search your library for a basic land card ... into your hand."),
            Fact("Ponder", 1, "Sorcery", "... draw a card."),
            Fact("Wily Goblin", 2, "Creature", "create a Treasure token."),
        };

        // Off path == historic broad predicate: all five match (Add / land-search / draw / Treasure).
        Assert.Equal(5, ManabaseClassifier.Classify(deck, rampCreditV2: false).RampAndDrawUnderThree);
        // V2 keeps only Sol Ring (permanent mana) + Ponder (draw) = 2.
        Assert.Equal(2, ManabaseClassifier.Classify(deck, rampCreditV2: true).RampAndDrawUnderThree);
    }
}
