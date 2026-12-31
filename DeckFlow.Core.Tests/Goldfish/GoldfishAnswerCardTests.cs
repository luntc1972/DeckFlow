using System.Text.Json;
using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Manabase;
using ManaColor = DeckFlow.Core.Goldfish.GoldfishCard.ManaColor;
using Xunit;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardRuleTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Exercises the profiling, reading, and payment rules for answer spells.</summary>
public sealed class GoldfishAnswerCardTests
{
    /// <summary>Uses the same Oracle text for profiling and reading Rhystic Study.</summary>
    private const string RhysticLine = "Whenever an opponent casts a spell, you may draw a card unless that player pays {1}.";
    /// <summary>Uses the complete line because the native tax spans two sentences.</summary>
    private const string TitheLine = "Whenever an opponent draws a card, that player may pay {2}. If the player doesn't, you create a Treasure token.";
    /// <summary>Shares the table damage line between the profiler fixture and applicator test.</summary>
    private const string PrometheusLine = "8+ | Multivector Assault Mode — Whenever U.S.S. Prometheus deals combat damage to an opponent, it deals that much damage to each other opponent.";
    /// <summary>Includes Station and both charge tiers in the Prometheus profile.</summary>
    private const string PrometheusOracle = "Station (Tap another creature you control: Put charge counters equal to its power on this Spacecraft. Station only as a sorcery. It's an artifact creature at 4+.)\n4+ | Flying\n" + PrometheusLine;
    /// <summary>Names the front face for the transform profile.</summary>
    private const string SmithyFront = "Thousand Moons Smithy";
    /// <summary>Names the land face for the transform profile.</summary>
    private const string SmithyBack = "Barracks of the Thousand";
    /// <summary>Matches the combined name that the profiler and entry model use.</summary>
    private const string Smithy = SmithyFront + " // " + SmithyBack;
    /// <summary>Uses the quoted entry ability to exercise the native line guard.</summary>
    private const string SmithyEntry = "When Thousand Moons Smithy enters, create a white Gnome Soldier artifact creature token with \"This token's power and toughness are each equal to the number of artifacts and/or creatures you control.\"";
    /// <summary>Exercises the unused transform trigger on the front face.</summary>
    private const string SmithyTransform = "At the beginning of your first main phase, you may tap five untapped artifacts and/or creatures you control. If you do, transform Thousand Moons Smithy.";
    /// <summary>Matches the back-face token line after the profiler removes quotes.</summary>
    private const string SmithyToken = "Whenever you cast an artifact or creature spell using mana produced by Barracks of the Thousand, create a white Gnome Soldier artifact creature token with";
    /// <summary>Supplies the full token ability so the fixture exercises quote removal.</summary>
    private const string SmithyTokenQuote = " \"This token's power and toughness are each equal to the number of artifacts and/or creatures you control.\"";

    private const string CommanderAlternativeCost = "If you control a commander, you may cast this spell without paying its mana cost.";
    private const string FierceGuardianship = CommanderAlternativeCost + "\nCounter target noncreature spell.";
    private const string SwanSong = "Counter target enchantment, instant, or sorcery spell. Its controller creates a 2/2 blue Bird creature token with flying.";
    private const string DeadlyRollick = CommanderAlternativeCost + "\nExile target creature.";
    private const string CyclonicRift = "Return target nonland permanent you don't control to its owner's hand.\n"
        + "Overload {6}{U} (You may cast this spell for its overload cost. If you do, change \"target\" in its text to \"each.\")";
    private const string Repulse = "Return target creature to its owner's hand.\nDraw a card.";
    private const string PietyCharm = "Choose one —\n• Destroy target Aura attached to a creature.\n"
        + "• Target Soldier creature gets +2/+2 until end of turn.\n• Creatures you control gain vigilance until end of turn.";
    private const string DrawMode = "• Target player draws two cards.";
    private const string FlameOfAnor = "Choose one. If you control a Wizard as you cast this spell, you may choose two instead.\n"
        + DrawMode + "\n• Destroy target artifact.\n• Flame of Anor deals 5 damage to target creature.";
    private const string ModalBounce = "Choose one —\n" + DrawMode + "\n• Return target creature to its owner's hand.";
    private const string CityOfDeathChapterOne = "I — Create a Treasure token.";
    private const string CityOfDeathLaterChapters = "II, III, IV, V, VI — Create a token that's a copy of target non-Saga token you control.";
    private const string CityOfDeathOracle = "(As this Saga enters and after your draw step, add a lore counter. Sacrifice after VI.)\n"
        + CityOfDeathChapterOne + "\n" + CityOfDeathLaterChapters;
    private const string DrawReading = """
        "outcome":"effects","effects":[{"kind":"draw","trigger":"resolution","amount":2}]
        """;

