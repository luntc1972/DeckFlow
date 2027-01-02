using DeckFlow.Core.Goldfish;
using Xunit;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardRuleTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Exercises the profiling, reading, and payment rules for answer spells.</summary>
public sealed class GoldfishAnswerCardTests
{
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
    [Theory]
    [InlineData("Flame of Anor", FlameOfAnor)]
    [InlineData("Modal bounce fixture", ModalBounce)]
    public void SavedDrawReadingRestoresProactiveCasting(string name, string oracle)
    {
        var card = ProfileCard(name, "Instant", oracle, "{1}{U}{R}", 3);
        var baseline = ProfileCard(name, "Sorcery", oracle, "{1}{U}{R}", 3);
        Assert.True(card.IsTargetedRemoval);
        Assert.False(baseline.IsTargetedRemoval);
        if (oracle == ModalBounce)
        {
            Assert.NotEqual(baseline.TableInteraction, card.TableInteraction);
        }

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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Protect_ModalRemovalStopsAnAbstractWinWithoutDrawing(bool stack)
    {
        var card = ProfileCard("Flame of Anor", "Instant", FlameOfAnor, "{1}{U}{R}", 3);
        Assert.True(card.SpellMode?.HasRemoval);
        var deck = Deck([Captain], [card]);
        int successes = 0;
        for (int seed = 1; seed <= 20; seed++)
        {
            var game = new GoldfishGame(deck, null, seed, 0, null,
                new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true }, useStack: stack);
            var player = game.Player!;
            player.Open();
            Assert.Contains(1, player.Hand);
            int hand = player.Hand.Count;
            player.Mana.Float(new Mana(ManaColor.Red, 2));
            player.Mana.Float(new Mana(ManaColor.Blue, 1));
            int library = player.Library.Length;

            bool protectedWin = player.Protect(Answer.Counterspell, stopWin: true);

            Assert.Equal(!player.Hand.Contains(1), protectedWin);
            Assert.Equal(library, player.Library.Length);
            Assert.Equal(protectedWin ? 0 : 3, player.Mana.Available);
            Assert.Equal(protectedWin ? 1 : 0, player.SpellsCastThisTurn);
            if (protectedWin)
            {
                Assert.Equal(hand - 1, player.Hand.Count);
                successes++;
            }
        }
        Assert.InRange(successes, 1, 19);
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

    /// <summary>Starts a solo game with the supplied deck and answer scenario.</summary>
    private static GoldfishGame SoloGame(GoldfishDeck deck, int seed = 1) =>
        new(deck, null, seed, 0, null, new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true, CombatRoll = () => 1 });
}
