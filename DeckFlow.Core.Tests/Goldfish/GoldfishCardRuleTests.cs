using DeckFlow.Core.Goldfish;
using Xunit;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishStationTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Exercises native rules for tapping, commander discounts, and answer choice.</summary>
public sealed class GoldfishCardRuleTests
{
    private const string FirstTapText =
        "Whenever a creature you control becomes tapped during your turn, if it's the first time that creature has become tapped this turn, untap it.";
    private const string FreeText = "If you control a commander, you may cast this spell without paying its mana cost.";
    private const string ManeuverText = "Creatures you control gain indestructible until end of turn.";
    private const string GuardianshipText = "Counter target noncreature spell.";

    /// <summary>Recognizes the Captain's exact tap rule and rejects lookalike abilities.</summary>
    [Theory]
    [InlineData("'")]
    [InlineData("’")]
    public void ProfilesCaptainAndRejectsSimilarText(string apostrophe)
    {
        var captain = Card("Captain America, Living Legend", "Legendary Creature — Human Soldier Hero",
            $"Vigilance\n{FirstTapText.Replace("'", apostrophe)}", "{1}{W}{U}", 3) with
        { Power = "3", Toughness = "4" };
        var deck = Profile(captain, captain with
        {
            Name = "Similar",
            OracleText = "Whenever a creature you control becomes tapped during your turn, untap it.",
        });
        var profiled = Assert.Single(deck.Library, card => card.Name == captain.Name);
        Assert.True(profiled.UntapsFirstTap);
        Assert.Equal(2, profiled.Lines.Count);
        Assert.All(profiled.Lines, line => Assert.Equal(GoldfishLineStatus.Read, line.Status));
        Assert.False(Assert.Single(deck.Library, card => card.Name == "Similar").UntapsFirstTap);
    }

    /// <summary>Stations a Spacecraft before combat while keeping the creature ready to attack.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StationsBeforeCombatAndStillAttacks(bool withCaptain)
    {
        var player = Solo(withCaptain);
        var crew = Add(player, Crew, entered: -1);
        var ship = Add(player, HighTierShip);
        player.StartOwnTurn();

        GoldfishStation.Play(player, beforeCombat: true);
        Assert.Equal(withCaptain ? 3 : 0, ship.Charge);
        Assert.False(crew.Tapped);

        AssertAttacks(player);
        Assert.True(crew.Tapped);
        GoldfishStation.Play(player, beforeCombat: false);
        Assert.Equal(withCaptain ? 3 : 0, ship.Charge);
    }

    /// <summary>Allows a creature that attacked to station after combat when it stayed ready.</summary>
    [Theory]
    [InlineData(false, 3)]
    [InlineData(true, 6)]
    public void AttackerCanStationAfterCombat(bool vigilant, int expectedCharge)
    {
        var player = Solo(withCaptain: true);
        var crew = Add(player, Crew with { HasVigilance = vigilant }, entered: -1);
        var ship = Add(player, HighTierShip);
        player.StartOwnTurn();

        AssertAttacks(player);
        Assert.False(crew.Tapped);
        GoldfishStation.Play(player, beforeCombat: false);

        Assert.Equal(expectedCharge, ship.Charge);
        Assert.True(crew.Tapped);
    }

    /// <summary>Limits the extra station tap per turn and allows it again on the next turn.</summary>
    [Fact]
    public void StationsOnlyTwicePerTurnAndCanRepeatNextTurn()
    {
        var game = new TableGame(TableTestDecks.Create(Captain), 7, 0, [2, 0, 3, 1]);
        GoldfishPlayer.Permanent? ship = null;
        game.Run(default, seat =>
        {
            if (game.Turn == 1)
            {
                seat.Player.Resolve(0);
                Add(seat.Player, Captain);
                Add(seat.Player, Crew);
                ship = Add(seat.Player, Ship() with { Station = new StationProfile([20], 20) });
                GoldfishStation.Play(seat.Player, beforeCombat: false);
                Assert.Equal(6, ship.Charge);
            }
            else if (game.Turn == 5)
            {
                GoldfishStation.Play(seat.Player, beforeCombat: false);
            }
        });
        Assert.NotNull(ship);
        Assert.Equal(12, ship.Charge);
    }

    /// <summary>Prevents the Captain arriving late from treating the second tap as the first.</summary>
    [Fact]
    public void CaptainArrivingAfterFirstTapDoesNotUntapSecondTap()
    {
        var player = Player(Captain);
        var crew = Add(player, Crew);
        player.StartOwnTurn();

        player.Tap(crew);
        Assert.True(crew.Tapped);
        crew.Tapped = false;
        player.Resolve(1);
        player.Tap(crew);
        Assert.True(crew.Tapped);
    }

    /// <summary>Keeps an opponent-turn tap from consuming the creature's next own-turn first tap.</summary>
    [Fact]
    public void OpponentTurnTapDoesNotUseNextOwnTurnFirstTap()
    {
        var player = Solo(withCaptain: true);
        var crew = Add(player, Crew);
        player.StartOwnTurn();
        player.EndTurnState();

        player.Tap(crew);
        Assert.True(crew.Tapped);

        // Keep the driver turn fixed so an incorrectly recorded off-turn tap cannot expire.
        player.StartOwnTurn();
        player.Tap(crew);
        Assert.False(crew.Tapped);
    }

    /// <summary>Untaps a creature mana source once and leaves a noncreature mana source tapped.</summary>
    [Fact]
    public void CreatureManaSourceUntapsOnceButNoncreatureDoesNot()
    {
        var player = Solo(withCaptain: true);
        var creature = Add(player, Crew with { PermanentMana = new Mana(ManaColor.Green, 1) }, entered: -1);
        player.StartOwnTurn();
        Cost cost = new() { Symbols = [new Symbol(ManaColor.Green)] };

        Assert.False(player.Mana.Pay(cost with { Generic = 1 }, spend: false));
        Assert.True(player.Mana.Pay(cost));
        Assert.False(creature.Tapped);
        Assert.True(player.Mana.Pay(cost));
        Assert.True(creature.Tapped);

        var rock = Add(player, Spell("Rock", 0) with { PermanentMana = new Mana(ManaColor.Green, 1) });
        Assert.True(player.Mana.Pay(cost));
        Assert.True(rock.Tapped);
        Assert.False(player.Mana.Pay(cost));
    }

    /// <summary>Preserves the table attacker's readiness to block after combat.</summary>
    [Fact]
    public void TableAttackerRemainsUntappedAndBlocks()
    {
        var game = new TableGame(TableTestDecks.Create(Captain), 7, 0, [2, 0, 3, 1]);
        var defender = game.Seats[2];
        GoldfishPlayer.Permanent? crew = null;
        game.Run(default, seat =>
        {
            if (game.Turn == 1)
            {
                defender.Player.Resolve(0, entersTapped: true);
                crew = Add(defender.Player, Crew, entered: -1);

                double opposingLife = game.Seats.Where(other => other != defender).Sum(other => other.Life);
                GoldfishCombat.Attack(defender.Player);
                Assert.Equal(opposingLife - 3, game.Seats.Where(other => other != defender).Sum(other => other.Life));
                Assert.False(crew.Tapped);
            }
            else if (game.Turn == 2)
            {
                var attacker = Add(seat.Player, TableTestDecks.Creature("Attacker", 4), entered: -1);
                defender.Life = 3;
                double life = defender.Life;
                Assert.Same(defender, game.OpponentWithHighestThreat(seat));
                TableCombat.Attack(game, seat, [attacker]);
                Assert.Equal(life, defender.Life);
                Assert.True(crew!.Removed);
            }
        });
    }

    /// <summary>Lets a summoning-sick creature station twice without declaring it as an attacker.</summary>
    [Fact]
    public void SummoningSickCreatureStationsTwiceButCannotAttack()
    {
        var player = Solo(withCaptain: true);
        player.StartOwnTurn();
        var crew = Add(player, Crew, entered: player.Driver.Turn);
        var ship = Add(player, HighTierShip);

        double life = RivalLife(player);
        GoldfishCombat.Attack(player);
        Assert.Equal(life, RivalLife(player));
        GoldfishStation.Play(player, beforeCombat: false);
        Assert.Equal(6, ship.Charge);
        Assert.True(crew.Tapped);
    }

    /// <summary>Checks whether the first-tap effect allows one or two paid activations.</summary>
    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 2)]
    public void TapActivationRunsOnceOrTwice(bool withCaptain, int activations)
    {
        var card = Crew with
        {
            Effects = [new Effect(EffectKind.Draw, Trigger.Resolution, 1)
                { ActivationCost = new Cost(), ActivationTaps = true }],
        };
        var player = Player(withCaptain ? Captain : Blank, card);
        if (withCaptain)
        {
            Add(player, Captain);
        }

        player.Open();
        var creature = Add(player, card, entered: -1);
        player.StartOwnTurn();
        int hand = player.Hand.Count;
        player.Policy.Activate();

        Assert.Equal(hand + activations, player.Hand.Count);
        Assert.True(creature.Tapped);
    }

    /// <summary>Recognizes free commander-dependent spells and excludes unrelated free-cast wording.</summary>
    [Fact]
    public void ProfilesFreeCommanderSpellsAndRejectsOtherFreeCastingText()
    {
        var deck = Profile(
            Card("Flawless Maneuver", "Instant", $"{FreeText}\n{ManeuverText}", "{2}{W}", 3),
            Card("Fierce Guardianship", "Instant", $"{FreeText}\n{GuardianshipText}", "{2}{U}", 3),
            Card("Similar", "Instant", FreeText.Replace("this spell", "that card")));
        var maneuver = Assert.Single(deck.Library, card => card.Name == "Flawless Maneuver");
        Assert.True(maneuver.FreeWithCommander);
        Assert.Equal(2, maneuver.Lines.Count);
        Assert.All(maneuver.Lines, line => Assert.Equal(GoldfishLineStatus.Read, line.Status));
        Assert.True(Assert.Single(deck.Library, card => card.Name == "Fierce Guardianship").FreeWithCommander);
        Assert.False(Assert.Single(deck.Library, card => card.Name == "Similar").FreeWithCommander);
    }

    /// <summary>Allows Flawless Maneuver's alternative cost only with a commander in play.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FlawlessManeuverProtectsWithoutManaOnlyWithCommander(bool withCommander)
    {
        var player = SoloGame(Deck([Captain], [Maneuver])).Player!;
        player.Hand.Add(1);
        if (withCommander)
        {
            player.Resolve(0);
        }

        Assert.Equal(0, player.Mana.Available);
        Assert.Equal(withCommander, player.Protect(Answer.Counterspell | Answer.Destroy));
        Assert.Equal(!withCommander, player.Hand.Contains(1));
    }

    /// <summary>Restores the printed spell cost when the commander leaves.</summary>
    [Fact]
    public void CommanderRemovalRestoresPrintedCost()
    {
        var player = SoloGame(Deck([Captain], [Maneuver])).Player!;
        player.Resolve(0);
        Assert.Equal(0, GoldfishPlayer.ManaNeeded(player.CostToPay(1, out int tax), tax));

        player.Remove(Assert.Single(player.Board));
        Assert.Equal(Maneuver.CastingCost, player.CostToPay(1, out tax, out bool discounted));
        Assert.False(discounted);
        Assert.Equal(0, tax);
    }

    /// <summary>Includes applicable commander tax even when a commander spell has a free cost.</summary>
    [Fact]
    public void FreeCommanderStillPaysCommanderTax()
    {
        var freeCommander = Captain with { FreeWithCommander = true, CastingCost = new Cost { Generic = 3 } };
        var player = SoloGame(Deck([freeCommander, Captain with { Name = "Partner" }], [])).Player!;
        player.Resolve(1);
        Assert.True(player.Cast(0, free: true));
        player.Remove(Assert.Single(player.Board, permanent => permanent.Id == 0));

        Cost cost = player.CostToPay(0, out int tax, out bool discounted);
        Assert.True(discounted);
        Assert.Equal(2, tax);
        Assert.Equal(2, GoldfishPlayer.ManaNeeded(cost, tax));
    }

    /// <summary>Uses the same free casting cost in deck-health affordability probes.</summary>
    [Theory]
    [InlineData(false, 0, 1, 0)]
    [InlineData(false, 3, 0, 1)]
    [InlineData(true, 0, 0, 0)]
    [InlineData(true, 3, 0, 0)]
    public void HealthProbesUseTheFreeCost(bool withCommander, int mana, double low, double wrongColors)
    {
        var decks = TableTestDecks.Create();
        // Held answers are never probed, so use the same free spell without its protection.
        var deck = decks[2] = Deck([Captain], [Maneuver with { Answers = Answer.None }]);
        var recorder = new GoldfishHealthRecorder(deck);
        var game = new TableGame(decks, 7, 0, [2, 0, 3, 1]);
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            var player = seat.Player;
            player.Hand.Clear();
            player.Hand.Add(1);
            if (withCommander)
            {
                player.Resolve(0);
            }

            player.Mana.Float(new Mana(ManaColor.Colorless, mana));
            recorder.AfterFirstLand(player);
            recorder.AfterDiscard(player);
        });
        Assert.Equal(low, recorder.Report().Turns[0].LowManaShare);
        Assert.Equal(wrongColors, recorder.Report().Turns[0].ColorStuckShare);
    }

    /// <summary>Uses the commander-dependent alternative cost when countering at the table.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TableCounterspellUsesCommanderAlternativeCost(bool withCommander)
    {
        var decks = TableTestDecks.Create();
        decks[2] = Deck([Spell("Threat", 5) with { Types = CardType.Sorcery }], []);
        var guardianship = Assert.Single(Profile(
            Card("Fierce Guardianship", "Instant", $"{FreeText}\n{GuardianshipText}", "{2}{U}", 3))
            .Library, card => card.Name == "Fierce Guardianship");
        decks[0] = Deck([Captain], [guardianship]);
        var game = new TableGame(decks, 7, 0, [2, 0, 3, 1]);
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            Add(seat.Player, TableTestDecks.Creature("Previous threat", 7));
            var answerer = game.Seats[0];
            answerer.Player.Hand.Clear();
            answerer.Player.Hand.Add(1);
            if (withCommander)
            {
                answerer.Player.Resolve(0);
            }

            Assert.Equal(0, answerer.Player.Mana.Available);
            Assert.Equal(!withCommander, seat.Player.Cast(0));
            Assert.Equal(withCommander ? 1 : 0, answerer.CounterspellsUsed);
        });
    }

    /// <summary>Lets Swan Song counter a sorcery and grants the spell's controller a Bird.</summary>
    [Fact]
    public void Cast_SwanSongCountersSorcery_GrantsItsCasterABird()
    {
        var decks = TableTestDecks.Create();
        decks[2] = Deck([Spell("Threat", 5) with { Types = CardType.Sorcery }], []);
        var swanSong = Assert.Single(Profile(Card("Swan Song", "Instant",
            "Counter target enchantment, instant, or sorcery spell. Its controller creates a 2/2 blue Bird creature token with flying.",
            "{U}", 1)).Library, card => card.Name == "Swan Song");
        decks[0] = Deck([Captain], [swanSong]);
        var game = new TableGame(decks, 7, 0, [2, 0, 3, 1]);
        game.Run(default, caster =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            Add(caster.Player, TableTestDecks.Creature("Previous threat", 7));
            GoldfishPlayer defender = game.Seats[0].Player;
            defender.Hand.Clear();
            defender.Hand.Add(1);
            defender.Mana.Float(new Mana(ManaColor.Blue, 1));

            Assert.False(caster.Player.Cast(0));
            var bird = Assert.Single(caster.Player.Board, piece => piece.Card.CreatureSubtypes.Contains("Bird"));
            Assert.Equal(2, bird.Power);
            Assert.Equal(2, bird.BaseToughness);
            Assert.True(bird.Card.HasFlying);
            Assert.Equal(ManaColor.Blue, bird.Card.CreatureColors);
        });
        Assert.True(swanSong.ReadingStatus == GoldfishCardStatus.Full,
            string.Join(" | ", swanSong.Lines.Select(line => $"{line.Status}: {line.Text}")));
    }

    /// <summary>Requires a blue nontoken creature to cast Flare of Denial without mana.</summary>
    [Theory]
    [InlineData(false, true, true)]
    [InlineData(true, true, false)]
    [InlineData(false, false, false)]
    public void Cast_FlareOfDenialWithNoMana_RequiresNontokenBlueCreature(bool token, bool blue, bool counters)
    {
        var decks = TableTestDecks.Create();
        decks[2] = Deck([Spell("Threat", 5) with { Types = CardType.Sorcery }], []);
        var flare = Assert.Single(Profile(Card("Flare of Denial", "Instant",
            "You may sacrifice a nontoken blue creature rather than pay this spell's mana cost.\nCounter target spell.",
            "{1}{U}{U}", 3)).Library, card => card.Name == "Flare of Denial");
        decks[0] = Deck([Captain], [flare]);
        var game = new TableGame(decks, 7, 0, [2, 0, 3, 1]);
        game.Run(default, caster =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            Add(caster.Player, TableTestDecks.Creature("Previous threat", 7));
            GoldfishPlayer defender = game.Seats[0].Player;
            defender.Hand.Clear();
            defender.Hand.Add(1);
            GoldfishCard card = TableTestDecks.Creature("Sacrifice candidate", 2) with
            {
                CreatureColors = blue ? ManaColor.Blue : ManaColor.White,
            };
            var creature = new GoldfishPlayer.Permanent(card, token ? -1 : 2, game.Turn, false, true, 2);
            defender.Board.Add(creature);

            Assert.Equal(!counters, caster.Player.Cast(0));
            Assert.Equal(!counters, defender.Board.Contains(creature));
        });
        Assert.True(flare.ReadingStatus == GoldfishCardStatus.Full,
            string.Join(" | ", flare.Lines.Select(line => $"{line.Status}: {line.Text}")));
    }

    /// <summary>Recognizes Dovin's Veto's protection from being countered.</summary>
    [Fact]
    public void Profile_DovinsVeto_ReadsItsUncounterableText()
    {
        var veto = Assert.Single(Profile(Card("Dovin's Veto", "Instant",
            "This spell can't be countered.\nCounter target noncreature spell.", "{W}{U}", 2)).Library, card => card.Name == "Dovin's Veto");
        Assert.True(TableCounterspell.CannotBeCountered(veto));
        Assert.True(veto.ReadingStatus == GoldfishCardStatus.Full,
            string.Join(" | ", veto.Lines.Select(line => $"{line.Status}: {line.Text}")));
    }

    /// <summary>Keeps mana for a paid counterspell alongside a free solo answer.</summary>
    [Fact]
    public void SoloKeepsManaForPaidCounterspellAlongsideFreeAnswer()
    {
        var paid = PaidCounterspell;
        var threat = TableAnswerTestDecks.Body("Six-drop", 6, 6);
        var island = TableAnswerTestDecks.Island;
        var deck = Deck([Captain], [paid, Maneuver, threat, .. Enumerable.Repeat(island, 6)]);
        var profile = PodProfile.ForBracket(4);
        // Start with rivals close enough to their win window that the solo policy holds answers.
        var player = new GoldfishGame(deck, profile, 1, 0, null, rivalDelay: 2 - profile.WinTurns.Mode).Player!;
        player.Resolve(0);
        for (int id = 4; id < 10; id++)
        {
            player.EnterLand(id, forceTapped: false);
        }

        player.StartOwnTurn();
        player.Hand.AddRange([1, 2, 3]);
        Assert.True(player.Driver.ShouldHoldAnswers);
        Assert.True(player.Mana.Pay(threat.CastingCost, spend: false));
        player.Policy.CastNext();
        Assert.Contains(3, player.Hand);
        Assert.True(player.Protect(Answer.Counterspell));
        Assert.DoesNotContain(1, player.Hand);
    }

    /// <summary>Keeps mana for a paid table counterspell alongside a free counterspell.</summary>
    [Fact]
    public void TableKeepsManaForPaidCounterspellAlongsideFreeCounterspell()
    {
        var decks = TableTestDecks.Create();
        var paid = PaidCounterspell;
        var island = TableAnswerTestDecks.Island;
        decks[0] = Deck([Captain], [paid, Guardianship, island, island]);
        var seat = new TableGame(decks, 7, 0).Seats[0];
        seat.OwnTurns = 4;
        var player = seat.Player;
        player.Resolve(0);
        player.EnterLand(3, forceTapped: false);
        player.EnterLand(4, forceTapped: false);
        player.Hand.AddRange([1, 2]);

        Assert.Equal(paid.CastingCost, player.Policy.TableReserve());
    }

    /// <summary>Prefers a free protection answer over an earlier paid answer.</summary>
    [Fact]
    public void ProtectUsesFreeAnswerBeforeAlphabeticallyEarlierPaidAnswer()
    {
        // Supply the answer flag because the profiler does not yet recognize the real spell as a counterspell.
        var free = Guardianship with { Answers = Answer.Counterspell };
        var player = SoloGame(Deck([Captain], [PaidCounterspell, free])).Player!;
        player.Resolve(0);
        player.Hand.AddRange([1, 2]);
        player.Mana.Float(new Mana(ManaColor.Blue, 2));

        Assert.True(player.Protect(Answer.Counterspell));
        Assert.Equal(new[] { 1 }, player.Hand);
        Assert.Equal(2, player.Mana.Available);
    }

    /// <summary>Uses a paid counterspell ahead of free removal that requires a roll.</summary>
    [Fact]
    public void ProtectUsesPaidCounterspellBeforeFreeRemovalThatNeedsARoll()
    {
        var free = TableAnswerTestDecks.Interaction("Destroy target creature.") with
        {
            Name = "A Free Removal",
            FreeWithCommander = true,
        };
        var deck = Deck([Captain], [PaidCounterspell, free]);
        for (int seed = 1; seed <= 20; seed++)
        {
            var player = SoloGame(deck, seed).Player!;
            player.Resolve(0);
            player.Hand.AddRange([1, 2]);
            player.Mana.Float(new Mana(ManaColor.Blue, 2));

            Assert.True(player.Protect(Answer.Counterspell, stopWin: true), $"Seed {seed}");
            Assert.Equal(new[] { 2 }, player.Hand);
            Assert.Equal(0, player.Mana.Available);
        }
    }

    /// <summary>Checks free removal's chance before spending mana on the earlier removal.</summary>
    [Fact]
    public void ProtectRollsForFreeRemovalBeforeEarlierPaidRemoval()
    {
        var paid = TableAnswerTestDecks.Interaction("Destroy target creature.") with { Name = "A Paid Removal" };
        var free = paid with { Name = "Free Removal", FreeWithCommander = true };
        var deck = Deck([Captain], [paid, free]);
        int successes = 0;
        for (int seed = 1; seed <= 20; seed++)
        {
            var player = SoloGame(deck, seed).Player!;
            player.Resolve(0);
            player.Hand.AddRange([1, 2]);
            player.Mana.Float(new Mana(ManaColor.Blue, 1));

            if (player.Protect(Answer.Counterspell, stopWin: true))
            {
                Assert.Equal(new[] { 1 }, player.Hand);
                successes++;
            }
            else
            {
                Assert.Equal(new[] { 1, 2 }, player.Hand);
            }

            Assert.Equal(1, player.Mana.Available);
        }

        Assert.InRange(successes, 1, 19);
    }

    /// <summary>Preserves policy ordering when all eligible protection answers cost mana.</summary>
    [Fact]
    public void ProtectKeepsPolicyOrderWithOnlyPaidAnswers()
    {
        var paid = TableAnswerTestDecks.Interaction("Destroy target creature.") with { Name = "A Paid Removal" };
        var deck = Deck([Captain], [paid, PaidCounterspell]);
        int successes = 0;
        for (int seed = 1; seed <= 20; seed++)
        {
            var player = SoloGame(deck, seed).Player!;
            player.Resolve(0);
            player.Hand.AddRange([1, 2]);
            player.Mana.Float(new Mana(ManaColor.Blue, 2));

            if (player.Protect(Answer.Counterspell, stopWin: true))
            {
                Assert.Equal(new[] { 2 }, player.Hand);
                successes++;
            }
            else
            {
                Assert.Equal(new[] { 1, 2 }, player.Hand);
            }
        }

        Assert.InRange(successes, 1, 19);
    }

    /// <summary>Answers at the table with a free counterspell before using the earlier paid spell.</summary>
    [Fact]
    public void TableUsesFreeCounterspellBeforeEarlierPaidCounterspell()
    {
        var decks = TableTestDecks.Create();
        decks[2] = Deck([Spell("Threat", 5) with { Types = CardType.Sorcery }], []);
        decks[0] = Deck([Captain], [PaidCounterspell, Guardianship]);
        var game = new TableGame(decks, 7, 0, [2, 0, 3, 1]);
        bool checkedCast = false;
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            Add(seat.Player, TableTestDecks.Creature("Previous threat", 7));
            var answerer = game.Seats[0];
            var player = answerer.Player;
            player.Hand.Clear();
            player.Hand.AddRange([1, 2]);
            player.Resolve(0);
            player.Mana.Float(new Mana(ManaColor.Blue, 2));

            Assert.False(seat.Player.Cast(0));
            Assert.Equal(1, answerer.CounterspellsUsed);
            Assert.Equal(new[] { 1 }, player.Hand);
            Assert.Equal(2, player.Mana.Available);
            checkedCast = true;
        });

        Assert.True(checkedCast);
    }

    /// <summary>Answers at the table with free instant removal before the earlier paid removal.</summary>
    [Fact]
    public void TableUsesFreeInstantRemovalBeforeEarlierPaidRemoval()
    {
        // Give a recognized removal spell the free flag because the profiler does not yet read the real spell as removal.
        var removal = TableAnswerTestDecks.Interaction("Destroy target creature.");
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Captain], [removal, removal with { Name = "Free removal", FreeWithCommander = true }]);
        var game = new TableGame(decks, 7, 0);
        var answerer = game.Seats[0];
        var owner = game.Seats[1];
        var target = Add(owner.Player, Crew);
        var player = answerer.Player;
        player.Resolve(0);
        player.Hand.AddRange([1, 2]);
        player.Mana.Float(new Mana(ManaColor.Blue, 1));

        Assert.True(TableGame.TryInstantRemoval(answerer, owner, target));
        Assert.True(target.Removed);
        Assert.Equal(new[] { 1 }, player.Hand);
        Assert.Equal(1, player.Mana.Available);
    }

    /// <summary>Holds the unread free mode while permitting the corresponding paid cast.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LeftoversHoldUnreadFreeSpellAndCastItsPaidVersion(bool withCommander)
    {
        var captain = withCommander ? Captain : Captain with { CastingCost = new Cost { Generic = 8 }, ManaValue = 8 };
        var unread = Assert.Single(Profile(
            Card("Unread instant", "Instant", $"{FreeText}\n{GuardianshipText}", "{2}{U}", 3))
            .Library, card => card.Name == "Unread instant") with
        { Answers = Answer.None, IsModelled = false };
        var deck = Deck([captain], [unread, unread with { FreeWithCommander = false }]);
        var normal = Play(leftovers: false);
        var health = Play(leftovers: true);
        Assert.Contains(1, normal.Hand);
        Assert.Contains(2, normal.Hand);
        Assert.Contains(1, health.Hand);
        Assert.DoesNotContain(2, health.Hand);

        // Run the same leftovers policy with the supplied mana setting.
        GoldfishPlayer Play(bool leftovers)
        {
            var script = new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true };
            var player = new GoldfishGame(deck, null, 1, 0, null, script, playLeftovers: leftovers).Player!;
            player.Open();
            if (withCommander)
            {
                player.Resolve(0);
            }

            PlayWithTemporaryLands(player, ManaColor.Blue, 3);
            Assert.Equal(withCommander, player.CommanderInPlay[0]);
            return player;
        }
    }

    /// <summary>Keeps the creature available for another convoke tap after its first tap untaps it.</summary>
    [Fact]
    public void FirstConvokeTapLeavesCreatureAvailableToConvokeAgain()
    {
        var cost = new Cost { Symbols = [new Symbol(ManaColor.Blue)] };
        var spell = TableAnswerTestDecks.Body("Convoke creature", 1, 1) with { CastingCost = cost, HasConvoke = true };
        var player = SoloGame(Deck([Captain], [spell])).Player!;
        player.Resolve(0);
        player.StartOwnTurn();
        var crew = Add(player, Crew with { CreatureColors = ManaColor.Blue }, entered: player.Driver.Turn);
        player.Hand.Add(1);

        Assert.Equal(GoldfishCastResult.Progress, player.Policy.CastNext());
        Assert.Contains(player.Board, permanent => permanent.Card == spell);
        Assert.False(crew.Tapped);
        Assert.True(player.Mana.Pay(cost, convoke: true));
        Assert.True(crew.Tapped);
    }

    /// <summary>Applies the first-tap untap rule to the creature paying an activation cost.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CreatureTapActivationUsesFirstTapRule(bool withCaptain)
    {
        var source = Crew with
        {
            Effects = [new Effect(EffectKind.ChargedSpacecraftSearch, Trigger.Activation, 1)
                { ActivationSubtype = "Pilot", ActivationCreatures = 1 }],
        };
        var ship = Ship();
        var player = SoloGame(Deck([source], [Captain, .. Enumerable.Repeat(Blank, 6), ship])).Player!;
        player.Open();
        Add(player, source);
        if (withCaptain)
        {
            Add(player, Captain);
        }

        player.StartOwnTurn();
        var crew = Add(player, Crew with { CreatureSubtypes = ["Pilot"] });

        player.Policy.ActivateCreatureTaps();

        Assert.Contains(player.Board, permanent => permanent.Card == ship && permanent.Charge == 1);
        Assert.Equal(!withCaptain, crew.Tapped);
    }

    /// <summary>Allows a station tap on a reserved mana source only if the tap is free.</summary>
    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 3)]
    public void OnlyFreeStationTapCanUseReservedManaSource(bool withCaptain, int expectedCharge)
    {
        var decks = TableTestDecks.Create();
        var manaCrew = Crew with { PermanentMana = new Mana(ManaColor.Blue, 2) };
        var paid = PaidCounterspell;
        decks[0] = Deck([Captain], [paid, manaCrew]);
        var seat = new TableGame(decks, 7, 0).Seats[0];
        seat.OwnTurns = 4;
        var player = seat.Player;
        if (withCaptain)
        {
            player.Resolve(0);
        }

        var crew = Add(player, manaCrew, entered: -1);
        var ship = Add(player, HighTierShip);
        player.StartOwnTurn();
        player.Hand.Add(1);

        Assert.Equal(paid.CastingCost, player.Policy.TableReserve());
        Assert.False(player.Policy.CanTapWithReserve([crew.Id]));
        GoldfishStation.Play(player, beforeCombat: false);

        Assert.Equal(expectedCharge, ship.Charge);
        Assert.False(crew.Tapped);
        Assert.Equal(paid.CastingCost, player.Policy.TableReserve());
    }

    /// <summary>Preserves a lethal attacker by declining an activation whose tap would consume it.</summary>
    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public void LethalAttackerActivatesOnlyWhenItsTapIsFree(bool withCaptain, int expectedLifeGain)
    {
        var card = Crew with
        {
            Effects = [new Effect(EffectKind.LifeGain, Trigger.Resolution, 1)
                { ActivationCost = new Cost(), ActivationTaps = true }],
        };
        var game = SoloGame(Deck([Captain], [card]));
        var player = game.Player!;
        if (withCaptain)
        {
            player.Resolve(0);
        }

        var attacker = Add(player, card, entered: -1);
        game.Rivals[0].Life = attacker.Power;
        player.StartOwnTurn();
        Assert.True(player.Driver.WouldAttackForLethal(attacker, attacker.Power));
        double life = game.Life;

        player.Policy.Activate();

        Assert.Equal(life + expectedLifeGain, game.Life);
        Assert.False(attacker.Tapped);
    }

    [Fact]
    public void Activate_DefenderWithLethalPower_TapsInsteadOfHoldingForCombat()
    {
        var card = Crew with
        {
            HasDefender = true,
            Effects = [new Effect(EffectKind.LifeGain, Trigger.Resolution, 1)
                { ActivationCost = new Cost(), ActivationTaps = true }],
        };
        var game = SoloGame(Deck([Captain], [card]));
        var player = game.Player!;
        var defender = Add(player, card, entered: -1);
        game.Rivals[0].Life = defender.Power;
        player.StartOwnTurn();
        double life = game.Life;
        player.Policy.Activate();
        Assert.Equal(life + 1, game.Life);
        Assert.True(defender.Tapped);
    }

    [Fact]
    public void PickEvasionTarget_OnlyDefenderReady_PreservesEvasionAndAllowsConvoke()
    {
        var defender = Crew with { HasDefender = true };
        var player = SoloGame(Deck([Captain], [defender])).Player!;
        player.StartOwnTurn();
        var body = Add(player, defender, entered: -1);
        var source = new GoldfishPlayer.Permanent(Captain, 0, 0, false, false, 1);
        Assert.Null(player.PickEvasionTarget(source));
        Assert.True(player.Mana.Pay(new Cost { Generic = 1 }, convoke: true));
        Assert.True(body.Tapped);
    }

    private static GoldfishCard PaidCounterspell { get; } =
        TableAnswerTestDecks.Interaction("Counter target spell.", cost: "{U}{U}") with { Name = "Counterspell" };

    private static GoldfishCard Guardianship { get; } = Assert.Single(Profile(
        Card("Fierce Guardianship", "Instant", $"{FreeText}\n{GuardianshipText}", "{2}{U}", 3))
        .Library, card => card.Name == "Fierce Guardianship");

    /// <summary>Runs the fixture turn with the requested temporary lands.</summary>
    internal static void PlayWithTemporaryLands(GoldfishPlayer player, ManaColor color, int count)
    {
        // Sources survive the draw step, but each scripted turn has its own mana budget.
        var land = Land with { Name = "Test land", LandMana = new Mana(color, 1), LandTypes = color };
        for (int i = 0; i < count; i++)
        {
            player.Board.Add(new GoldfishPlayer.Permanent(land, -1, 0, land: true, tapped: false, power: 0));
        }

        player.PlayOwnTurn();
        player.Board.RemoveAll(permanent => ReferenceEquals(permanent.Card, land));
    }

    internal static GoldfishCard Captain => TableTestDecks.Creature("Captain", 0) with { UntapsFirstTap = true };
    private static GoldfishCard Crew => TableTestDecks.Creature("Crew", 3);
    private static GoldfishCard HighTierShip => Ship() with { Station = new StationProfile([7], 7) };
    private static GoldfishCard Maneuver { get; } = Assert.Single(Profile(
        Card("Flawless Maneuver", "Instant", $"{FreeText}\n{ManeuverText}", "{2}{W}", 3))
        .Library, card => card.Name == "Flawless Maneuver");

    /// <summary>Creates a solo game for the card-rule fixture deck.</summary>
    private static GoldfishGame SoloGame(GoldfishDeck deck, int seed = 1) =>
        new(deck, null, seed, 0, null, new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true, CombatRoll = () => 1 });

    /// <summary>Builds a solo player and game state for the selected card interaction.</summary>
    private static GoldfishPlayer Solo(bool withCaptain)
    {
        var player = SoloGame(Deck([Blank], [withCaptain ? Captain : Blank])).Player!;
        if (withCaptain)
        {
            Add(player, Captain);
        }

        return player;
    }

    /// <summary>Reads the current life total of the scripted rival.</summary>
    internal static double RivalLife(GoldfishPlayer player) => ((GoldfishGame)player.Driver).Rivals.Sum(rival => rival.Life);

    /// <summary>Checks which creatures attacked in the completed combat.</summary>
    private static void AssertAttacks(GoldfishPlayer player)
    {
        double life = RivalLife(player);
        GoldfishCombat.Attack(player);
        Assert.Equal(life - 3, RivalLife(player));
    }
}