    /// <summary>Recognizes a counterspell that can legally target an instant or sorcery.</summary>
    [Theory]
    [InlineData("Swan Song", "{U}", 1, SwanSong, 0, false)]
    [InlineData("Fierce Guardianship", "{2}{U}", 3, FierceGuardianship, 1, true)]
    [InlineData("Dovin's Veto", "{W}{U}", 2, "This spell can't be countered.\nCounter target noncreature spell.", 1, true)]
    [InlineData("An Offer You Can't Refuse", "{U}", 1, "Counter target noncreature spell. Its controller creates two Treasure tokens.", 0, false)]
    [InlineData("Spider-Sense", "{1}{U}", 2, "Counter target instant spell, sorcery spell, or triggered ability.", 0, true)]
    [InlineData("Muddle the Mixture", "{U}{U}", 2, "Counter target instant or sorcery spell.\n"
        + "Transmute {1}{U}{U} ({1}{U}{U}, Discard this card: Search your library for a card with the same mana value as this card, reveal it, put it into your hand, then shuffle. Transmute only as a sorcery.)", 0, true)]
    [InlineData("Ability or noncreature counter", "{U}", 1, "Counter target activated ability, triggered ability, or noncreature spell.", 0, true)]
    public void ProfilesCounterspellThatCanHitInstantsAndSorceries(
        string name, string cost, int value, string oracle, int lineIndex, bool singleSentence)
    {
        var card = ProfileCard(name, "Instant", oracle, cost, value);

        Assert.True(card.Answers.HasFlag(Answer.Counterspell), $"{name} should have Answer.Counterspell.");
        var line = card.Lines[lineIndex];
        if (singleSentence)
        {
            Assert.Equal(GoldfishLineStatus.Read, line.Status);
        }
        else
        {
            Assert.NotEqual(GoldfishLineStatus.Unread, line.Status);
        }
    }

    /// <summary>Leaves narrow and permanent-only counters outside the generic counterspell role.</summary>
    [Theory]
    [InlineData("Instant", "Counter target creature spell.")]
    [InlineData("Instant", "Counter target instant spell.")]
    [InlineData("Instant", "Counter target sorcery spell.")]
    [InlineData("Instant", "Counter target activated or triggered ability.")]
    [InlineData("Instant", "Counter target creature spell or triggered ability.")]
    [InlineData("Instant", "Counter target artifact or enchantment spell.")]
    [InlineData("Creature", "{U}, Sacrifice this creature: Counter target noncreature spell.")]
    public void LeavesNarrowAndPermanentCountersWithoutCounterspell(string type, string oracle)
    {
        var card = ProfileCard("Counter guard", type, oracle, "{U}", 1);

        Assert.False(card.Answers.HasFlag(Answer.Counterspell), $"{oracle} should not have Answer.Counterspell.");
    }

    /// <summary>Identifies targeted removal and marks its supported instruction as read.</summary>
    [Theory]
    [InlineData("Cyclonic Rift", "{1}{U}", 2, CyclonicRift, 0)]
    [InlineData("Hoodwink", "{1}{U}", 2, "Return target artifact, enchantment, or land to its owner's hand.", 0, true)]
    [InlineData("Chaos Warp", "{2}{R}", 3, "The owner of target permanent shuffles it into their library, then reveals the top card of their library. If it's a permanent card, they put it onto the battlefield.", 0)]
    [InlineData("Snuff Out", "{3}{B}", 4, "If you control a Swamp, you may pay 4 life rather than pay this spell's mana cost.\nDestroy target nonblack creature. It can't be regenerated.", 1)]
    [InlineData("Deadly Rollick", "{3}{B}", 4, DeadlyRollick, 1)]
    [InlineData("Spell or permanent bounce", "{U}", 1, "Return target spell or nonland permanent an opponent controls to its owner's hand.", 0)]
    [InlineData("Curly apostrophe bounce", "{U}", 1, "Return target creature to its owner’s hand.", 0)]
    public void ProfilesTargetedRemovalAndReadsItsLine(
        string name, string cost, int value, string oracle, int lineIndex, bool singleSentence = false)
    {
        var card = ProfileCard(name, "Instant", oracle, cost, value);

        Assert.True(card.IsTargetedRemoval, $"{name} should be targeted removal.");
        Assert.NotEqual(GoldfishLineStatus.Unread, card.Lines[lineIndex].Status);
        if (singleSentence)
        {
            Assert.Equal(GoldfishLineStatus.Read, card.Lines[lineIndex].Status);
        }
    }

