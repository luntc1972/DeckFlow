using System.Text.Json.Nodes;
using DeckFlow.Core.Goldfish;
using Xunit;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Goldfish.GoldfishStatistics;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Exercises deck-health observation and matched wipe-recovery measurement.</summary>
public sealed class GoldfishHealthTests
{
    private static GoldfishScript Script => new()
    {
        KeepDeckOrder = true,
        KeepOpeningHand = true,
        PlayerSeat = 0,
        RivalWinTurn = PodRules.TurnLimit + 1,
        RivalRoll = _ => 0,
        RivalAnswers = [[], [], []],
        CombatRoll = () => .99,
    };

    /// <summary>Preserves the established report with active readings and a specified opponent lineup.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData(3)]
    public void HealthPreservesReportWithReadingsAndNamedLineup(int? delay)
    {
        var draw = new Effect(EffectKind.Draw, Trigger.Resolution, 1);
        var deck = Deck([Blank], [Land, Land, Land, Gain]);
        var readDeck = Deck([Blank], [Land, Land, Land, Gain with { Effects = [draw] }]);
        var reading = new GoldfishReading(Gain.Name, "Draw a card.", GoldfishReadingOutcome.Effects, [draw]);
        var application = new GoldfishReadingApplication(readDeck, [reading], []);
        var options = new GoldfishOptions
        {
            Games = 100,
            Seed = 7,
            Brackets = [3],
            Pod = [PodArchetype.Combo, PodArchetype.Aggro, PodArchetype.Combo],
            RivalDelay = delay,
        };

        var baseline = JsonNode.Parse(Snapshot(GoldfishSimulator.RunWithReadings(deck, application, options)))!.AsObject();
        var report = GoldfishSimulator.RunWithReadings(deck, application, options with { Health = true });
        var measured = JsonNode.Parse(Snapshot(report))!.AsObject();

        var health = Assert.IsType<GoldfishHealth>(report.Health);
        Assert.Equal(100, health.Games);
        Assert.Collection(health.Wipes, solo => Assert.Null(solo.Bracket), bracket => Assert.Equal(3, bracket.Bracket));
        Assert.False(baseline.ContainsKey(nameof(GoldfishReport.Health)));
        Assert.True(measured.Remove(nameof(GoldfishReport.Health)));
        Assert.Equal(baseline.ToJsonString(), measured.ToJsonString());
    }

    /// <summary>Confirms health measurement leaves the outcome and final game state unchanged.</summary>
    [Fact]
    public void RecorderDoesNotChangeOutcomeOrFinalState()
    {
        var killer = Spell("Drain", 3) with { Effects = [new Effect(EffectKind.OpponentLifeLoss, Trigger.Resolution, 40)] };
        var deck = Deck([Blank], [Land, Land, Land, killer]);
        var recorder = new GoldfishHealthRecorder(deck);
        var plain = new GoldfishGame(deck, null, 1, 0, null, Script);
        var recorded = new GoldfishGame(deck, null, 1, 0, null, Script, health: recorder);
        plain.Play();
        recorded.Play();

        Assert.Equal(Outcome.Drain, recorded.Result);
        Assert.Equal(3, recorded.Turn);
        Assert.Equal((plain.Result, plain.Turn, plain.Life), (recorded.Result, recorded.Turn, recorded.Life));
        Assert.Equal(plain.Player!.Hand.ToArray(), recorded.Player!.Hand.ToArray());
        Assert.Equal(plain.Player!.Board.Select(p => (p.Id, p.Tapped)), recorded.Player!.Board.Select(p => (p.Id, p.Tapped)));
    }

    /// <summary>Measures mana after the first land and landfall, and counts unspent untapped sources.</summary>
    [Fact]
    public void ManaUsesFirstLandAndLandfallAndUnspentUsesUntappedSources()
    {
        var oneDrop = Spell("One", 1);
        Assert.Equal(1d, Measure(Deck([Blank], [oneDrop])).Turns[0].LowManaShare);

        var fiveDrop = Spell("Five", 5);
        var fourLands = Measure(Deck([Blank], [Land, Land, Land, Land, fiveDrop]));
        Assert.Equal(4d, fourLands.Turns[3].MeanUnspentMana);
        Assert.Equal(0d, fourLands.Turns[3].LowManaShare);

        var engine = Spell("Landfall", 0) with
        {
            IsPermanent = true,
            Effects = [new Effect(EffectKind.Treasure, Trigger.Landfall, 1)],
        };
        var landfall = Measure(Deck([engine], [Land, Land, Spell("Three", 3)]));
        Assert.Equal(1d, landfall.Turns[0].LowManaShare);
        Assert.Equal(0d, landfall.Turns[1].LowManaShare);
        Assert.Equal(0d, landfall.Turns[1].MeanUnspentMana);
    }

    /// <summary>Separates color shortfalls from mana amount, life, and convoke requirements.</summary>
    [Fact]
    public void ColorProbesDistinguishColorAmountLifeAndConvoke()
    {
        var blue = Blue("Blue", 0);
        var color = Measure(Deck([Blank], [Land, blue]));
        Assert.Equal(1d, color.Turns[0].ColorStuckShare);
        Assert.Equal(1d, color.ColorStuckOnlyShare);
        Assert.Equal(0d, color.LowManaShare);
        Assert.Equal(new GoldfishNamedShare("Blue", 1), Assert.Single(color.ColorStuckCards));

        var amount = Measure(Deck([Blank], [Land, Blue("Too expensive", 1)]));
        Assert.Equal(1d, amount.Turns[0].LowManaShare);
        Assert.Equal(0d, amount.ColorStuckShare);
        Assert.Equal(1d, amount.RepeatedLowManaShare);

        var life = blue with { CastingCost = blue.CastingCost with { Life = 40 } };
        var lethal = Measure(Deck([Blank], [Land, life]));
        Assert.Equal(0d, lethal.Turns[0].ColorStuckShare);
        Assert.Equal(0d, lethal.Turns[0].LowManaShare);

        var creature = Spell("Convoke source", 0) with
        {
            IsCreature = true,
            IsPermanent = true,
            CreatureColors = ManaColor.Blue,
        };
        var convoked = Measure(Deck([Blank], [Land, creature, Land, Land, Land, Land, Land, Land,
            Blue("Convoke spell", 1) with { HasConvoke = true }]));
        Assert.Equal(0d, convoked.Turns[1].ColorStuckShare);
        Assert.Empty(convoked.ColorStuckCards);
    }

