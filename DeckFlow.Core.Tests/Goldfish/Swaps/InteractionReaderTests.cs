using DeckFlow.Core.CutLab;
using DeckFlow.Core.Goldfish.Swaps;
using DeckFlow.Core.Manabase;
using Xunit;

namespace DeckFlow.Core.Tests.Goldfish.Swaps;

/// <summary>Verifies interaction capabilities derived from Oracle text and owner corrections.</summary>
public sealed class InteractionReaderTests
{
    private const InteractionTarget Nonland = InteractionTarget.Creature | InteractionTarget.Artifact
        | InteractionTarget.Enchantment | InteractionTarget.Planeswalker;

    /// <summary>Checks that named type exclusions preserve other targets allowed by the interaction.</summary>
    [Theory]
    [InlineData("noncreature permanent", InteractionTarget.Creature)]
    [InlineData("nonartifact permanent", InteractionTarget.Artifact)]
    [InlineData("nonenchantment permanent", InteractionTarget.Enchantment)]
    [InlineData("nonplaneswalker permanent", InteractionTarget.Planeswalker)]
    [InlineData("noncreature, nonland permanent", InteractionTarget.Creature | InteractionTarget.Land)]
    public void Review04PermanentQualifiersExcludeOnlyNamedTypes(string target, InteractionTarget excluded)
    {
        var card = ReadInteraction("Removal", "Instant", $"Destroy target {target}.");

        Assert.Equal((Nonland | InteractionTarget.Land) & ~excluded, card.Hits);
    }

    /// <summary>Verifies that broad permanent targets and separately listed card types remain recognized.</summary>
    [Theory]
    [InlineData("nonland permanent", Nonland)]
    [InlineData("noncreature artifact", InteractionTarget.Artifact)]
    [InlineData("nonblack creature", InteractionTarget.Creature)]
    public void ExistingPermanentAndExplicitTypeTargetsArePreserved(string target, InteractionTarget expected)
    {
        var card = ReadInteraction("Removal", "Instant", $"Destroy target {target}.");

        Assert.Equal(expected, card.Hits);
    }

    /// <summary>Classifies planeswalker loyalty removal as reusable and limited to sorcery timing.</summary>
    [Theory]
    [InlineData("+1")]
    [InlineData("-2")]
    [InlineData("−2")]
    [InlineData("0")]
    [InlineData("X")]
    public void Review03LoyaltyRemovalIsReusableAtSorcerySpeed(string cost)
    {
        var card = ReadInteraction("Walker", "Legendary Planeswalker", $"{cost}: Destroy target creature.");

        Assert.True(card.Reusable);
        Assert.False(card.InstantSpeed);
    }

    /// <summary>Checks that ordinary activated removal remains reusable at instant speed.</summary>
    [Fact]
    public void OrdinaryActivatedRemovalRemainsInstantSpeedAndReusable()
    {
        var card = ReadInteraction("Artifact", "Artifact", "{T}: Destroy target creature.");

        Assert.True(card.InstantSpeed);
        Assert.True(card.Reusable);
    }

    /// <summary>Rejects a narrow counter as coverage for a counter that can target any spell.</summary>
    [Theory]
    [InlineData("Counter target noncreature spell.")]
    [InlineData("Counter target creature spell.")]
    [InlineData("Counter target spell with mana value 3 or less.")]
    [InlineData("Counter target spell unless its controller pays {2}.")]
    public void Review02LimitedCounterCannotCoverUnlimitedCounter(string text)
    {
        var limited = ReadInteraction("Limited", "Instant", text);
        var unlimited = ReadInteraction("Counterspell", "Instant", "Counter target spell.");

        Assert.False(InteractionReader.Covers(limited, unlimited));
    }

    /// <summary>Accepts either a broad counter or one with equivalent restrictions as replacement coverage.</summary>
    [Theory]
    [InlineData("Counter target spell.")]
    [InlineData("Counter target noncreature spell.")]
    [InlineData("Counter target noncreature spell. Counter target spell.")]
    [InlineData("Counter that spell.")]
    public void UnlimitedOrMatchingCounterCoversLimitedCounter(string text)
    {
        var limited = ReadInteraction("Negate", "Instant", "Counter target noncreature spell.");

        Assert.True(InteractionReader.Covers(ReadInteraction("Replacement", "Instant", text), limited));
    }