    /// <summary>Keeps unsupported targeting text outside the modeled removal role.</summary>
    [Theory]
    [InlineData("Instant", "Exile target creature you control, then return that card to the battlefield under your control.")]
    [InlineData("Instant", "Return target spell to its owner's hand.")]
    [InlineData("Instant", "Return target creature, then return target spell to its owner's hand.")]
    [InlineData("Instant", "Return target artifact, enchantment, or land you control to its owner's hand.")]
    [InlineData("Instant", "Return target creature card from your graveyard to your hand.")]
    [InlineData("Instant", Repulse)]
    [InlineData("Instant", "Return target Aura attached to a creature to its owner's hand.")]
    [InlineData("Instant", PietyCharm)]
    [InlineData("Sorcery", "Return target nonland permanent to its owner's hand.")]
    public void LeavesOtherEffectsWithoutTargetedRemoval(string type, string oracle)
    {
        var card = ProfileCard(oracle == Repulse ? "Repulse" : "Removal guard", type, oracle, "{2}{U}", 3);

        Assert.False(card.IsTargetedRemoval, $"{oracle} should not be targeted removal.");
        if (oracle == Repulse)
        {
            Assert.Contains(card.Effects, effect => effect.Kind == EffectKind.Draw);
        }
    }

    /// <summary>Restores proactive casting when a saved reading supplies a draw mode.</summary>
    [Fact]
    public void SavedDrawReadingRestoresProactiveCasting()
    {
        const string name = "Modal bounce fixture";
        const string oracle = ModalBounce;
        var card = ProfileCard(name, "Instant", oracle, "{1}{U}{R}", 3);
        var baseline = ProfileCard(name, "Sorcery", oracle, "{1}{U}{R}", 3);
        Assert.True(card.IsTargetedRemoval);
        Assert.False(baseline.IsTargetedRemoval);
        Assert.NotEqual(baseline.TableInteraction, card.TableInteraction);

        var mountain = TableAnswerTestDecks.Island with { Name = "Mountain", LandMana = new Mana(ManaColor.Red, 1), LandTypes = ManaColor.Red };
        var deck = Deck([Captain], [card, TableAnswerTestDecks.Island, TableAnswerTestDecks.Island, mountain]);
        var applied = ApplyDrawModeReading(deck, name, DrawReading);
        Assert.Single(applied.AppliedReadings);
        var after = applied.Deck.Library[0];

        Assert.False(after.IsTargetedRemoval);
        Assert.Equal(baseline.TableInteraction, after.TableInteraction);
        Assert.Equal(baseline.Lines.Select(line => line.Text == DrawMode
            ? line with { Status = GoldfishLineStatus.AiRead }
            : line), after.Lines);

        var player = SoloGame(applied.Deck).Player!;
        player.Open();
        for (int id = 2; id <= 4; id++)
        {
            Assert.True(player.Hand.Remove(id));
            player.EnterLand(id);
        }

        int handBeforeTurn = player.Hand.Count;
        Assert.Contains(1, player.Hand);
        player.TakeTurn();

        Assert.DoesNotContain(1, player.Hand);
        Assert.Equal(handBeforeTurn + 2, player.Hand.Count);
    }

    /// <summary>Preserves native removal when the saved reading adds no effects.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SavedReadingWithoutEffectsKeepsNewRemoval(bool approximate)
    {
        var card = ProfileCard("Flame of Anor", "Instant", FlameOfAnor, "{1}{U}{R}", 3);
        var deck = Deck([Captain], [card]);
        GoldfishReadingApplication applied;
        if (approximate)
        {
            // The JSON reader requires effects for approximate readings.
            var reading = new GoldfishReading(card.Name, DrawMode, GoldfishReadingOutcome.Approximate, [],
                reason: "No draw is modelled.");
            applied = GoldfishReadingApplicator.Apply(deck, new GoldfishReadingResult([reading], []));
        }
        else
        {
            applied = ApplyDrawModeReading(deck, card.Name, """
                "outcome":"cannot be expressed"
                """);
        }

        var after = applied.Deck.Library[0];
        var beforeLine = Assert.Single(card.Lines, line => line.Text == DrawMode);
        var expectedStatus = approximate ? GoldfishLineStatus.Approximate : beforeLine.Status;

        Assert.True(card.IsTargetedRemoval);
        Assert.True(after.IsTargetedRemoval);
        Assert.Equal(card.TableInteraction, after.TableInteraction);
        Assert.Empty(after.Effects);
        Assert.Empty(applied.Warnings);
        Assert.Equal(expectedStatus, Assert.Single(after.Lines, line => line.Text == DrawMode).Status);
    }

    /// <summary>Preserves the card's existing removal role while adding a draw reading.</summary>
    [Fact]
    public void SavedDrawReadingKeepsLegacyRemoval()
    {
        const string oracle = "Choose one —\n• Destroy target creature.\n" + DrawMode;
        var card = ProfileCard("Legacy removal fixture", "Instant", oracle, "{1}{U}{R}", 3);
        var applied = ApplyDrawModeReading(Deck([Captain], [card]), card.Name, DrawReading);
        Assert.Single(applied.AppliedReadings);
        var after = applied.Deck.Library[0];

        Assert.True(card.IsTargetedRemoval);
        Assert.True(after.IsTargetedRemoval);
        Assert.Equal(card.TableInteraction, after.TableInteraction);
        Assert.Equal(2, Assert.Single(after.Effects).Amount);
    }