    /// <summary>Excludes modal land faces from flood while counting held answer spells.</summary>
    [Fact]
    public void FloodIgnoresLandFacesButCountsHeldAnswers()
    {
        var modal = Spell("Modal", 8) with { HasLandFace = true, LandMana = Land.LandMana, EntersUntapped = true };
        var answer = Spell("Counter", 1) with { Answers = Answer.Counterspell };
        Assert.Equal(1d, Measure(new GoldfishDeck([Blank], Enumerable.Repeat(Land, 60).ToArray(), [])).Turns[2].FloodedShare);
        Assert.Equal(1d, Measure(new GoldfishDeck([Blank], [modal, .. Enumerable.Repeat(Land, 59)], [])).Turns[2].FloodedShare);
        Assert.Equal(0d, Measure(new GoldfishDeck([Blank], [answer, .. Enumerable.Repeat(Land, 59)], [])).Turns[2].FloodedShare);
    }

    /// <summary>Counts one low-mana turn when three mana cannot pay for the commander.</summary>
    [Fact]
    public void ThreeManaAndAnUnaffordableCommanderCountAsOneLowTurn()
    {
        var commander = WipeCreature with
        {
            ManaValue = 4,
            CastingCost = new Cost { Generic = 4 },
        };
        var deck = Deck([commander], [Land, Land, Land, Blue("Wrong color", 0),
            .. Enumerable.Repeat(Blank, 7), Land]);

        var health = Measure(deck);

        Assert.Equal(1d, health.Turns[3].LowManaShare);
        Assert.Equal(0d, health.Turns[4].LowManaShare);
        Assert.Equal(1d, health.LowManaShare);
        Assert.Equal(0d, health.RepeatedLowManaShare);
        Assert.Equal(1d, health.ColorStuckShare);
        Assert.Equal(0d, health.ColorStuckOnlyShare);
    }

    /// <summary>Includes commander tax after a wipe in the low-mana measurement.</summary>
    [Fact]
    public void WipedCommanderTaxCountsTowardLowMana()
    {
        var commander = WipeCreature with
        {
            ManaValue = 2,
            CastingCost = new Cost { Generic = 2 },
        };
        var deck = Deck([commander], [Land, Land, Land]);
        var recorder = new GoldfishHealthRecorder(deck);
        var probe = new GoldfishWipeProbe(5, forceWipe: true);
        var game = new GoldfishGame(deck, null, 1, 0, null, Script, health: recorder, wipeProbe: probe);

        game.Play();

        Assert.Equal(1, probe.CreaturesDestroyed);
        var health = recorder.Report();
        Assert.Equal(0d, health.Turns[4].LowManaShare);
        Assert.Equal(1d, health.Turns[5].LowManaShare);
    }

    /// <summary>Requires at least three unused mana to classify a turn as flooded.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void LessThanThreeUnusedManaDoesNotFlood(int mana)
    {
        var inertLand = Land with
        {
            Name = "Inert land",
            LandMana = default,
        };
        var source = Land with { LandMana = new Mana(ManaColor.White, mana) };
        var deck = new GoldfishDeck([Blank], [source, .. Enumerable.Repeat(inertLand, 59)], []);
        var health = Measure(deck);

        Assert.Equal((double)mana, health.Turns[3].MeanUnspentMana);
        Assert.Equal(0d, health.FloodedShare);
    }

    /// <summary>Excludes rituals from flood and uses only eligible games in the denominator.</summary>
    [Fact]
    public void FloodingIgnoresRitualsAndUsesEligibleGames()
    {
        var ritual = Spell("Ritual", 100) with { RitualMana = new Mana(ManaColor.White, 1) };
        var deck = new GoldfishDeck([Blank], [ritual, .. Enumerable.Repeat(Land, 59)], []);
        var recorder = new GoldfishHealthRecorder(deck);
        var profile = PodProfile.ForBracket(3);
        var early = Play(deck, recorder, Script with { RivalWinTurn = 3 }, profile);
        var eligible = Play(deck, recorder, Script with { RivalWinTurn = 4 }, profile);

        Assert.Equal(Outcome.RivalWin, early.Result);
        Assert.Equal(Outcome.RivalWin, eligible.Result);
        Assert.Contains(eligible.Player!.Hand, id => eligible.Player!.Card(id) == ritual);
        var health = recorder.Report();
        Assert.Equal(2, health.Games);
        Assert.Equal(1, health.EligibleGames);
        Assert.Equal(1d, health.FloodedShare);
        Assert.Equal(0d, health.RepeatedFloodedShare);
    }

    /// <summary>Measures the start and mean duration of topdecking across games.</summary>
    [Fact]
    public void TopdeckingUsesFirstTurnAndMeanLengthAcrossGames()
    {
        var deck = new GoldfishDeck([Blank], [.. Enumerable.Repeat(Land, 7), .. Enumerable.Repeat(Gain, 53)], []);
        var recorder = new GoldfishHealthRecorder(deck);
        Play(deck, recorder);
        Assert.Equal(6d, recorder.Report().MedianFirstTopdeckTurn);
        Assert.Equal(15d, recorder.Report().MeanTopdeckTurns);
        Play(deck, recorder, Script with { KeepOpeningHand = false });

        var health = recorder.Report();
        Assert.Equal(.5d, health.Turns[4].TopdeckingShare);
        Assert.Equal(1d, health.Turns[5].TopdeckingShare);
        Assert.Equal(5d, health.MedianFirstTopdeckTurn);
        Assert.Equal(16d, health.MeanTopdeckTurns);
    }