    /// <summary>Checks that a broad clause or explicit owner correction can supply counterspell coverage.</summary>
    [Theory]
    [InlineData("Counter target noncreature spell. Counter target spell.", false)]
    [InlineData("Counter that spell.", false)]
    [InlineData("Counter target noncreature spell.", true)]
    public void MixedUnlimitedClausesAndOwnerCorrectionsCoverCounterspell(string text, bool corrected)
    {
        var unlimited = ReadInteraction("Counterspell", "Instant", "Counter target spell.");
        var replacement = ReadInteraction("Replacement", "Instant", text,
            corrected ? (InteractionJob.StopSpell, InteractionTarget.Spell) : null);

        Assert.True(InteractionReader.Covers(replacement, unlimited));
    }

    /// <summary>Builds the profiled card and reads its supported interaction capabilities.</summary>
    private static InteractionCard ReadInteraction(string name, string type, string oracle,
        (InteractionJob Jobs, InteractionTarget Hits)? correction = null) =>
        Assert.IsType<InteractionCard>(InteractionReader.Read(new DeckCardEntry
        {
            Card = new() { Name = name, TypeLine = type, OracleText = oracle, ManaCost = "{1}{U}" },
            Quantity = 1
        }, [], correction));

    /// <summary>Verifies the interaction profile recognized from the supplied printed Oracle examples.</summary>
    [Theory]
    [InlineData("Swan Song", "Instant", "Counter target enchantment, instant, or sorcery spell. Its controller creates a 2/2 blue Bird creature token with flying.",
        InteractionJob.StopSpell, InteractionTarget.Spell)]
    [InlineData("Swords to Plowshares", "Instant", "Exile target creature. Its controller gains life equal to its power.",
        InteractionJob.RemoveOne, InteractionTarget.Creature)]
    [InlineData("Beast Within", "Instant", "Destroy target permanent. Its controller creates a 3/3 green Beast creature token.",
        InteractionJob.RemoveOne, Nonland | InteractionTarget.Land)]
    [InlineData("Cyclonic Rift", "Instant", "Return target nonland permanent you don't control to its owner's hand.\nOverload {6}{U} (You may cast this spell for its overload cost. If you do, change \"target\" in its text to \"each.\")",
        InteractionJob.RemoveOne | InteractionJob.ClearBoard, Nonland)]
    [InlineData("Fierce Guardianship", "Instant", "If you control a commander, you may cast this spell without paying its mana cost.\nCounter target noncreature spell.",
        InteractionJob.StopSpell, InteractionTarget.Spell, true)]
    [InlineData("Teferi's Protection", "Instant", "Until your next turn, your life total can't change and you gain protection from everything. All permanents you control phase out. (While they're phased out, they're treated as though they don't exist. They phase in before you untap during your untap step.)\nExile Teferi's Protection.",
        InteractionJob.ProtectOwn, InteractionTarget.None)]
    [InlineData("Plaza of Heroes", "Land", "{T}: Add {C}.\n{T}: Add one mana of any color. Spend this mana only to cast a legendary spell.\n{T}: Add one mana of any color among legendary permanents you control.\n{3}, {T}, Exile this land: Target legendary creature gains hexproof and indestructible until end of turn.",
        InteractionJob.ProtectOwn, InteractionTarget.None, false, "interaction-targeted")]
    [InlineData("Ephemerate", "Instant", "Exile target creature you control, then return it to the battlefield under its owner's control.\nRebound (If you cast this spell from your hand, exile it as it resolves. At the beginning of your next upkeep, you may cast this card from exile without paying its mana cost.)",
        InteractionJob.None, InteractionTarget.None, false, "interaction-targeted")]
    [InlineData("Cremate", "Instant", "Exile target card from a graveyard.\nDraw a card.",
        InteractionJob.None, InteractionTarget.None, false, "interaction-targeted")]
    [InlineData("Abrade", "Instant", "Choose one —\n• Abrade deals 3 damage to target creature.\n• Destroy target artifact.",
        InteractionJob.RemoveOne, InteractionTarget.Creature | InteractionTarget.Artifact)]
    [InlineData("Stifle", "Instant", "Counter target activated or triggered ability. (Mana abilities can't be targeted.)",
        InteractionJob.None, InteractionTarget.None)]
    [InlineData("Ghostly Flicker", "Instant", "Exile two target artifacts, creatures, and/or lands you control, then return those cards to the battlefield under your control.",
        InteractionJob.None, InteractionTarget.None, false, "interaction-targeted")]
    [InlineData("Bojuka Bog", "Land", "This land enters tapped.\nWhen this land enters, exile target player's graveyard.\n{T}: Add {B}.",
        InteractionJob.None, InteractionTarget.None)]
    [InlineData("Soul-Guide Lantern", "Artifact", "When this artifact enters, exile target card from a graveyard.\n{T}, Sacrifice this artifact: Exile each opponent's graveyard.\n{1}, {T}, Sacrifice this artifact: Draw a card.",
        InteractionJob.None, InteractionTarget.None)]
    public void ReadsRealOracleText(string name, string type, string oracle, InteractionJob jobs,
        InteractionTarget hits, bool canBeFree = false, string? addedRole = null)
    {
        var entry = new DeckCardEntry { Card = new() { Name = name, TypeLine = type, OracleText = oracle }, Quantity = 1 };
        var roles = CutLabRoleAssigner.AssignRoles(ScryfallCardFactMapper.ToCardFact(entry.Card, 1), [], ManabaseMode.Cedh);
        if (addedRole is not null)
        {
            roles = [.. roles, addedRole];
        }

        var card = InteractionReader.Read(entry, roles);

        Assert.Equal(jobs, card?.Jobs ?? InteractionJob.None);
        Assert.Equal(hits, card?.Hits ?? InteractionTarget.None);
        Assert.Equal(canBeFree, card?.CanBeFree ?? false);
        Assert.False(card?.Reusable ?? false);
    }