    /// <summary>Applies a draw reading to the named alternative mode of the spell.</summary>
    private static GoldfishReadingApplication ApplyDrawModeReading(GoldfishDeck deck, string name, string reading)
    {
        var result = GoldfishReadingReader.Read($$"""[{"card":"{{name}}","line":"{{DrawMode}}",{{reading}}}]""");
        Assert.Empty(result.Errors);
        var applied = GoldfishReadingApplicator.Apply(deck, result);
        Assert.Empty(applied.Warnings);
        return applied;
    }

    /// <summary>Checks the brief omits played magecraft and only shipped rules can be replaced.</summary>
    [Theory]
    [InlineData("Archmage Emeritus", "draw a card.", false)]
    [InlineData("Storm-Kiln Artist", "create a Treasure token.", false)]
    [InlineData("Archmage Emeritus", "draw a card.", true)]
    [InlineData("Veyran, Voice of Duality", "Veyran gets +1/+1 until end of turn.", false)]
    [InlineData("Veyran, Voice of Duality", "Veyran gets +1/+1 until end of turn.", true)]
    public void PlayedMagecraftLineIsOmittedAndRefused(string name, string clause, bool approximate)
    {
        bool shipped = name is "Archmage Emeritus" or "Storm-Kiln Artist";
        string line = shipped
            ? Assert.Single(GoldfishShippedRules.ByCard[name]).Line
            : "Magecraft — Whenever you cast or copy an instant or sorcery spell, " + clause;
        var card = shipped
            ? GoldfishShippedRuleTests.ShippedCard(name)
            : ProfileCard(name, "Creature", line, "{0}", 0);
        var spell = ProfileCard("Cantrip", "Sorcery", "Draw a card.", "{0}", 0);
        var deck = Deck([Captain], [card, spell]);
        string brief = GoldfishReadingBrief.Build(deck, []);
        // The brief prints the whole card as context, so check its list of open lines.
        Assert.DoesNotContain("Unread: " + line, brief);
        Assert.DoesNotContain("Partly read: " + line, brief);
        if (name == "Archmage Emeritus")
        {
            Assert.DoesNotContain(name, brief);
        }

        string outcome = approximate ? "approximate" : "effects";
        string reason = approximate ? "\"reason\":\"Estimated value.\"," : "";
        var result = GoldfishReadingReader.Read($$"""
            [{"card":"{{name}}","line":"{{line}}","outcome":"{{outcome}}",{{reason}}
              "effects":[{"kind":"draw","trigger":"resolution","amount":1}]}]
            """);
        Assert.Empty(result.Errors);

        var applied = GoldfishReadingApplicator.Apply(deck, result);

        if (shipped)
        {
            Assert.Null(card.SimulationNote);
            Assert.Equal(Trigger.Magecraft, Assert.Single(card.Effects).Trigger);
            Assert.Empty(applied.Warnings);
            Assert.Single(applied.AcceptedReadings);
            Assert.Single(applied.AppliedReadings);
            var replacement = Assert.Single(applied.Deck.Library, candidate => candidate.Name == name);
            Assert.Equal(Trigger.Resolution, Assert.Single(replacement.Effects).Trigger);
            return;
        }

        Assert.Empty(applied.AppliedReadings);
        Assert.Empty(applied.AcceptedReadings);
        Assert.Equal($"{name}: reading for \"{line}\" was refused because the simulator already plays it: \"{card.SimulationNote}\"",
            Assert.Single(applied.Warnings));
        Assert.Same(deck, applied.Deck);

        var options = new GoldfishOptions
        {
            Games = GoldfishOptions.MinimumGames,
            Brackets = [3],
            Seed = 1,
        };
        Assert.Equal(JsonSerializer.Serialize(GoldfishSimulator.Run(deck, options)),
            JsonSerializer.Serialize(GoldfishSimulator.Run(applied.Deck, options)));
    }

    /// <summary>Runs a user reading for an activation beside the shipped opponent trigger.</summary>
    [Fact]
    public void OpenLineAppearsBesideTheShippedRuleAndItsReadingDrawsACard()
    {
        const string name = "Gleaming Splendor";
        const string line = "{2}{W}: Two target players each draw a card.";
        const string played = "Whenever an opponent draws their second card each turn, you create a Treasure token.";
        var card = ProfileCard(name, "Enchantment", played + "\n" + line, "{0}", 0);
        var deck = Deck([Captain], [card]);
        string brief = GoldfishReadingBrief.Build(deck, [], table: true);

        Assert.Contains(name, brief);
        Assert.Null(card.SimulationNote);
        Assert.True(Assert.Single(card.Lines, oracleLine => oracleLine.Text == played).FromCardRule);
        Assert.Contains("Unread: " + line, brief);
        Assert.DoesNotContain("Unread: " + played, brief);
        var result = GoldfishReadingReader.Read($$"""
            [{"card":"{{name}}","line":"{{line}}","outcome":"approximate","reason":"Models the pilot's draw.",
              "effects":[{"kind":"draw","trigger":"activation","manaCost":3,"taps":false,"amount":1}]}]
            """);
        Assert.Empty(result.Errors);

        var applied = GoldfishReadingApplicator.Apply(deck, result);

        Assert.Empty(applied.Warnings);
        Assert.Single(applied.AppliedReadings);
        var player = SoloGame(applied.Deck).Player!;
        player.Open();
        Assert.True(player.Cast(player.CommanderCount));
        int hand = player.Hand.Count;
        player.Mana.Float(new Mana(ManaColor.White, 3));
        player.Policy.Activate();
        Assert.Equal(hand + 1, player.Hand.Count);
    }