    /// <summary>Limits named lists to five and orders tied entries consistently.</summary>
    [Fact]
    public void NamedListsTakeFiveAndOrderTiesOrdinally()
    {
        var names = new[] { "Zulu", "Bravo", "Echo", "Delta", "Alpha", "Charlie" };
        var colorDeck = new GoldfishDeck([Blank],
            [.. names.Select(name => Blue(name, 0)), .. Enumerable.Repeat(Land, 5), Blue("Aardvark", 0),
                .. Enumerable.Repeat(Land, 48)], []);
        var colors = new GoldfishHealthRecorder(colorDeck);
        Play(colorDeck, colors);
        Play(colorDeck, colors, Script with { RivalWinTurn = 4 }, PodProfile.ForBracket(3));
        var expected = new[] { "Alpha", "Bravo", "Charlie", "Delta", "Echo" }.Select(name => new GoldfishNamedShare(name, 1));
        Assert.Equal(expected, colors.Report().ColorStuckCards);

        var anchor = Spell("Anchor", 100);
        var key = Land with { Name = "Key Land" };
        var extra = Land with { Name = "Aardvark" };
        var land = Land with { Name = "A Basic" };
        GoldfishCombo[] combos = [.. names.Select(name => new GoldfishCombo([anchor.Name, name])),
            new([anchor.Name, key.Name, extra.Name])];
        var deck = new GoldfishDeck([anchor],
            [key, .. Enumerable.Repeat(land, 53), extra, .. names.Select(name => Spell(name, 100))], combos);
        var missing = new GoldfishHealthRecorder(deck);
        Play(deck, missing);
        Play(deck, missing, Script with { KeepOpeningHand = false });
        Assert.Equal(2, missing.Report().MissingComboGames);
        Assert.Equal(expected, missing.Report().MissingComboPieces);
    }

    /// <summary>Counts draws and playable exile as seen cards while excluding search destinations.</summary>
    [Fact]
    public void CardsSeenCountsDrawsAndPlayableExileWithoutCountingSearchDestinations()
    {
        var plain = Measure(Deck([Blank], [Land]));
        Assert.Equal(Enumerable.Range(8, 12).Select(value => (double?)value), plain.Turns.Select(row => row.MeanCardsSeen));

        var toTop = Search("Top", "Top target", Destination.LibraryTop);
        var toHand = Search("Hand", "Hand target", Destination.Hand);
        var fetch = Spell("Fetch", 0) with { LandsToBattlefield = 1 };
        var exile = Spell("Exile", 0) with
        {
            IsPermanent = true,
            Effects = [new Effect(EffectKind.PlayExiledTop, Trigger.EndStep, 1)],
        };
        var cards = new[] { fetch, toTop, toHand, Land, Land, Gain, Gain, Gain, Gain, Land,
            Spell("Top target", 100), Spell("Hand target", 100) };
        var seen = Measure(Deck([Blank], cards));
        Assert.Equal(8d, seen.Turns[0].MeanCardsSeen);
        Assert.Equal(9d, seen.Turns[1].MeanCardsSeen);

        var exiled = Measure(Deck([exile], [Land]));
        Assert.Equal(9d, exiled.Turns[0].MeanCardsSeen);
        Assert.Equal(11d, exiled.Turns[1].MeanCardsSeen);
    }

    /// <summary>Uses kept card copies in combo curves and carries recorded wins forward.</summary>
    [Fact]
    public void ComboCurvesUseKeptCardsAndCarryWinsForward()
    {
        var anchor = Spell("Commander", 100);
        var piece = Spell("Piece", 100);
        var combo = new GoldfishCombo([anchor.Name, piece.Name]);
        var later = new[] { Land, Land, Land, Land, Land, Land, Land, Gain, Gain, piece };
        var natural = Measure(Deck([anchor], later, combo));
        Assert.True(natural.HasSupportedCombo);
        Assert.Equal(0d, natural.Turns[1].ComboAssembledShare);
        Assert.Equal(0d, natural.Turns[1].ComboDrawsAloneShare);
        Assert.Equal(1d, natural.Turns[2].ComboAssembledShare);
        Assert.Equal(1d, natural.Turns[2].ComboDrawsAloneShare);

        later[0] = Search("Tutor", piece.Name, Destination.Hand);
        var tutored = Measure(Deck([anchor], later, combo));
        Assert.Equal(1d, tutored.Turns[0].ComboAssembledShare);
        Assert.Equal(0d, tutored.Turns[0].ComboDrawsAloneShare);
        Assert.Equal(1d, tutored.Turns[2].ComboDrawsAloneShare);

        var win = Measure(Deck([anchor with { ManaValue = 2, CastingCost = new Cost { Generic = 2 } }],
            [Land, Land, Land, Spell(piece.Name, 1)], combo));
        Assert.Equal(0, win.Turns[2].GamesStillGoing);
        Assert.Equal(1d, win.Turns[2].ComboAssembledShare);
        Assert.Equal(1d, win.Turns[11].ComboAssembledShare);
        Assert.Equal(1d, win.Turns[11].ComboDrawsAloneShare);

        var noCombo = Measure(Deck([Blank], [Land]));
        Assert.False(noCombo.HasSupportedCombo);
        Assert.Null(noCombo.Turns[0].ComboAssembledShare);
        Assert.Null(noCombo.Turns[0].ComboDrawsAloneShare);
    }

