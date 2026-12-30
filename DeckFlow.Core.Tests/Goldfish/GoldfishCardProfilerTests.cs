using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Manabase;
using Xunit;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using ColorMask = DeckFlow.Core.Goldfish.GoldfishCard.ManaColor;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Exercises the conversion of card facts and Oracle wording into goldfish profiles.</summary>
public sealed class GoldfishCardProfilerTests
{
    private static ScryfallCardData Forest => Card("Forest", "Basic Land — Forest", "({T}: Add {G}.)")
        with
    { ProducedMana = ["G"] };

    /// <summary>Profiles basic lands, tapped lands, and modal land faces.</summary>
    [Fact]
    public void ProfilesBasicTappedAndModalLands()
    {
        var gate = Card("Azorius Guildgate", "Land — Gate",
            "This land enters tapped.\n{T}: Add {W} or {U}.") with
        { ProducedMana = ["W", "U"] };
        var modal = Card("Bala Ged Recovery // Bala Ged Sanctuary", "Sorcery // Land", "", "{2}{G}", 3) with
        {
            Layout = "modal_dfc",
            ProducedMana = ["G"],
            CardFaces =
            [
                new ScryfallFaceData
                {
                    Name = "Bala Ged Recovery", TypeLine = "Sorcery", ManaCost = "{2}{G}",
                    OracleText = "Return target card from your graveyard to your hand.",
                },
                new ScryfallFaceData
                {
                    Name = "Bala Ged Sanctuary", TypeLine = "Land",
                    OracleText = "This land enters tapped.\n{T}: Add {G}.",
                },
            ],
        };

        GoldfishDeck deck = Profile(Forest, gate, modal);
        GoldfishCard basic = deck.Library[0];
        Assert.True(basic.IsLand);
        Assert.True(basic.IsBasicLand);
        Assert.True(basic.EntersUntapped);
        Assert.Equal(new Mana(ColorMask.Green, 1), basic.LandMana);

        Assert.False(deck.Library[1].EntersUntapped);
        Assert.Equal(new Mana(ColorMask.White | ColorMask.Blue, 1), deck.Library[1].LandMana);

        GoldfishCard recovery = deck.Library[2];
        Assert.False(recovery.IsLand);
        Assert.True(recovery.HasLandFace);
        Assert.False(recovery.EntersUntapped);
        Assert.Equal(new Mana(ColorMask.Green, 1), recovery.LandMana);
        Assert.Equal(0, recovery.PermanentMana.Amount);
        Assert.Equal(new[] { GoldfishLineStatus.Unread, GoldfishLineStatus.Read, GoldfishLineStatus.Read },
            recovery.Lines.Select(line => line.Status));
        Assert.Equal(2, recovery.CastingCost.Generic);
        Assert.Equal(ColorMask.Green, Assert.Single(recovery.CastingCost.Symbols).Colors);
    }