    /// <summary>Checks that an open line still needs a reading after profiling its card.</summary>
    [Theory]
    [InlineData("Animate Dead", "Enchantment — Aura", "Enchanted creature gets -1/-0.")]
    [InlineData("City of Death", "Enchantment — Saga", CityOfDeathOracle)]
    [InlineData("Genesis Device", "Artifact", "{3}{G}{G}, {T}, Sacrifice Genesis Device: Sacrifice any number of lands you control, then search your library for up to that many land cards, put them onto the battlefield tapped, then shuffle. Activate only as a sorcery.")]
    [InlineData("Gleaming Splendor", "Enchantment", "{2}{W}: Two target players each draw a card.")]
    [InlineData("K'rrik, Son of Yawgmoth", "Legendary Creature", "Whenever you cast a black spell, put a +1/+1 counter on K'rrik.")]
    [InlineData("Seven of Nine, Unassimilated", "Legendary Creature", "{6}{U}: Seven of Nine's base power and toughness become 7/9. Activate only if you control seven or more differently named lands.")]
    [InlineData("Spot, Felis catus", "Legendary Creature", "Whenever Spot or another nontoken legendary permanent you control enters, create a Food token.\n{4}, Sacrifice a Food: Destroy target artifact.")]
    [InlineData("Starscape Cleric", "Creature", "This creature can't block.")]
    [InlineData("The Cabbage Merchant", "Legendary Creature", "Tap two untapped Foods you control: Add one mana of any color.")]
    [InlineData(Smithy, "Artifact", SmithyEntry)]
    public void OpenLinesStillMatchTheProfiler(string name, string type, string oracle)
    {
        var card = name == Smithy
            ? ProfileSmithy()
            : ProfileCard(name, type, oracle, "{0}", 0);

        if (name == "Gleaming Splendor")
        {
            Assert.Null(card.SimulationNote);
            Assert.Equal(oracle, Assert.Single(GoldfishReadingBrief.LinesToRead(card, table: true)).Text);
            return;
        }

        Assert.NotNull(card.SimulationNote);
        var expected = GoldfishPlayer.OpenLines.Where(entry => entry.Card == name).Select(entry => entry.Line);
        Assert.Equal(expected, GoldfishReadingBrief.LinesToRead(card, table: true).Select(line => line.Text));
    }

    /// <summary>Reports the land entry as read and keeps the activated ability open to readings.</summary>
    [Fact]
    public void MinasTirithEntryIsReadAndDrawRemainsOpen()
    {
        const string entry = "Minas Tirith enters tapped unless you control a legendary creature.";
        const string draw = "{1}{W}, {T}: Draw a card. Activate only if you attacked with two or more creatures this turn.";
        var card = ProfileCard("Minas Tirith", "Legendary Land", entry + "\n{T}: Add {W}.\n" + draw, "{0}", 0);

        Assert.Null(card.SimulationNote);
        Assert.Equal(GoldfishLineStatus.Read, Assert.Single(card.Lines, line => line.Text == entry).Status);
        Assert.Equal(draw, Assert.Single(GoldfishReadingBrief.LinesToRead(card, table: true)).Text);
    }

    /// <summary>Checks that the exceptions and the independent Oracle fixture cover the same number of lines.</summary>
    [Fact]
    public void OpenLineFixturesCoverEveryException()
    {
        Assert.Equal(11, GoldfishPlayer.OpenLines.Count);
    }