    /// <summary>Excludes bottomed pieces and post-win draws from the combo curves.</summary>
    [Fact]
    public void BottomedPiecesAndDrawsAfterCombatWinsStayOutOfComboCurves()
    {
        var anchor = Spell("Anchor", 100);
        var bottomed = Land with { Name = "Z Piece" };
        var combo = new GoldfishCombo([anchor.Name, bottomed.Name]);
        var deck = new GoldfishDeck([anchor], [bottomed, .. Enumerable.Repeat(Land, 59)], [combo]);
        var recorder = new GoldfishHealthRecorder(deck);
        Play(deck, recorder, Script with { KeepOpeningHand = false });
        Assert.All(recorder.Report().Turns, row => Assert.Equal(0d, row.ComboDrawsAloneShare));

        var attacker = Spell("Attacker", 0) with { IsPermanent = true, IsCreature = true, Power = 50, HasHaste = true };
        var combatDeck = Deck([anchor], [attacker, Land, Land, Land, Land, Land, Land, Land, Land, Land, bottomed], combo);
        var combat = new GoldfishHealthRecorder(combatDeck);
        Assert.Equal(Outcome.Combat, Play(combatDeck, combat).Result);
        Assert.All(combat.Report().Turns, row =>
        {
            Assert.Equal(0d, row.ComboAssembledShare);
            Assert.Equal(0d, row.ComboDrawsAloneShare);
        });
    }

    /// <summary>Measures missing combo pieces at the specified turn-ten checkpoint.</summary>
    [Theory]
    [InlineData(10, 0)]
    [InlineData(11, 1)]
    public void MissingComboPiecesAreMeasuredOnTurnTen(int drawTurn, int missingGames)
    {
        var anchor = Spell("Anchor", 100);
        var piece = Spell("Piece", 100);
        var combo = new GoldfishCombo([anchor.Name, piece.Name]);
        var deck = Deck([anchor], [.. Enumerable.Repeat(Blank, 6 + drawTurn), piece], combo);

        var health = Measure(deck);

        Assert.Equal(missingGames, health.MissingComboGames);
        if (missingGames == 1)
        {
            Assert.Equal(new GoldfishNamedShare(piece.Name, 1d), Assert.Single(health.MissingComboPieces));
        }
        else
        {
            Assert.Empty(health.MissingComboPieces);
        }
    }

    /// <summary>Includes draws from the last turn that actually started.</summary>
    [Fact]
    public void ComboDrawsCountTheLastStartedTurn()
    {
        var anchor = Spell("Anchor", 100);
        var piece = Spell("Piece", 100);
        var combo = new GoldfishCombo([anchor.Name, piece.Name]);
        var deck = Deck([anchor], [.. Enumerable.Repeat(Blank, 12), piece], combo);
        var recorder = new GoldfishHealthRecorder(deck);

        var game = Play(deck, recorder, Script with { RivalWinTurn = 6 }, PodProfile.ForBracket(3));

        Assert.Equal(Outcome.RivalWin, game.Result);
        Assert.Equal(6, game.Turn);
        var health = recorder.Report();
        Assert.Equal(0d, health.Turns[4].ComboDrawsAloneShare);
        Assert.Equal(1d, health.Turns[5].ComboDrawsAloneShare);
        Assert.Equal(1d, health.Turns[5].ComboAssembledShare);
    }

    /// <summary>Excludes games that ended before the relevant diagnostic checkpoint.</summary>
    [Fact]
    public void EarlyWinsAndLossesAreIneligible()
    {
        var kill = Spell("Win", 0) with { Effects = [new Effect(EffectKind.OpponentLifeLoss, Trigger.Resolution, 40)] };
        var win = Measure(Deck([Blank], [kill]));
        Assert.Equal(0, win.EligibleGames);
        Assert.Null(win.LowManaShare);

        var deck = Deck([Blank], [Land]);
        var recorder = new GoldfishHealthRecorder(deck);
        var loss = Play(deck, recorder, Script with { RivalWinTurn = 3 }, PodProfile.ForBracket(3));
        Assert.Equal(Outcome.RivalWin, loss.Result);
        Assert.Equal(0, recorder.Report().EligibleGames);
        Assert.Null(recorder.Report().TopdeckingShare);
    }

    /// <summary>Uses normal cast effects for leftovers while keeping excluded cards in hand.</summary>
    [Fact]
    public void LeftoversCastThroughNormalEffectsAndLeaveExcludedCardsInHand()
    {
        var investigate = Spell("Investigate", 0) with { Effects = [new Effect(EffectKind.Investigate, Trigger.Resolution, 1)] };
        var engine = CastEngine(new Effect(EffectKind.LifeGain, Trigger.SpellCast, 1)) with
        {
            Effects =
            [
                new Effect(EffectKind.LifeGain, Trigger.SpellCast, 1),
                new Effect(EffectKind.OpponentLifeLoss, Trigger.EndStep, 40),
            ],
        };
        var answer = Spell("Answer", 0) with { Answers = Answer.Counterspell };
        var sweeper = Spell("Sweeper", 0) with { IsSweeper = true };
        var modal = Spell("Modal", 0) with { HasLandFace = true };
        var lethal = Spell("Lethal", 0) with { Effects = [new Effect(EffectKind.LifeLoss, Trigger.Resolution, 41)] };
        var deck = Deck([engine], [investigate, answer, sweeper, modal, lethal, Land]);
        var normal = Play(deck, new GoldfishHealthRecorder(deck), leftovers: false);
        var health = Play(deck, new GoldfishHealthRecorder(deck));
        Assert.Contains(normal.Player!.Hand, id => normal.Player!.Card(id) == investigate);
        Assert.DoesNotContain(health.Player!.Hand, id => health.Player!.Card(id) == investigate);
        Assert.Equal(1, health.Player!.Clues);
        Assert.Equal(41d, health.Life);
        Assert.All(new[] { answer, sweeper, modal, lethal }, card =>
            Assert.Contains(health.Player!.Hand, id => health.Player!.Card(id) == card));
    }