    /// <summary>Checks the expected coverage for the profiled interaction text.</summary>
    [Theory]
    [InlineData("Oblivion Ring", "{2}{W}", "Enchantment", "When this enchantment enters, exile another target nonland permanent.\nWhen this enchantment leaves the battlefield, return the exiled card to the battlefield under its owner's control.",
        InteractionJob.RemoveOne, Nonland, 3, false, false, false)]
    [InlineData("Chaos Warp", "{2}{R}", "Instant", "The owner of target permanent shuffles it into their library, then reveals the top card of their library. If it's a permanent card, they put it onto the battlefield.",
        InteractionJob.RemoveOne, Nonland | InteractionTarget.Land, 3, false, true, false)]
    [InlineData("Griptide", "{3}{U}", "Instant", "Put target creature on top of its owner's library.",
        InteractionJob.RemoveOne, InteractionTarget.Creature, 4, false, true, false)]
    [InlineData("Condemn", "{W}", "Instant", "Put target attacking creature on the bottom of its owner's library. Its controller gains life equal to its toughness.",
        InteractionJob.RemoveOne, InteractionTarget.Creature, 1, false, true, false)]
    [InlineData("Pacifism", "{1}{W}", "Enchantment — Aura", "Enchant creature\nEnchanted creature can't attack or block.",
        InteractionJob.RemoveOne, InteractionTarget.Creature, 2, false, false, false)]
    [InlineData("Subtlety", "{2}{U}{U}", "Creature — Elemental Incarnation", "Flash\nFlying\nWhen this creature enters, choose up to one target creature spell or planeswalker spell. Its owner puts it on their choice of the top or bottom of their library.\nEvoke—Exile a blue card from your hand.",
        InteractionJob.StopSpell, InteractionTarget.Spell, 4, true, true, false)]
    [InlineData("Imprisoned in the Moon", "{2}{U}", "Enchantment — Aura", "Enchant creature, land, or planeswalker\nEnchanted permanent is a colorless land with \"{T}: Add {C}\" and loses all other card types and abilities.",
        InteractionJob.RemoveOne, InteractionTarget.Creature | InteractionTarget.Land | InteractionTarget.Planeswalker, 3, false, false, false)]
    [InlineData("Solitude", "{3}{W}{W}", "Creature — Elemental Incarnation", "Flash\nLifelink\nWhen this creature enters, exile up to one other target creature. That creature's controller gains life equal to its power.\nEvoke—Exile a white card from your hand.",
        InteractionJob.RemoveOne, InteractionTarget.Creature, 5, true, true, false)]
    [InlineData("Fury", "{3}{R}{R}", "Creature — Elemental Incarnation", "Double strike\nWhen this creature enters, it deals 4 damage divided as you choose among any number of target creatures and/or planeswalkers.\nEvoke—Exile a red card from your hand.",
        InteractionJob.RemoveOne, InteractionTarget.Creature | InteractionTarget.Planeswalker, 5, true, false, false)]
    [InlineData("Mindbreak Trap", "{2}{U}{U}", "Instant — Trap", "If an opponent cast three or more spells this turn, you may pay {0} rather than pay this spell's mana cost.\nExile any number of target spells.",
        InteractionJob.StopSpell, InteractionTarget.Spell, 4, true, true, false)]
    [InlineData("Pact of Negation", "{0}", "Instant", "Counter target spell.\nAt the beginning of your next upkeep, pay {3}{U}{U}. If you don't, you lose the game.",
        InteractionJob.StopSpell, InteractionTarget.Spell, 0, true, true, false)]
    [InlineData("Strip Mine", null, "Land", "{T}: Add {C}.\n{T}, Sacrifice this land: Destroy target land.",
        InteractionJob.RemoveOne, InteractionTarget.Land, 0, false, true, false)]
    [InlineData("Wasteland", null, "Land", "{T}: Add {C}.\n{T}, Sacrifice this land: Destroy target nonbasic land.",
        InteractionJob.RemoveOne, InteractionTarget.Land, 0, false, true, false)]
    [InlineData("Walking Ballista", "{X}{X}", "Artifact Creature — Construct", "This creature enters with X +1/+1 counters on it.\n{4}: Put a +1/+1 counter on this creature.\nRemove a +1/+1 counter from this creature: It deals 1 damage to any target.",
        InteractionJob.RemoveOne, InteractionTarget.Creature | InteractionTarget.Planeswalker, 0, false, true, true)]
    [InlineData("Spot, Felis catus", "{2}{W}", "Legendary Creature — Cat", "Whenever Spot or another nontoken legendary permanent you control enters, create a Food token. (It's an artifact with \"{2}, {T}, Sacrifice this token: You gain 3 life.\")\n{4}, Sacrifice a Food: Destroy target artifact.",
        InteractionJob.RemoveOne, InteractionTarget.Artifact, 3, false, true, true)]
    [InlineData("Bloodtithe Harvester", "{B}{R}", "Creature — Vampire", "When this creature enters, create a Blood token. (It's an artifact with \"{1}, {T}, Discard a card, Sacrifice this token: Draw a card.\")\n{T}, Sacrifice this creature: Target creature gets -X/-X until end of turn, where X is twice the number of Blood tokens you control. Activate only as a sorcery.",
        InteractionJob.RemoveOne, InteractionTarget.Creature, 2, false, false, false)]
    [InlineData("Boseiju, Who Endures", null, "Legendary Land", "{T}: Add {G}.\nChannel — {1}{G}, Discard this card: Destroy target artifact, enchantment, or nonbasic land an opponent controls. That player may search their library for a land card with a basic land type, put it onto the battlefield, then shuffle. This ability costs {1} less to activate for each legendary creature you control.",
        InteractionJob.RemoveOne, InteractionTarget.Artifact | InteractionTarget.Enchantment | InteractionTarget.Land, 2, false, true, false)]
    [InlineData("Otawara, Soaring City", null, "Legendary Land", "{T}: Add {U}.\nChannel — {3}{U}, Discard this card: Return target artifact, creature, enchantment, or planeswalker to its owner's hand. This ability costs {1} less to activate for each legendary creature you control.",
        InteractionJob.RemoveOne, Nonland, 4, false, true, false)]
    [InlineData("Eiganjo, Seat of the Empire", null, "Legendary Land", "{T}: Add {W}.\nChannel — {2}{W}, Discard this card: It deals 4 damage to target attacking or blocking creature. This ability costs {1} less to activate for each legendary creature you control.",
        InteractionJob.RemoveOne, InteractionTarget.Creature, 3, false, true, false)]
    [InlineData("Dawnsire, Sunstar Dreadnought", "{5}", "Legendary Artifact — Spacecraft", "Station (Tap another creature you control: Put charge counters equal to its power on this Spacecraft. Station only as a sorcery. It's an artifact creature at 20+.)\n10+ | Whenever you attack, Dawnsire deals 100 damage to up to one target creature or planeswalker.\n20+ | Flying",
        InteractionJob.RemoveOne, InteractionTarget.Creature | InteractionTarget.Planeswalker, 5, false, false, true)]
    public void ReadsInteractionCapabilities(string name, string? manaCost, string type, string oracle,
        InteractionJob jobs, InteractionTarget hits, double manaValue, bool canBeFree, bool instantSpeed, bool reusable)
    {
        var entry = new DeckCardEntry
        {
            Card = new()
            {
                Name = name,
                TypeLine = type,
                OracleText = oracle,
                ManaCost = manaCost,
                Cmc = ManaCostParser.Parse(manaCost).ManaValue,
                Keywords = oracle.StartsWith("Flash\n", StringComparison.Ordinal) ? ["Flash"] : []
            },
            Quantity = 1
        };
        var roles = CutLabRoleAssigner.AssignRoles(ScryfallCardFactMapper.ToCardFact(entry.Card, 1), [], ManabaseMode.Cedh);

        var card = Assert.IsType<InteractionCard>(InteractionReader.Read(entry, roles));
        Assert.Equal(jobs, card.Jobs);
        Assert.Equal(hits, card.Hits);
        Assert.Equal(manaValue, card.ManaValue);
        Assert.Equal(canBeFree, card.CanBeFree);
        Assert.Equal(instantSpeed, card.InstantSpeed);
        Assert.Equal(reusable, card.Reusable);
    }