    /// <summary>Checks that each table-only line still matches a noted card and needs a reading in solo runs.</summary>
    [Theory]
    [InlineData("Antagonist Incorporator", "Artifact Creature — Borg", "Artifact creatures you control have \"Whenever this creature deals combat damage to a player, you may pay {1}. If you do, create a 1/1 colorless Borg artifact creature token.\"", "{2}", 2)]
    [InlineData("Authority of the Consuls", "Enchantment", "Whenever a creature an opponent controls enters, you gain 1 life.")]
    [InlineData("Esper Sentinel", "Artifact Creature", "Whenever an opponent casts their first noncreature spell each turn, draw a card unless that player pays {X}, where X is this creature's power.")]
    [InlineData("Rhystic Study", "Enchantment", RhysticLine)]
    [InlineData("Smothering Tithe", "Enchantment", TitheLine)]
    [InlineData("The Cabbage Merchant", "Legendary Creature", "Whenever an opponent casts a noncreature spell, create a Food token.")]
    [InlineData("The Queen of Dale", "Legendary Creature", "Whenever an opponent casts their first noncreature spell each turn, you recruit.")]
    [InlineData("The Theorist, Jace Beleren", "Legendary Creature", "At the beginning of each opponent's draw step, you draw a card.")]
    [InlineData("U.S.S. Prometheus, Prototype", "Legendary Artifact — Spacecraft", PrometheusOracle, "{5}", 5)]
    [InlineData("Walking Ballista", "Artifact Creature — Construct", "This creature enters with X +1/+1 counters on it.\n{4}: Put a +1/+1 counter on this creature.\nRemove a +1/+1 counter from this creature: It deals 1 damage to any target.", "{X}{X}", 0)]
    public void TableOnlyLinesStillMatchTheProfiler(string name, string type, string oracle, string cost = "{0}", int manaValue = 0)
    {
        var card = ProfileCard(name, type, oracle, cost, manaValue);

        Assert.NotNull(card.SimulationNote);
        var expected = GoldfishPlayer.TableOnlyLines.Where(entry => entry.Card == name).Select(entry => entry.Line);
        var lines = GoldfishReadingBrief.LinesToRead(card).ToArray();
        Assert.NotEmpty(lines);
        Assert.Equal(expected.Order(StringComparer.Ordinal), lines.Select(line => line.Text).Order(StringComparer.Ordinal));
        Assert.All(lines, line =>
        {
            Assert.False(GoldfishPlayer.PlaysLine(card, line, table: false));
            Assert.True(GoldfishPlayer.PlaysLine(card, line, table: true));
        });
    }

    /// <summary>Checks that shipped opponent rules read their exact Oracle lines.</summary>
    [Theory]
    [InlineData("Archivist of Oghma", "Creature", "Whenever an opponent searches their library, you gain 1 life and draw a card.")]
    [InlineData("Gleaming Splendor", "Enchantment", "Whenever an opponent draws their second card each turn, you create a Treasure token.")]
    [InlineData("Kambal, Consul of Allocation", "Legendary Creature", "Whenever an opponent casts a noncreature spell, that player loses 2 life and you gain 2 life.")]
    [InlineData("Sheoldred, the Apocalypse", "Legendary Creature", "Whenever an opponent draws a card, they lose 2 life.")]
    public void ShippedOpponentLinesStillMatchTheProfiler(string name, string type, string oracle)
    {
        var card = ProfileCard(name, type, oracle, "{0}", 0);

        Assert.Null(card.SimulationNote);
        var line = Assert.Single(card.Lines);
        Assert.True(line.FromCardRule);
        Assert.Equal(GoldfishLineStatus.Read, line.Status);
        Assert.Empty(GoldfishReadingBrief.LinesToRead(card, table: true));
    }

    /// <summary>Checks that the table-only fixtures cover every line in the list.</summary>
    [Fact]
    public void TableOnlyFixturesCoverEveryException()
    {
        Assert.Equal(11, GoldfishPlayer.TableOnlyLines.Count);
    }

    /// <summary>Allows approximations for inactive rival triggers, including the partly read draw tax.</summary>
    [Theory]
    [InlineData("Rhystic Study", RhysticLine, "draw")]
    [InlineData("Smothering Tithe", TitheLine, "treasure")]
    public void OpponentLineAppearsAndAcceptsReadingsOnlyInOneDeckRuns(string name, string line, string kind)
    {
        var card = ProfileCard(name, "Enchantment", line, "{0}", 0);
        var deck = Deck([Captain], [card]);
        Assert.Contains(line, GoldfishReadingBrief.Build(deck, []));
        Assert.DoesNotContain(line, GoldfishReadingBrief.Build(deck, [], table: true));

        var result = GoldfishReadingReader.Read($$"""
            [{"card":"{{name}}","line":"{{line}}","outcome":"approximate","reason":"Approximates the payoff on a rival turn.",
              "effects":[{"kind":"{{kind}}","trigger":"opponentCastsSpell","amount":1}]}]
            """);
        Assert.Empty(result.Errors);

        var solo = GoldfishReadingApplicator.Apply(deck, result);
        Assert.Empty(solo.Warnings);
        Assert.Equal(line, Assert.Single(solo.AppliedReadings).Line);

        var table = GoldfishReadingApplicator.Apply(deck, result, table: true);
        Assert.Contains("was refused because the simulator already plays it", Assert.Single(table.Warnings));
        Assert.Empty(table.AppliedReadings);
    }