    /// <summary>Stops leftover casting when its trigger wins, including completing a combo.</summary>
    [Fact]
    public void LeftoverCastCanCompleteComboAndStopsWhenCastTriggerWins()
    {
        var blank = Spell("A Blank", 0);
        var piece = Spell("Second Piece", 0);
        var engine = CastEngine(new Effect(EffectKind.Draw, Trigger.SpellCast, 1));
        var combo = new GoldfishCombo([engine.Name, piece.Name]);
        var deck = Deck([engine], [blank, Land, Land, Land, Land, Land, Land, Land, piece], combo);
        var health = new GoldfishHealthRecorder(deck);
        var winner = Play(deck, health);
        Assert.Equal(Outcome.Combo, winner.Result);
        Assert.Equal(1, winner.Turn);

        var killEngine = CastEngine(new Effect(EffectKind.OpponentLifeLoss, Trigger.SpellCast, 40));
        var second = Spell("B Blank", 1);
        var killDeck = Deck([killEngine], [blank, second, Land]);
        var stopped = Play(killDeck, new GoldfishHealthRecorder(killDeck));
        Assert.Equal(Outcome.Drain, stopped.Result);
        Assert.Equal(1, stopped.Turn);
        Assert.DoesNotContain(stopped.Player!.Hand, id => stopped.Player!.Card(id) == second);
        Assert.Contains(stopped.Player!.Hand, id => stopped.Player!.Card(id) == blank);
    }

    /// <summary>Applies the scripted wipe only on its scheduled turn.</summary>
    [Theory]
    [InlineData(0, 5)]
    [InlineData(1, 6)]
    [InlineData(2, 7)]
    [InlineData(3, 5)]
    public void WipeOccursOnlyOnItsScheduledTurn(int gameNumber, int turn)
    {
        Assert.Equal(turn, GoldfishWipeTally.WipeTurn(gameNumber));
        var deck = Deck([Blank], [WipeCreature, .. Enumerable.Repeat(Blank, 13), WipeWin]);
        var original = PlayWipe(deck, turn, force: false);
        var twin = PlayWipe(deck, turn, force: true);
        Assert.True(original.Probe.HitCheckpoint);
        Assert.Equal(0, original.Probe.CreaturesDestroyed);
        Assert.Equal(1, twin.Probe.CreaturesDestroyed);
        Assert.Equal(8, twin.Game.Turn);
        Assert.Equal(Outcome.Drain, original.Game.Result);
        Assert.Equal(Outcome.Drain, twin.Game.Result);
    }

    /// <summary>Uses untapped mana to fund the wipe and skips an empty board.</summary>
    [Theory]
    [InlineData(Answer.Counterspell)]
    [InlineData(Answer.Destroy)]
    public void WipeUsesUntappedManaAndSkipsAnEmptyBoard(Answer answer)
    {
        var counter = Spell("Protection", 1) with
        {
            Answers = answer,
            IsInstantSpeed = true,
        };
        var doubleLand = Land with { LandMana = new Mana(ManaColor.White, 2) };
        GoldfishCard[] opening = [WipeCreature, counter, doubleLand, .. Enumerable.Repeat(Blank, 8)];
        var stopped = PlayWipe(Deck([Blank], opening), 5);
        Assert.True(stopped.Probe.StoppedWipe);
        Assert.Equal(0, stopped.Probe.CreaturesDestroyed);
        Assert.Equal(6, stopped.Probe.HandAfterWipe);

        var floating = PlayWipe(Deck([Blank], [.. opening, Gain with
        {
            ManaValue = 1,
            CastingCost = new Cost { Generic = 1 },
        }]), 5);
        Assert.False(floating.Probe.StoppedWipe);
        Assert.Equal(1, floating.Probe.CreaturesDestroyed);
        Assert.Equal(7, floating.Probe.HandAfterWipe);
        Assert.Contains(floating.Game.Player!.Hand, id => floating.Game.Player!.Card(id) == counter);

        var emptyDeck = Deck([Blank], [counter, doubleLand]);
        var empty = PlayWipe(emptyDeck, 5);
        var tally = new GoldfishWipeTally();
        tally.Add(PlayWipe(emptyDeck, 5, force: false).Game.Result, empty.Game.Result, empty.Probe);
        var result = tally.Report(null);
        Assert.True(empty.Probe.NoCreatures);
        Assert.Contains(empty.Game.Player!.Hand, id => empty.Game.Player!.Card(id) == counter);
        Assert.Equal(1d, result.NoCreaturesShare);
        Assert.Null(result.StoppedShare);
        Assert.Equal(0d, result.WinRateWithoutWipe);
        Assert.Equal(0d, result.WinRateWithWipe);
    }

    /// <summary>Matches the unwiped twin when the scripted wipe finds an empty board.</summary>
    [Fact]
    public void SkippingAnEmptyWipeMatchesPlayingTheTwin()
    {
        var deck = Deck([Blank], []);
        var optimized = new GoldfishWipeTally();
        GoldfishWipeTally.Play(deck, null, 7, 0, null, optimized);

        var probe = new GoldfishWipeProbe(5, forceWipe: true);
        var twin = new GoldfishGame(deck, null, 7, 0, null, wipeProbe: probe);
        twin.Play();
        var original = new GoldfishGame(deck, null, 7, 0, null);
        original.Play();
        var replayed = new GoldfishWipeTally();
        replayed.Add(original.Result, twin.Result, probe);

        Assert.True(probe.HitCheckpoint);
        Assert.True(probe.NoCreatures);
        Assert.Equal(replayed.Report(null), optimized.Report(null));
    }

    /// <summary>Measures regained power only at the end of later turns of the affected player.</summary>
    [Theory]
    [InlineData(false, 2, 2)]
    [InlineData(true, 2, 1)]
    [InlineData(false, 0, 2)]
    public void WipeRecoveryCountsPowerOnlyAtLaterOwnTurnEnds(bool afterlife, int power, int turnsToRegain)
    {
        var creature = WipeCreature with
        {
            Power = power,
            Effects = afterlife ? [new Effect(EffectKind.Afterlife, Trigger.CreatureDies, 2)] : [],
        };
        var deck = Deck([Blank], [creature, .. Enumerable.Repeat(Blank, 12), WipeCreature with { Power = power }]);
        var twin = PlayWipe(deck, 5);
        Assert.Equal(1, twin.Probe.CreaturesDestroyed);
        Assert.Equal(turnsToRegain, twin.Probe.TurnsToRegainPower);
    }