    /// <summary>Recognizes permanents' own tap mana and unconditional one-shot mana.</summary>
    [Fact]
    public void UsesOwnTapAbilitiesAndUnconditionalRituals()
    {
        var ring = Card("Sol Ring", "Artifact", "{T}: Add {C}{C}.", "{1}", 1) with { ProducedMana = ["C"] };
        var birds = Card("Birds of Paradise", "Creature — Bird", "Flying\n{T}: Add one mana of any color.", "{G}", 1)
            with
        { ProducedMana = ["W", "U", "B", "R", "G"], Power = "0", Keywords = ["Flying"] };
        var rite = Card("Cryptolith Rite", "Enchantment",
            "Creatures you control have “{T}: Add one mana of any color.”", "{1}{G}", 2);
        var bear = Card("Grizzly Bears", "Creature — Bear", "", "{1}{G}", 2) with { Power = "2" };
        var fragment = Card("Cryptolith Fragment // Aurora of Emrakul", "Artifact // Creature",
            "", "{3}", 3) with
        {
            Layout = "transform",
            ProducedMana = ["W", "U", "B", "R", "G"],
            CardFaces =
            [
                new ScryfallFaceData
                {
                    Name = "Cryptolith Fragment", TypeLine = "Artifact", ManaCost = "{3}",
                    OracleText = "This artifact enters tapped.\n{T}: Add one mana of any color. Each player loses 1 life.\nAt the beginning of your upkeep, if each player has 10 or less life, transform this artifact.",
                },
                new ScryfallFaceData
                {
                    Name = "Aurora of Emrakul", TypeLine = "Creature — Eldrazi Reflection", Power = "1",
                    OracleText = "Flying, deathtouch\nWhenever this creature attacks, defending player loses 3 life.",
                },
            ],
        };
        var ritual = Card("Dark Ritual", "Instant", "Add {B}{B}{B}.", "{B}", 1) with { ProducedMana = ["B"] };
        GoldfishDeck deck = Profile(ring, birds, rite, bear, fragment, ritual);
        Assert.Equal(new Mana(ColorMask.Colorless, 2), deck.Library[0].PermanentMana);
        Assert.Equal(new Mana(ColorMask.White | ColorMask.Blue | ColorMask.Black | ColorMask.Red | ColorMask.Green, 1),
            deck.Library[1].PermanentMana);
        Assert.True(deck.Library[1].IsCreature);
        Assert.True(deck.Library[1].IsEvasive);
        Assert.Equal(0, deck.Library[1].Power);
        Assert.Equal(0, deck.Library[2].PermanentMana.Amount);
        Assert.False(deck.Library[2].HasTapAbility);
        Assert.Equal(0, deck.Library[3].PermanentMana.Amount);
        Assert.True(deck.Library[4].HasTapAbility);
        Assert.Equal(1, deck.Library[4].PermanentMana.Amount);
        Assert.Equal(new Mana(ColorMask.Black, 3), deck.Library[5].RitualMana);
        Assert.Equal(ColorMask.Black, Assert.Single(deck.Library[5].CastingCost.Symbols).Colors);
        Assert.False(deck.Library[5].IsPermanent);
    }

    /// <summary>Distinguishes land ramp from restricted and unrestricted tutor effects.</summary>
    [Fact]
    public void SeparatesLandRampFromRestrictedAndUnrestrictedTutors()
    {
        GoldfishDeck deck = Profile(
            Card("Cultivate", "Sorcery", "Search your library for up to two basic land cards, reveal those cards, put one onto the battlefield tapped and the other into your hand, then shuffle.", "{2}{G}", 3),
            Card("Rampant Growth", "Sorcery", "Search your library for a basic land card, put that card onto the battlefield tapped, then shuffle.", "{1}{G}", 2),
            Card("Demonic Tutor", "Sorcery", "Search your library for a card, put that card into your hand, then shuffle.", "{1}{B}", 2),
            Card("Worldly Tutor", "Instant", "Search your library for a creature card, reveal it, then shuffle and put the card on top.", "{G}", 1),
            Card("Eladamri's Call", "Instant", "Search your library for a creature card, reveal that card, put it into your hand, then shuffle.", "{G}{W}", 2),
            Card("Recruiter of the Guard", "Creature — Human Soldier",
                "When this creature enters, you may search your library for a creature card with toughness 2 or less, reveal it, put it into your hand, then shuffle.", "{2}{W}", 3),
            Card("Whir of Invention", "Instant",
                "Improvise (Your artifacts can help cast this spell. Each artifact you tap after you’re done activating mana abilities pays for {1}.)\nSearch your library for an artifact card with mana value X or less, put it onto the battlefield, then shuffle.", "{X}{U}{U}{U}", 3),
            Card("Trinket Mage", "Creature — Human Wizard",
                "When this creature enters, you may search your library for an artifact card with mana value 1 or less, reveal that card, put it into your hand, then shuffle.", "{2}{U}", 3));
        Assert.Equal(1, deck.Library[0].LandsToBattlefield);
        Assert.Equal(1, deck.Library[0].LandsToHand);
        Assert.True(deck.Library[0].SearchedLandsEnterTapped);
        Assert.True(deck.Library[0].SearchesBasicLandsOnly);
        Assert.Null(deck.Library[0].Search);
        Assert.Equal(1, deck.Library[1].LandsToBattlefield);
        Assert.Equal(new Tutor(CardType.None, null, Destination.Hand), deck.Library[2].Search);
        Assert.Equal(new Tutor(CardType.Creature, null, Destination.LibraryTop), deck.Library[3].Search);
        Assert.Equal(new Tutor(CardType.Creature, null, Destination.Hand), deck.Library[4].Search);
        Assert.Null(deck.Library[5].Search);
        Assert.Equal(new Tutor(CardType.Artifact, 0, Destination.Battlefield), deck.Library[6].Search);
        Assert.Equal(new Tutor(CardType.Artifact, 1, Destination.Hand), deck.Library[7].Search);
    }