    /// <summary>Accepts a combat-damage approximation for Prometheus in solo runs and protects the native table effect.</summary>
    [Fact]
    public void PrometheusCombatDamageReadingIsAcceptedOnlyInOneDeckRuns()
    {
        const string name = "U.S.S. Prometheus, Prototype";
        var card = ProfileCard(name, "Legendary Artifact — Spacecraft", PrometheusOracle, "{5}", 5);
        var deck = Deck([Captain], [card]);
        var result = GoldfishReadingReader.Read($$"""
            [{"card":"{{name}}","line":"{{PrometheusLine}}","outcome":"approximate","reason":"Approximates the damage to each other opponent.",
              "effects":[{"kind":"drain","trigger":"combatDamage","amount":2,"opponents":"each"}]}]
            """);
        Assert.Empty(result.Errors);

        var solo = GoldfishReadingApplicator.Apply(deck, result);
        Assert.Empty(solo.Warnings);
        Assert.Equal(PrometheusLine, Assert.Single(solo.AppliedReadings).Line);

        var table = GoldfishReadingApplicator.Apply(deck, result, table: true);
        Assert.Contains("was refused because the simulator already plays it", Assert.Single(table.Warnings));
        Assert.Empty(table.AppliedReadings);
    }

    /// <summary>Protects a shared trigger because the pilot's own spell still triggers it.</summary>
    [Fact]
    public void PilotHalfOfSharedTriggerKeepsLineClosed()
    {
        const string text = "Whenever a player casts their second spell each turn, proliferate.";
        var card = ProfileCard("Dreamtide Whale", "Creature", text, "{2}{U}", 3);

        Assert.True(GoldfishPlayer.PlaysLine(card, Assert.Single(card.Lines), table: false));
    }

    /// <summary>Accepts a Smithy back-face token approximation while protecting its native entry token.</summary>
    [Fact]
    public void SmithyTokenReadingIsAppliedAndEntryReadingIsRefused()
    {
        var card = ProfileSmithy();
        var deck = Deck([Captain], [card]);
        string entry = Assert.Single(card.Lines, line => line.Text.StartsWith("When Thousand Moons Smithy enters", StringComparison.Ordinal)).Text;
        var result = GoldfishReadingReader.Read($$"""
            [{"card":"{{Smithy}}","line":"{{SmithyToken}}","outcome":"approximate","reason":"Uses a fixed-size token on each spell cast.",
              "effects":[{"kind":"tokens","trigger":"spellCast","count":1,"power":2,"creatureType":"Gnome"}]},
             {"card":"{{Smithy}}","line":"{{entry}}","outcome":"approximate","reason":"Uses a fixed-size entry token.",
              "effects":[{"kind":"tokens","trigger":"resolution","count":1,"power":2,"creatureType":"Gnome"}]}]
            """);
        Assert.Empty(result.Errors);

        var application = GoldfishReadingApplicator.Apply(deck, result);

        Assert.Equal(SmithyToken, Assert.Single(application.AppliedReadings).Line);
        Assert.Contains(application.Warnings, warning => warning.Contains($"reading for \"{entry}\" was refused because the simulator already plays it"));
    }

    /// <summary>Applies the first chapter's Treasure reading and refuses a reading for the modeled chapters.</summary>
    [Fact]
    public void CityOfDeathReadingCreatesOneTreasureAndRefusesLaterChapters()
    {
        const string name = "City of Death";
        var card = ProfileCard(name, "Enchantment — Saga", CityOfDeathOracle, "{0}", 0);
        var deck = Deck([Captain], [card]);
        var result = GoldfishReadingReader.Read($$"""
            [{"card":"{{name}}","line":"{{CityOfDeathChapterOne}}","outcome":"effects",
              "effects":[{"kind":"treasure","trigger":"resolution","amount":1}]},
             {"card":"{{name}}","line":"{{CityOfDeathLaterChapters}}","outcome":"effects",
              "effects":[{"kind":"treasure","trigger":"resolution","amount":1}]}]
            """);
        Assert.Empty(result.Errors);

        var applied = GoldfishReadingApplicator.Apply(deck, result);

        Assert.Equal(CityOfDeathChapterOne, Assert.Single(applied.AppliedReadings).Line);
        Assert.Equal($"{name}: reading for \"{CityOfDeathLaterChapters}\" was refused because the simulator already plays it: \"{card.SimulationNote}\"",
            Assert.Single(applied.Warnings));
        var player = SoloGame(applied.Deck).Player!;
        player.Open();
        Assert.True(player.Cast(player.CommanderCount));
        Assert.Equal(1, player.ResourceTokenCount(GoldfishTokenType.Treasure));
    }