    /// <summary>Requires a creature to recover from a wipe even if the original power was zero.</summary>
    [Fact]
    public void WipeRecoveryRequiresACreatureEvenAfterLosingZeroPower()
    {
        var deck = Deck([Blank], [WipeCreature with { Power = 0 }]);

        var twin = PlayWipe(deck, 5);

        Assert.Equal(1, twin.Probe.CreaturesDestroyed);
        Assert.Equal(0, twin.Game.Player!.CreatureCount);
        Assert.Null(twin.Probe.TurnsToRegainPower);
    }

    /// <summary>Excludes a losing turn from wipe recovery.</summary>
    [Fact]
    public void WipeRecoveryDoesNotCountOnALosingTurn()
    {
        var deck = Deck([WipeCreature with { Power = 0 }], []);
        var game = PlayWipe(deck, 5, force: false).Game;
        var player = game.Player!;
        var probe = new GoldfishWipeProbe(5, forceWipe: true);
        probe.AfterPlayerTurn(player, 5, Outcome.None);
        Assert.Equal(1, probe.CreaturesDestroyed);
        Assert.True(player.Cast(0, free: true));
        Assert.Equal(1, player.CreatureCount);

        probe.AfterPlayerTurn(player, 6, Outcome.LifeTotal);

        Assert.Null(probe.TurnsToRegainPower);
    }

    /// <summary>Counts recovery on the turn the player wins by combat.</summary>
    [Fact]
    public void WipeRecoveryCountsOnTheTurnThePlayerWinsInCombat()
    {
        // Why: myriad sends copies at the other two opponents, so one attacker can win this turn.
        var attacker = WipeCreature with
        {
            Name = "Attacker",
            Power = 50,
            HasHaste = true,
            Effects = [new Effect(EffectKind.Myriad, Trigger.Continuous, 1)],
        };
        var deck = Deck([Blank], [WipeCreature, .. Enumerable.Repeat(Blank, 11), attacker]);

        var twin = PlayWipe(deck, 5);

        Assert.Equal(Outcome.Combat, twin.Game.Result);
        Assert.Equal(6, twin.Game.Turn);
        Assert.Equal(1, twin.Probe.CreaturesDestroyed);
        Assert.Equal(1, twin.Probe.TurnsToRegainPower);

        var original = PlayWipe(deck, 5, force: false);
        var tally = new GoldfishWipeTally();
        tally.Add(original.Game.Result, twin.Game.Result, twin.Probe);
        var result = tally.Report(null);
        Assert.Equal(1d, result.RegainedPowerShare);
        Assert.Equal(0d, result.WonWithoutRegainingPowerShare);
    }

    /// <summary>Includes games without recovery when calculating the wipe-recovery median.</summary>
    [Fact]
    public void WipeMedianIncludesGamesThatNeverRecover()
    {
        var tally = new GoldfishWipeTally();
        foreach (int? turns in new int?[] { 1, 2, 8, null, null })
        {
            tally.Add(false, false, 1, 7, false, false, turns);
        }

        var result = tally.Report(3);
        Assert.Equal(8, result.MedianTurnsToRegainPower);
        Assert.Equal(.6d, result.RegainedPowerShare);
    }

    /// <summary>Preserves the unwiped game's original win and removes the commander in the matched wipe.</summary>
    [Fact]
    public void MatchedWipePreservesTheOriginalWinAndDestroysTheCommander()
    {
        var deck = Deck([WipeCreature with { Power = 12 }], []);
        var tally = new GoldfishWipeTally();

        GoldfishWipeTally.Play(deck, null, 7, 0, null, tally);

        var result = tally.Report(null);
        Assert.Equal(1, result.Games);
        Assert.Equal(1d, result.MeanCreaturesDestroyed);
        Assert.Equal(1d, result.WinRateWithoutWipe);
        Assert.Equal(0d, result.WinRateWithWipe);
    }

    /// <summary>Plays leftover spells during the matched wipe when measuring solo health.</summary>
    [Fact]
    public void MatchedWipePlaysLeftoversWhenRecordingSoloHealth()
    {
        var leftover = Spell("Leftover", 0);
        var deck = new GoldfishDeck([WipeCreature with { Power = 0 }], Enumerable.Repeat(leftover, 60).ToArray(), []);
        var tally = new GoldfishWipeTally();

        GoldfishWipeTally.Play(deck, null, 7, 0, null, tally, health: new GoldfishHealthRecorder(deck));

        var result = tally.Report(null);
        Assert.Equal(1d, result.MeanCreaturesDestroyed);
        Assert.Equal(0d, result.MeanCardsInHand);
    }