    /// <summary>Recognizes Worldly Tutor as a creature search to the library top.</summary>
    [Fact]
    public void ReadsWorldlyTutorAsCreatureTutorToLibraryTop()
    {
        var card = Profile(Card("Worldly Tutor", "Instant",
            "Search your library for a creature card, reveal it, then shuffle and put the card on top.", "{G}", 1)).Library[0];

        Assert.Equal(new Tutor(CardType.Creature, null, Destination.LibraryTop), card.Search);
        Assert.Equal(GoldfishLineStatus.Read, Assert.Single(card.Lines).Status);
    }

    /// <summary>Leaves a tutor unread when its full set of top-of-library effects is unsupported.</summary>
    [Fact]
    public void DoesNotReadTutorThatPutsOtherCardsOnTop()
    {
        var card = Profile(Card("Test Tutor", "Instant",
            "Search your library for a creature card, reveal it, then shuffle and put the other cards on top.", "{G}", 1)).Library[0];

        Assert.Null(card.Search);
    }

    /// <summary>Distinguishes targeted removal, sweepers, and answers worth holding.</summary>
    [Fact]
    public void SeparatesRemovalSweepersAndHeldAnswers()
    {
        GoldfishDeck deck = Profile(
            Card("Swords to Plowshares", "Instant", "Exile target creature. Its controller gains life equal to its power.", "{W}", 1),
            Card("Wrath of God", "Sorcery", "Destroy all creatures. They can’t be regenerated.", "{2}{W}{W}", 4),
            Card("Counterspell", "Instant", "Counter target spell.", "{U}{U}", 2),
            Card("Snakeskin Veil", "Instant", "Put a +1/+1 counter on target creature you control. It gains hexproof until end of turn.", "{G}", 1),
            Card("Heroic Intervention", "Instant", "Permanents you control gain hexproof and indestructible until end of turn.", "{1}{G}", 2),
            Card("Tolarian Terror", "Creature — Serpent",
                "This spell costs {1} less to cast for each instant and sorcery card in your graveyard.\nWard {2} (Whenever this creature becomes the target of a spell or ability an opponent controls, counter it unless that player pays {2}.)", "{6}{U}", 7)
                with
            { Keywords = ["Ward"], Power = "5" });
        Assert.True(deck.Library[0].IsTargetedRemoval);
        Assert.True(deck.Library[0].IsInstantSpeed);
        Assert.True(deck.Library[1].IsSweeper);
        Assert.False(deck.Library[1].IsInstantSpeed);
        Assert.Equal(Answer.Counterspell, deck.Library[2].Answers);
        Assert.Equal(Answer.TargetedRemoval, deck.Library[3].Answers);
        Assert.Equal(Answer.TargetedRemoval | Answer.Destroy, deck.Library[4].Answers);
        Assert.Equal(Answer.None, deck.Library[5].Answers);
        Assert.True(deck.Library[5].HasBoardProtection);
    }