    /// <summary>Checks that the reader examines interaction text on both parts of an Adventure card.</summary>
    [Fact]
    public void ReadsBothAdventureFaces()
    {
        var entry = new DeckCardEntry
        {
            Card = new()
            {
                Name = "Kellan, Inquisitive Prodigy // Tail the Suspect",
                CardFaces =
                [
                    new()
                    {
                        Name = "Kellan, Inquisitive Prodigy", TypeLine = "Legendary Creature — Human Faerie Detective",
                        ManaCost = "{2}{G}{U}",
                        OracleText = "Flying, vigilance\nWhenever Kellan attacks, destroy up to one target artifact. If you controlled that permanent, draw a card."
                    },
                    new()
                    {
                        Name = "Tail the Suspect", TypeLine = "Sorcery — Adventure", ManaCost = "{G}{U}",
                        OracleText = "Investigate. You may play an additional land this turn. (Then exile this card. You may cast the creature later from exile.)"
                    }
                ]
            },
            Quantity = 1
        };
        var roles = CutLabRoleAssigner.AssignRoles(ScryfallCardFactMapper.ToCardFact(entry.Card, 1), [], ManabaseMode.Cedh);

        var card = Assert.IsType<InteractionCard>(InteractionReader.Read(entry, roles));
        Assert.Equal(InteractionJob.RemoveOne, card.Jobs);
        Assert.Equal(InteractionTarget.Artifact, card.Hits);
        Assert.True(card.Reusable);
        Assert.False(card.InstantSpeed);
    }