    /// <summary>Uses the supplied rival settings and records only the original game's statistics.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MatchedWipeUsesRivalSettingsAndOnlyRecordsOriginalStatistics(bool checkDelay)
    {
        var drain = Spell("Late drain", 12) with
        {
            Effects = [new Effect(EffectKind.OpponentLifeLoss, Trigger.Resolution, 40)],
        };
        var deck = new GoldfishDeck([WipeCreature with { Power = 0 }, drain], Enumerable.Repeat(Land, 60).ToArray(), []);
        var lineup = PodProfile.ArchetypesForBracket(3).Take(3).Select(entry => entry.Profile).ToArray();
        int delay = checkDelay ? PodRules.TurnLimit : 0;

        // Rival interaction depends on the seed. Use a game where dropping the tested setting changes the wipe row.
        for (int seed = 0; seed < 100; seed++)
        {
            var checkpoint = new GoldfishWipeProbe(5);
            var original = new GoldfishGame(deck, null, seed, 0, null, rivalDelay: delay, lineup: lineup, wipeProbe: checkpoint);
            original.Play();
            if (!checkpoint.HitCheckpoint || checkpoint.NoCreatures)
            {
                continue;
            }

            var expected = Replay(delay, lineup);
            var changed = checkDelay ? Replay(0, lineup) : Replay(delay, null);
            if (expected == changed)
            {
                continue;
            }

            var statistics = new GoldfishStatistics();
            var tally = new GoldfishWipeTally();
            GoldfishWipeTally.Play(deck, null, seed, 0, statistics, tally, delay, lineup);

            Assert.Equal(expected, tally.Report(3));
            Assert.Equal(1, statistics.Games);
            Assert.Equal(IsWin(original.Result) ? 1 : 0, statistics.Wins);
            return;

            // Replay the same fixture game with the selected wipe setting.
            GoldfishWipeResult Replay(int rivalDelay, IReadOnlyList<PodProfile>? profiles)
            {
                var probe = new GoldfishWipeProbe(5, forceWipe: true);
                var twin = new GoldfishGame(deck, null, seed, 0, null, rivalDelay: rivalDelay, lineup: profiles, wipeProbe: probe);
                twin.Play();
                var replay = new GoldfishWipeTally();
                replay.Add(original.Result, twin.Result, probe);
                return replay.Report(3);
            }
        }

        Assert.Fail("No eligible game changed its wipe row when the tested rival setting was dropped.");
    }

    /// <summary>Uses matched wins and counts wins even when creature power did not recover.</summary>
    [Fact]
    public void WipeTallyUsesMatchedWinsAndCountsAWinWithoutRegainingPower()
    {
        var tally = new GoldfishWipeTally();
        var win = Deck([Blank], [WipeCreature, .. Enumerable.Repeat(Blank, 11), WipeWin]);
        var twin = PlayWipe(win, 5);
        Assert.Equal(Outcome.Drain, twin.Game.Result);
        Assert.Equal(0, twin.Game.Player!.CreatureCount);
        Assert.Null(twin.Probe.TurnsToRegainPower);
        tally.Add(PlayWipe(win, 5, force: false).Game.Result, twin.Game.Result, twin.Probe);

        var piece = CastEngine(new Effect(EffectKind.LifeGain, Trigger.Resolution, 1));
        var combo = new GoldfishCombo([WipeCreature.Name, piece.Name]);
        var comboDeck = Deck([Blank], [WipeCreature, .. Enumerable.Repeat(Blank, 11), piece], combo);
        var original = PlayWipe(comboDeck, 5, force: false);
        var wiped = PlayWipe(comboDeck, 5);
        Assert.Equal(Outcome.Combo, original.Game.Result);
        Assert.Equal(Outcome.None, wiped.Game.Result);
        tally.Add(original.Game.Result, wiped.Game.Result, wiped.Probe);

        var result = tally.Report(null);
        Assert.Equal(2, result.Games);
        Assert.Equal(7d, result.MeanCardsInHand);
        Assert.Equal(1d, result.MeanCreaturesDestroyed);
        Assert.Equal(1d, result.WinRateWithoutWipe);
        Assert.Equal(.5d, result.WinRateWithWipe);
        Assert.Equal(.5d, result.WonWithoutRegainingPowerShare);
        Assert.Null(result.MedianTurnsToRegainPower);
    }

    /// <summary>Excludes earlier seats and same-turn wins from the wipe checkpoint.</summary>
    [Fact]
    public void WipeCheckpointExcludesEarlierSeatsAndWinsOnYourTurn()
    {
        var deck = Deck([Blank], [WipeCreature]);
        var profile = PodProfile.ForBracket(3);
        var rivalWins = Script with { RivalWinTurn = 5 };
        var before = PlayWipe(deck, 5, script: rivalWins with { PlayerSeat = 1 }, profile: profile);
        var after = PlayWipe(deck, 5, script: rivalWins, profile: profile);
        var playerWins = Deck([Blank], [WipeCreature, .. Enumerable.Repeat(Blank, 10), WipeWin]);
        var during = PlayWipe(playerWins, 5);
        Assert.Equal(Outcome.RivalWin, before.Game.Result);
        Assert.Equal(Outcome.RivalWin, after.Game.Result);
        Assert.Equal(Outcome.Drain, during.Game.Result);
        Assert.False(before.Probe.HitCheckpoint);
        Assert.False(during.Probe.HitCheckpoint);
        Assert.True(after.Probe.HitCheckpoint);
        Assert.Equal(1, after.Probe.CreaturesDestroyed);
    }

    /// <summary>Requires opting in to deck-health text and explains sparse coverage and unobserved combos.</summary>
    [Fact]
    public void DeckHealthTextIsOptInAndExplainsLowCoverageAndNoCombo()
    {
        var unread = Spell("Unread", 0) with
        {
            IsModelled = false,
            Lines = [new GoldfishOracleLine("You get a poison counter.", GoldfishLineStatus.Unread)],
        };
        var deck = Deck([Blank], [.. Enumerable.Repeat(unread, 60)]);
        var options = new GoldfishOptions { Games = 100, Brackets = [3], RivalDelay = 0 };
        var baseline = GoldfishSimulator.Run(deck, options);
        var measured = GoldfishSimulator.Run(deck, options with { Health = true });
        string without = GoldfishReportText.Format(baseline, []);
        string measuredText = GoldfishReportText.Format(measured, []);
        Assert.DoesNotContain("## Deck health", without, StringComparison.Ordinal);
        int start = measuredText.IndexOf("## Deck health", StringComparison.Ordinal);
        int end = measuredText.IndexOf("| Bracket |", StringComparison.Ordinal);
        Assert.InRange(start, 0, end - 1);
        Assert.Equal(without, measuredText.Remove(start, end - start));
        Assert.Contains("Too few of this deck's cards are read", measuredText, StringComparison.Ordinal);
        Assert.Contains("Cards the simulator has no use for, mostly unread noncreature cards, are cast last and do nothing.", measuredText, StringComparison.Ordinal);
        Assert.Contains("You ended a turn with three or more unused mana and no spells in hand, not counting rituals or spells with a land on the other side.", measuredText, StringComparison.Ordinal);
        Assert.Contains("Creatures lost is an average over all these games. Power back means your creatures' total power reached what it was before the wipe, counted among games that lost creatures. Turns to get it back is the median; a dash means fewer than half got there, or no game lost creatures. Wipe stopped is not shown without opposition. Cards the simulator has no use for are cast only in the no-opposition games, so do not compare cards left in hand between that row and the bracket rows.", measuredText, StringComparison.Ordinal);
        Assert.DoesNotContain("The combo columns count all games, including those already over.", measuredText, StringComparison.Ordinal);
        Assert.Contains("- **Combos:** This deck has no supported combo.", measuredText, StringComparison.Ordinal);
        Assert.Contains("| Unused mana | Cards seen |", measuredText, StringComparison.Ordinal);
        Assert.DoesNotContain("Combo, as played", measuredText, StringComparison.Ordinal);
        Assert.Contains("### After a board wipe", measuredText, StringComparison.Ordinal);
        Assert.Contains("| No opposition |", measuredText, StringComparison.Ordinal);
        Assert.Contains("| Bracket 3 |", measuredText, StringComparison.Ordinal);
        Assert.DoesNotContain("won without", measuredText, StringComparison.Ordinal);
        Assert.DoesNotContain("NaN", measuredText, StringComparison.Ordinal);
    }