    /// <summary>Profiles threats while recognizing only supported effect triggers.</summary>
    [Fact]
    public void ProfilesThreatsAndOnlySupportedEffectTriggers()
    {
        GoldfishDeck deck = Profile(
            Card("Multani, Maro-Sorcerer", "Legendary Creature — Elemental",
                "Shroud (This creature can’t be the target of spells or abilities.)\nMultani’s power and toughness are each equal to the total number of cards in all players’ hands.", "{4}{G}{G}", 6)
                with
            { Power = "*", Keywords = ["Shroud"] },
            Card("Raise the Alarm", "Instant", "Create two 1/1 white Soldier creature tokens.", "{1}{W}", 2),
            Card("Bitterblossom", "Kindred Enchantment — Faerie",
                "At the beginning of your upkeep, you lose 1 life and create a 1/1 black Faerie Rogue creature token with flying.", "{1}{B}", 2),
            Card("Glorious Anthem", "Enchantment", "Creatures you control get +1/+1.", "{1}{W}{W}", 3),
            Card("Inspired Charge", "Instant", "Creatures you control get +2/+1 until end of turn.", "{2}{W}{W}", 4),
            Card("Gray Merchant of Asphodel", "Creature — Zombie",
                "When this creature enters, each opponent loses X life, where X is your devotion to black. You gain life equal to the life lost this way. (Each {B} in the mana costs of permanents you control counts toward your devotion to black.)",
                "{3}{B}{B}", 5) with
            { Power = "2" },
            Card("Hero of Bladehold", "Creature — Human Knight",
                "Battle cry (Whenever this creature attacks, each other attacking creature gets +1/+0 until end of turn.)\nWhenever this creature attacks, create two 1/1 white Soldier creature tokens that are tapped and attacking.", "{2}{W}{W}", 4)
                with
            { Power = "3" },
            Card("Thopter Spy Network", "Enchantment",
                "At the beginning of your upkeep, if you control an artifact, create a 1/1 colorless Thopter artifact creature token with flying.\nWhenever one or more artifact creatures you control deal combat damage to a player, draw a card.", "{2}{U}{U}", 4),
            Card("Divination", "Sorcery", "Draw two cards.", "{2}{U}", 3),
            Card("Ogre Battledriver", "Creature — Ogre Warrior",
                "Whenever another creature you control enters, that creature gets +2/+0 and gains haste until end of turn.", "{2}{R}{R}", 4)
                with
            { Power = "3" },
            Card("Serra Angel", "Creature — Angel", "Flying\nVigilance", "{3}{W}{W}", 5)
                with
            { Power = "4", Keywords = ["Flying", "Vigilance"] });
        Assert.Equal(6, deck.Library[0].Power);
        Assert.Equal(new Effect(EffectKind.Tokens, Trigger.Resolution, 2, TokenPower: 1) { TokenSubtypes = "Soldier", Toughness = 1 },
            Assert.Single(deck.Library[1].Effects));
        Assert.Equal(2, deck.Library[2].Effects.Count);
        Assert.Contains(new Effect(EffectKind.LifeLoss, Trigger.TurnStart, 1), deck.Library[2].Effects);
        Assert.Contains(new Effect(EffectKind.Tokens, Trigger.TurnStart, 1, TokenPower: 1) { TokenSubtypes = "Faerie Rogue", Toughness = 1 },
            deck.Library[2].Effects);
        Assert.Equal(new Effect(EffectKind.TeamPump, Trigger.Continuous, 1) { Toughness = 1 }, Assert.Single(deck.Library[3].Effects));
        Assert.Equal(new Effect(EffectKind.TeamPump, Trigger.Resolution, 2, UntilEndOfTurn: true) { Toughness = 1 }, Assert.Single(deck.Library[4].Effects));
        Assert.Equal(new Effect(EffectKind.OpponentLifeLoss, Trigger.Resolution, 2) { GainLifeLost = true }, Assert.Single(deck.Library[5].Effects));
        Assert.Equal(2, deck.Library[6].Effects.Count);
        Assert.Contains(new Effect(EffectKind.BattleCry, Trigger.Continuous, 1), deck.Library[6].Effects);
        Assert.Contains(new Effect(EffectKind.Tokens, Trigger.SelfAttack, 2, TokenPower: 1) { TokenSubtypes = "Soldier", Toughness = 1 },
            deck.Library[6].Effects);
        Assert.Empty(deck.Library[7].Effects);
        Assert.Equal(new Effect(EffectKind.Draw, Trigger.Resolution, 2), Assert.Single(deck.Library[8].Effects));
        Assert.Empty(deck.Library[9].Effects);
        Assert.False(deck.Library[9].HasHaste);
        Assert.True(deck.Library[10].HasVigilance);
    }