    /// <summary>Recognizes removal printed on the spell half of an Adventure card.</summary>
    [Fact]
    public void ReadsRemovalOnAnAdventureSpell()
    {
        var entry = new DeckCardEntry
        {
            Card = new()
            {
                Name = "Brazen Borrower // Petty Theft",
                CardFaces =
                [
                    new()
                    {
                        TypeLine = "Creature — Faerie Rogue", ManaCost = "{1}{U}{U}",
                        OracleText = "Flash\nFlying\nBrazen Borrower can block only creatures with flying."
                    },
                    new()
                    {
                        TypeLine = "Instant — Adventure", ManaCost = "{1}{U}",
                        OracleText = "Return target nonland permanent an opponent controls to its owner's hand. (Then exile this card. You may cast the creature later from exile.)"
                    }
                ]
            },
            Quantity = 1
        };

        var card = Assert.IsType<InteractionCard>(InteractionReader.Read(entry, []));
        Assert.Equal(InteractionJob.RemoveOne, card.Jobs);
        Assert.Equal(Nonland, card.Hits);
        Assert.True(card.InstantSpeed);
        Assert.False(card.Reusable);
    }

    /// <summary>Checks that replacement coverage preserves the required role, targets, cost, and timing.</summary>
    [Theory]
    [InlineData(InteractionJob.RemoveOne, InteractionTarget.Artifact, 2, true, true, true, true)]
    [InlineData(InteractionJob.StopSpell, InteractionTarget.Artifact, 2, true, true, true, false)]
    [InlineData(InteractionJob.RemoveOne, InteractionTarget.Creature, 2, true, true, true, false)]
    [InlineData(InteractionJob.RemoveOne, InteractionTarget.Artifact, 3, true, true, true, false)]
    [InlineData(InteractionJob.RemoveOne, InteractionTarget.Artifact, 2, false, true, true, false)]
    [InlineData(InteractionJob.RemoveOne, InteractionTarget.Artifact, 2, true, false, true, false)]
    [InlineData(InteractionJob.RemoveOne, InteractionTarget.Artifact, 2, true, true, false, false)]
    public void CoversNeedsEveryJobTargetCostAndSpeed(InteractionJob jobs, InteractionTarget hits,
        double cost, bool free, bool instant, bool reusable, bool expected)
    {
        var original = new InteractionCard("Original", InteractionJob.RemoveOne, InteractionTarget.Artifact, 2, true, true, true, false);
        var replacement = new InteractionCard("Original", jobs, hits, cost, free, instant, reusable, false);

        Assert.Equal(expected, InteractionReader.Covers(replacement, original));
    }
}