    /// <summary>Explains the meanings of the combo statistics columns.</summary>
    [Fact]
    public void DeckHealthTextExplainsComboColumns()
    {
        var anchor = Spell("Commander", 100);
        var piece = Spell("Piece", 100);
        var deck = Deck([anchor], [piece], new GoldfishCombo([anchor.Name, piece.Name]));
        var report = GoldfishSimulator.Run(deck, new GoldfishOptions
        {
            Games = 100,
            Brackets = [3],
            RivalDelay = 0,
            Health = true,
        });

        string text = GoldfishReportText.Format(report, []);

        Assert.Contains("The combo columns count all games, including those already over.", text, StringComparison.Ordinal);
    }

    /// <summary>Omits warnings for a well-read deck and hides solo-only wipe interruptions.</summary>
    [Fact]
    public void WellReadHealthOmitsWarningAndHidesSoloWipeStops()
    {
        var protection = Spell("Protection", 0) with
        {
            Answers = Answer.Destroy,
            IsInstantSpeed = true,
        };
        var deck = new GoldfishDeck([WipeCreature with { Power = 0 }], Enumerable.Repeat(protection, 60).ToArray(), []);
        var report = GoldfishSimulator.Run(deck, new GoldfishOptions
        {
            Games = 100,
            Brackets = [3],
            RivalDelay = 0,
            Health = true,
        });
        var solo = Assert.IsType<GoldfishHealth>(report.Health).Wipes.Single(wipe => wipe.Bracket is null);
        Assert.Equal(1d, solo.StoppedShare);

        string text = GoldfishReportText.Format(report, []);
        string row = Assert.Single(text.Split('\n'), line => line.StartsWith("| No opposition |", StringComparison.Ordinal));

        Assert.DoesNotContain("Too few of this deck's cards are read", text, StringComparison.Ordinal);
        Assert.Equal("—", row.Split('|')[5].Trim());
    }

    private static GoldfishCard WipeCreature => Spell("Creature", 0) with
    {
        IsCreature = true,
        IsPermanent = true,
        Power = 2,
        Toughness = 2,
    };

    private static GoldfishCard WipeWin => Spell("Win", 0) with
    {
        Effects = [new Effect(EffectKind.OpponentLifeLoss, Trigger.Resolution, 40)],
    };

    /// <summary>Runs a paired wipe fixture under the provided settings.</summary>
    private static (GoldfishGame Game, GoldfishWipeProbe Probe) PlayWipe(GoldfishDeck deck, int turn, bool force = true,
        GoldfishScript? script = null, PodProfile? profile = null)
    {
        var probe = new GoldfishWipeProbe(turn, force);
        var game = new GoldfishGame(deck, profile, 7, 0, null, script ?? Script, wipeProbe: probe);
        game.Play();
        return (game, probe);
    }

    /// <summary>Measures the requested health statistic on the fixture deck.</summary>
    private static GoldfishHealth Measure(GoldfishDeck deck)
    {
        var recorder = new GoldfishHealthRecorder(deck);
        Play(deck, recorder);
        return recorder.Report();
    }

    /// <summary>Plays a health-test game with the requested scripted turn.</summary>
    private static GoldfishGame Play(GoldfishDeck deck, GoldfishHealthRecorder recorder,
        GoldfishScript? script = null, PodProfile? profile = null, bool leftovers = true)
    {
        var game = new GoldfishGame(deck, profile, 1, 0, null, script ?? Script, health: recorder, playLeftovers: leftovers);
        game.Play();
        return game;
    }

    private static GoldfishCard Gain => Spell("Gain", 0) with { Effects = [new Effect(EffectKind.LifeGain, Trigger.Resolution, 1)] };

    /// <summary>Creates a blue fixture card with the supplied cost or effects.</summary>
    private static GoldfishCard Blue(string name, int generic) => Spell(name, generic + 1) with
    {
        CastingCost = new Cost { Generic = generic, Symbols = [new Symbol(ManaColor.Blue)] },
    };

    /// <summary>Creates a search effect used by the health fixtures.</summary>
    private static GoldfishCard Search(string name, string target, Destination destination) => Spell(name, 0) with
    {
        Search = new Tutor(CardType.None, null, destination) { CardName = target },
    };

    /// <summary>Creates the cast-trigger engine used in health measurement fixtures.</summary>
    private static GoldfishCard CastEngine(Effect effect) => Spell("Engine", 0) with
    {
        IsPermanent = true,
        Effects = [effect],
    };
}