    /// <summary>Preserves unresolved and unmodeled cards while validating legal deck counts.</summary>
    [Fact]
    public void KeepsUnresolvedAndUnmodelledCardsAndValidatesDeckCounts()
    {
        GoldfishDeck deck = Profile(new ScryfallCardData { Name = "Unresolved" },
            Card("Relentless Assault", "Sorcery",
                "Untap all creatures that attacked this turn. After this main phase, there is an additional combat phase followed by an additional main phase.", "{2}{R}{R}", 4));
        Assert.Single(deck.Commanders);
        Assert.Equal(60, deck.Library.Count);
        Assert.Same(deck.Library[2], deck.Library[59]);
        Assert.False(deck.Library[0].IsModelled);
        Assert.False(deck.Library[0].CastingCost.IsPayable);
        Assert.Equal(new[] { "Unresolved", "Relentless Assault" }, deck.UnmodelledCardNames);
        Assert.Throws<InvalidOperationException>(() => new GoldfishDeck([], deck.Library, []));
        Assert.Throws<InvalidOperationException>(() => new GoldfishDeck(deck.Commanders, deck.Library.Take(59).ToArray(), []));
        Assert.Throws<InvalidOperationException>(() => new GoldfishDeck(deck.Commanders, Enumerable.Repeat(deck.Library[0], 100).ToArray(), []));
    }

    /// <summary>Profiles signet and Petal mana, typed searches, and Treasure production.</summary>
    [Fact]
    public void ProfilesSignetsPetalTypedSearchesAndTreasure()
    {
        GoldfishDeck deck = Profile(
            Card("Azorius Signet", "Artifact", "{1}, {T}: Add {W}{U}.", "{2}", 2),
            Card("Lotus Petal", "Artifact", "{T}, Sacrifice this artifact: Add one mana of any color.", "{0}"),
            Card("Farseek", "Sorcery",
                "Search your library for a Plains, Island, Swamp, or Mountain card, put it onto the battlefield tapped, then shuffle.", "{1}{G}", 2),
            Card("Nature's Lore", "Sorcery",
                "Search your library for a Forest card, put that card onto the battlefield, then shuffle.", "{1}{G}", 2),
            Card("Skyshroud Claim", "Sorcery",
                "Search your library for up to two Forest cards, put them onto the battlefield, then shuffle.", "{3}{G}", 4),
            Card("Enlightened Tutor", "Instant",
                "Search your library for an artifact or enchantment card, reveal it, then shuffle and put that card on top.", "{W}", 1),
            Card("Big Score", "Instant",
                "As an additional cost to cast this spell, discard a card. Draw two cards and create two Treasure tokens. (They're artifacts with \"{T}, Sacrifice this token: Add one mana of any color.\")", "{3}{R}", 4),
            Card("Captain Lannery Storm", "Legendary Creature — Human Pirate",
                "Haste\nWhenever Captain Lannery Storm attacks, create a Treasure token.\nWhenever you sacrifice a Treasure, Captain Lannery Storm gets +1/+0 until end of turn.", "{2}{R}", 3));

        Assert.Equal(new Mana(ColorMask.White | ColorMask.Blue, 1), deck.Library[0].PermanentMana);
        Assert.Equal(0, deck.Library[1].PermanentMana.Amount);
        Assert.Equal(1, deck.Library[1].SacrificeMana.Amount);
        Assert.Equal(ColorMask.White | ColorMask.Blue | ColorMask.Black | ColorMask.Red, deck.Library[2].SearchedLandTypes);
        Assert.True(deck.Library[2].SearchedLandsEnterTapped);
        Assert.Equal(ColorMask.Green, deck.Library[3].SearchedLandTypes);
        Assert.False(deck.Library[3].SearchesBasicLandsOnly);
        Assert.Equal(2, deck.Library[4].LandsToBattlefield);
        Assert.Equal(CardType.Artifact | CardType.Enchantment, deck.Library[5].Search?.Types);
        Assert.Equal(Destination.LibraryTop, deck.Library[5].Search?.Destination);
        Assert.Contains(new Effect(EffectKind.Treasure, Trigger.Resolution, 2), deck.Library[6].Effects);
        Assert.Contains(new Effect(EffectKind.Treasure, Trigger.SelfAttack, 1), deck.Library[7].Effects);
    }

    /// <summary>Excludes reminder text from creature reading status.</summary>
    [Theory]
    [InlineData("", GoldfishCardStatus.Full)]
    [InlineData("Flying, reach", GoldfishCardStatus.Full)]
    [InlineData("Flying, annihilator 2", GoldfishCardStatus.Partial)]
    [InlineData("Annihilator 2", GoldfishCardStatus.None)]
    [InlineData("(Draw a card.)", GoldfishCardStatus.Full)]
    public void CreatureReadingStatusIgnoresReminderText(string text, GoldfishCardStatus expected)
    {
        var creature = Profile(Card("Test Creature", "Creature", text, "{1}", 1)).Library[0];

        Assert.Equal(expected, creature.ReadingStatus);
        if (expected == GoldfishCardStatus.Full && text != "Flying, reach")
        {
            Assert.Empty(creature.Lines);
        }
    }