    /// <summary>Allows Fierce Guardianship to protect for free only with a live commander.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FierceGuardianshipProtectsWithoutManaOnlyWithCommander(bool withCommander)
    {
        var card = ProfileCard("Fierce Guardianship", "Instant", FierceGuardianship, "{2}{U}", 3);
        var player = SoloGame(Deck([Captain], [card])).Player!;
        player.Hand.Add(1);
        if (withCommander)
        {
            player.Resolve(0);
        }

        Assert.Equal(0, player.Mana.Available);
        if (withCommander)
        {
            Assert.True(player.Protect(Answer.Counterspell), "Fierce Guardianship should protect for free with the commander in play.");
            Assert.DoesNotContain(1, player.Hand);
        }
        else
        {
            Assert.False(player.Protect(Answer.Counterspell), "Fierce Guardianship should need mana without the commander in play.");
            Assert.Contains(1, player.Hand);
        }
    }

    /// <summary>Uses one Island to pay for protection with Swan Song.</summary>
    [Fact]
    public void SwanSongProtectsWithOneIsland()
    {
        var card = ProfileCard("Swan Song", "Instant", SwanSong, "{U}", 1);
        var player = SoloGame(Deck([Captain], [card, TableAnswerTestDecks.Island])).Player!;
        player.Hand.Add(1);
        player.EnterLand(2, forceTapped: false);
        player.StartOwnTurn();

        Assert.True(player.Protect(Answer.Counterspell | Answer.Destroy), "Swan Song should protect with one untapped Island.");
    }

    /// <summary>Lets Deadly Rollick stop a win through removal alone.</summary>
    [Fact]
    public void DeadlyRollickSometimesStopsAWinAndNeverCounters()
    {
        var card = ProfileCard("Deadly Rollick", "Instant", DeadlyRollick, "{3}{B}", 4);
        var deck = Deck([Captain], [card]);
        int successes = 0;
        const int seedCount = 20;
        for (int seed = 1; seed <= seedCount; seed++)
        {
            var player = SoloGame(deck, seed).Player!;
            player.Resolve(0);
            player.Hand.Add(1);

            Assert.False(player.Protect(Answer.Counterspell), $"Deadly Rollick should not counter for seed {seed}.");
            if (player.Protect(Answer.Counterspell, stopWin: true))
            {
                successes++;
            }
        }

        Assert.True(successes > 0, "Deadly Rollick should stop a win for at least one seed.");
        Assert.True(successes < seedCount, "Deadly Rollick should fail to stop a win for at least one seed.");
    }

    /// <summary>Restricts table Swan Song to the spell types named in its text.</summary>
    [Theory]
    [InlineData("Enchantment", true)]
    [InlineData("Instant", true)]
    [InlineData("Sorcery", true)]
    [InlineData("Creature", false)]
    [InlineData("Artifact", false)]
    public void TableSwanSongMatchesOnlyItsListedSpellTypes(string type, bool expected)
    {
        var counter = ProfileCard("Swan Song", "Instant", SwanSong, "{U}", 1);
        var spell = ProfileCard(type + " spell", type, "", "{2}", 2);

        Assert.True(TableCounterspell.Matches(counter, spell) == expected, $"Swan Song match for {type} should be {expected}.");
    }

    /// <summary>Checks whether the table report recognizes Cyclonic Rift.</summary>
    [Fact]
    public void TableReportsCyclonicRiftAsSupported()
    {
        var card = ProfileCard("Cyclonic Rift", "Instant", CyclonicRift, "{1}{U}", 2);
        var decks = TableTestDecks.Create();
        decks[2] = Deck([Captain], [card, TableAnswerTestDecks.Island]);

        var report = TableSimulator.Run(decks, new TableOptions { Games = 100 });

        Assert.DoesNotContain(card.Name, report.Seats[2].UnmodelledCards);
    }

    /// <summary>Profiles one test answer card from its Oracle and mana facts.</summary>
    private static GoldfishCard ProfileCard(string name, string type, string oracle, string cost, int value) =>
        Assert.Single(Profile(Card(name, type, oracle, cost, value)).Library, card => card.Name == name);

    /// <summary>Profiles both faces so the tests exercise Oracle quote stripping and line boundaries.</summary>
    private static GoldfishCard ProfileSmithy() =>
        Assert.Single(Profile(Card(Smithy, "Artifact // Land", SmithyEntry, "{2}{W}{W}", 4) with
        {
            Layout = "transform",
            CardFaces =
            [
                new ScryfallFaceData
                {
                    Name = SmithyFront,
                    TypeLine = "Artifact",
                    ManaCost = "{2}{W}{W}",
                    OracleText = SmithyEntry + "\n" + SmithyTransform,
                },
                new ScryfallFaceData
                {
                    Name = SmithyBack,
                    TypeLine = "Land",
                    OracleText = "{T}: Add {W}.\n" + SmithyToken + SmithyTokenQuote,
                },
            ],
        }).Library, card => card.Name == Smithy);

    /// <summary>Starts a solo game with the supplied deck and answer scenario.</summary>
    private static GoldfishGame SoloGame(GoldfishDeck deck, int seed = 1) =>
        new(deck, null, seed, 0, null, new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true, CombatRoll = () => 1 });
}