    /// <summary>Keeps unsupported riders unread when another instruction on the line is recognized.</summary>
    [Theory]
    [InlineData("Draw a card, then discard a card.")]
    [InlineData("Destroy target creature. Discard a card.")]
    public void ReadingOneInstructionDoesNotClaimItsRiders(string text)
    {
        var card = Profile(Card("Test Spell", "Sorcery", text, "{1}", 1)).Library[0];

        Assert.Equal(GoldfishCardStatus.Partial, card.ReadingStatus);
        Assert.Equal(GoldfishLineStatus.PartlyRead, Assert.Single(card.Lines).Status);
    }

    /// <summary>Verifies that native readers cover the supported Oracle instructions.</summary>
    [Fact]
    public void ExistingReadersCoverSupportedInstructions()
    {
        var rock = Card("Test Rock", "Artifact", "{T}: Add {C}.", "{1}", 1)
            with
        {
            ProducedMana = ["C"],
        };
        var deck = Profile(
            Card("Test Removal", "Instant", "Destroy target creature.", "{1}{B}", 2),
            rock,
            Card("Test Tutor", "Sorcery", "Search your library for a creature card, reveal it, put it into your hand, then shuffle.", "{1}{G}", 2),
            Card("Test Ship", "Artifact — Spacecraft", "Station (Tap a creature you control.)\n3+ | Flying\n6+ | Haste, vigilance", "{3}", 3));
        Assert.All(deck.Library.Take(4), card =>
        {
            Assert.NotEmpty(card.Lines);
            Assert.Equal(GoldfishCardStatus.Full, card.ReadingStatus);
        });
    }

    /// <summary>Marks known land entry text and modeled landfall effects as read.</summary>
    [Fact]
    public void LandEntryAndSupportedLandfallAreRead()
    {
        var land = Card("Test Gate", "Land", "This land enters tapped.\n{T}: Add {G}.", "", 0)
            with
        {
            ProducedMana = ["G"],
        };
        var deck = Profile(land, Card("Test Landfall", "Enchantment",
            "Landfall — Whenever a land you control enters, draw a card.", "{1}{G}", 2));

        Assert.All(deck.Library.Take(2), card => Assert.Equal(GoldfishCardStatus.Full, card.ReadingStatus));
        Assert.Equal(Trigger.Landfall, Assert.Single(deck.Library[1].Effects).Trigger);
    }

    /// <summary>Retains the matching source line index for each interpreted effect.</summary>
    [Fact]
    public void EffectsKeepTheirSourceLineIndexes()
    {
        var card = Profile(Card("Test Spell", "Sorcery",
            "(Reminder text.)\nDraw a card and create a Treasure token.\nScry 1.\nEach opponent loses 2 life.", "{1}", 1)).Library[0];

        Assert.Equal(new[] { 0, 0, 2 }, card.EffectLineIndexes);
        Assert.Equal(new[] { GoldfishLineStatus.Read, GoldfishLineStatus.Read, GoldfishLineStatus.Read },
            card.Lines.Select(line => line.Status));
    }

    /// <summary>Profiles a fixture deck containing the supplied card descriptions.</summary>
    internal static GoldfishDeck Profile(params ScryfallCardData[] cards)
    {
        var entries = cards.Select(card => new DeckCardEntry { Card = card, Quantity = 1 }).ToList();
        entries.Add(new DeckCardEntry { Card = Forest, Quantity = 60 - cards.Length });
        entries.Add(new DeckCardEntry
        {
            Card = Card("Isamaru, Hound of Konda", "Legendary Creature — Dog", "", "{W}", 1) with { Power = "2" },
            Quantity = 1,
            IsCommander = true,
        });
        return GoldfishCardProfiler.Profile(entries);
    }

    /// <summary>Builds Scryfall-style card facts for the profiler fixtures.</summary>
    internal static ScryfallCardData Card(string name, string type, string oracle, string? cost = null, double value = 0) =>
        new() { Name = name, TypeLine = type, OracleText = oracle, ManaCost = cost, Cmc = value };
}
