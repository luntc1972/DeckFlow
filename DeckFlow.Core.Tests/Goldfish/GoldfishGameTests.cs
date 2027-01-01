using DeckFlow.Core.Goldfish;
using Xunit;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Goldfish.GoldfishStatistics;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using RivalAnswer = DeckFlow.Core.Goldfish.GoldfishRival.Answer;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Exercises solo and opposed goldfish rules, turn choices, and combo attempts.</summary>
public sealed class GoldfishGameTests
{
    /// <summary>Matches the explicit baseline opponents to the implicit baseline result.</summary>
    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void ExplicitBaselineLineupMatchesImplicitBaseline(int bracket)
    {
        var profile = PodProfile.ForBracket(bracket);
        for (int seed = 0; seed < 100; seed++)
        {
            var deck = Deck([Blank], [Land]);
            var implicitLineup = new GoldfishGame(deck, profile, seed, 0, null);
            var explicitLineup = new GoldfishGame(deck, profile, seed, 0, null, lineup: [profile, profile, profile]);
            implicitLineup.Play();
            explicitLineup.Play();
            Assert.Equal((implicitLineup.Result, implicitLineup.Turn), (explicitLineup.Result, explicitLineup.Turn));
        }
    }

    /// <summary>Applies each opponent's own grace period and delay when sweeping.</summary>
    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public void SweepUsesEachOpponentsGraceAndDelay(int bracket)
    {
        var profiles = PodProfile.ArchetypesForBracket(bracket);
        var game = new GoldfishGame(null, PodProfile.ForBracket(bracket), 1, 0, null, Script,
            lineup: [profiles[0].Profile, profiles[1].Profile, profiles[2].Profile]);
        game.Rivals[0].Pressure = game.Rivals[1].Pressure = game.Rivals[2].Pressure = 2;
        Assert.True(game.CanSweep);
        game.Rivals[0].Life = 0;
        Assert.False(game.CanSweep);
        game.Rivals[1].Pressure++;
        Assert.True(game.CanSweep);

        int before = game.Rivals[1].WinTurn;
        game.Sweep();
        Assert.Equal(before + 1, game.Rivals[1].WinTurn);
        Assert.Equal(before, game.Rivals[2].WinTurn);
        Assert.All(game.Rivals, rival => Assert.Equal(0, rival.Pressure));
    }

    /// <summary>Reserves answers according to the fastest living opponent.</summary>
    [Fact]
    public void HoldingAnswersTracksTheFastestLivingOpponent()
    {
        var profiles = PodProfile.ArchetypesForBracket(4);
        var game = new GoldfishGame(null, PodProfile.ForBracket(4), 1, 0, null, Script, rivalDelay: 2,
            lineup: [profiles[2].Profile, profiles[0].Profile, profiles[3].Profile]);
        game.Rivals[0].WinTurn = 7;
        game.Play();
        Assert.Equal(7, game.Turn);

        IGoldfishDriver driver = game;
        Assert.True(driver.ShouldHoldAnswers);
        game.Rivals[0].Life = 0;
        Assert.False(driver.ShouldHoldAnswers);
    }

    /// <summary>Uses the attempting opponent's profile for retries and losses from a win attempt.</summary>
    [Fact]
    public void RetryAndWinAttemptLossUseTheAttemptingOpponentsProfile()
    {
        var profiles = PodProfile.ArchetypesForBracket(4);
        PodProfile combo = profiles[2].Profile;
        var script = Script with
        {
            RivalWinTurn = 2,
            RivalAnswers = [[], [RivalAnswer.Counterspell], []],
            RivalRoll = _ => .5,
        };
        var stats = new GoldfishStatistics();
        var game = new GoldfishGame(null, PodProfile.ForBracket(3), 1, 0, stats, script,
            lineup: [combo, profiles[3].Profile, profiles[0].Profile]);
        game.Rivals[1].WinTurn = game.Rivals[2].WinTurn = PodRules.TurnLimit + 1;
        game.Play();

        Assert.Equal(Outcome.RivalWin, game.Result);
        Assert.Equal(4, game.Turn);
        Assert.Equal<PodArchetype?>(PodArchetype.Combo, game.LosingOpponent);
        Assert.Equal(1, stats.ArchetypeResults(4, false).Single(row => row.Archetype == PodArchetype.Combo).WinAttemptLosses);
        Assert.Equal(stats.RivalWins, stats.ArchetypeResults(4, false).Sum(row => row.WinAttemptLosses));
    }

    /// <summary>Attributes opposing damage losses while leaving self-inflicted losses unattributed.</summary>
    [Fact]
    public void DamageLossIsAttributedAndSelfInflictedLossIsNot()
    {
        var profiles = PodProfile.ArchetypesForBracket(3);
        PodProfile[] lineup = [profiles[0].Profile, profiles[1].Profile, profiles[3].Profile];
        var profile = PodProfile.ForBracket(3);
        var stats = new GoldfishStatistics();
        var game = new GoldfishGame(Deck([Blank], [Land]), profile, 1, 0, stats,
            Script with { RivalRoll = _ => .25 }, lineup: lineup)
        { Life = .1 };
        game.Play();
        Assert.Equal(Outcome.LifeTotal, game.Result);
        Assert.Equal(3, game.Turn);
        Assert.Equal<PodArchetype?>(PodArchetype.Aggro, game.LosingOpponent);

        var selfLoss = new GoldfishGame(null, profile, 1, 0, stats, Script, lineup: lineup);
        ((IGoldfishDriver)selfLoss).ChangeLife(-selfLoss.Life, checkForLoss: true);
        selfLoss.Play();
        Assert.Equal(Outcome.LifeTotal, selfLoss.Result);
        Assert.Null(selfLoss.LosingOpponent);
        var rows = stats.ArchetypeResults(3, false);
        Assert.Equal(1, rows.Single(row => row.Archetype == PodArchetype.Aggro).DamageLosses);
        Assert.Equal(stats.LifeLosses, rows.Sum(row => row.DamageLosses) + 1);
    }

    private static GoldfishScript Script => new()
    {
        KeepDeckOrder = true,
        KeepOpeningHand = true,
        RivalWinTurn = PodRules.TurnLimit + 1,
        RivalRoll = _ => 0,
        RivalAnswers = [[], [], []],
        CombatRoll = () => .99,
    };

    /// <summary>Lets the tutor find a needed payoff when all listed combo pieces are held.</summary>
    [Fact]
    public void TutorFindsPayoffWhenComboPiecesAreAlreadyHeld()
    {
        GoldfishCard piece = Spell("Engine", 0);
        GoldfishCard payoff = DrainPayoff(Trigger.CreatureDies);
        GoldfishCard tutor = Spell("Tutor", 0) with { Search = new Tutor(CardType.None, null, Destination.Hand) };
        GoldfishCard threat = Spell("Attacker", 1) with { IsPermanent = true, IsCreature = true, Power = 12 };
        var combo = new GoldfishCombo([piece.Name], GoldfishComboResult.CreatureDies);

        GoldfishGame game = Play(Deck([Blank], [Land, piece, tutor, .. Enumerable.Repeat(Blank, 20), threat, payoff], combo));

        Assert.Equal(Outcome.Combo, game.Result);
        Assert.Equal(1, game.Turn);
    }

    /// <summary>Includes a separate payoff's cost with the four hand pieces.</summary>
    [Fact]
    public void CombinedCostIncludesPayoffAlongsideFourHeldPieces()
    {
        GoldfishCard[] pieces = [Spell("Engine", 2), Spell("Second piece", 0), Spell("Third piece", 0), Spell("Fourth piece", 0)];
        GoldfishCard payoff = DrainPayoff(Trigger.CreatureDies);
        var combo = new GoldfishCombo(pieces.Select(piece => piece.Name).ToArray(), GoldfishComboResult.CreatureDies);

        GoldfishGame game = Play(Deck([Blank], [Land, Land, Land, .. pieces, Blank, Blank, payoff], combo));

        Assert.Equal(Outcome.Combo, game.Result);
        Assert.Equal(3, game.Turn);
        Assert.Contains(game.Player!.Board, permanent => permanent.Card == payoff);
    }

    /// <summary>Lets the rival remove a board payoff even when the listed pieces are spells.</summary>
    [Fact]
    public void RivalCanRemoveThePayoffWhenAllListedPiecesAreSpells()
    {
        GoldfishCard piece = Spell("Engine", 0);
        GoldfishCard payoff = DrainPayoff(Trigger.CreatureDies);
        var combo = new GoldfishCombo([piece.Name], GoldfishComboResult.CreatureDies);
        GoldfishDeck deck = Deck([Blank], [Land, piece, payoff], combo);
        RivalAnswer[] answers = [RivalAnswer.Removal];
        var stats = new GoldfishStatistics();
        var game = new GoldfishGame(deck, PodProfile.ForBracket(3), 1, 0, stats,
            Script with { RivalAnswers = [answers, [], []] });

        game.Play();

        Assert.NotEqual(Outcome.Combo, game.Result);
        Assert.Equal(1, stats.Stopped);
        Assert.DoesNotContain(game.Player!.Board, permanent => permanent.Card == payoff);
    }

    /// <summary>Requires another creature for a payoff that drains on another creature's event.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ListedPayoffForAnotherCreatureNeedsASecondCreaturePiece(bool secondCreature)
    {
        GoldfishCard payoff = DrainPayoff(Trigger.OtherCreatureDies) with { IsCreature = true };
        GoldfishCard piece = Spell("Engine", 0) with { IsPermanent = secondCreature, IsCreature = secondCreature };
        var combo = new GoldfishCombo([payoff.Name, piece.Name], GoldfishComboResult.CreatureDies);

        GoldfishGame game = Play(Deck([Blank], [Land, payoff, piece], combo));

        Assert.Equal(secondCreature, game.Result == Outcome.Combo);
    }

    /// <summary>Requires the appropriate station charge tier before using a Spacecraft payoff.</summary>
    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public void StationPayoffRequiresItsChargeTier(int entryCharge, bool wins)
    {
        GoldfishCard piece = Spell("Engine", 0);
        GoldfishCard payoff = DrainPayoff(Trigger.CreatureDies) with
        {
            Station = new StationProfile([2], null),
            SpacecraftEntryCharge = entryCharge,
            Effects = [new Effect(EffectKind.OpponentLifeLoss, Trigger.CreatureDies, 1) { MinimumCharge = 2 }],
        };
        var combo = new GoldfishCombo([piece.Name], GoldfishComboResult.CreatureDies);

        GoldfishGame game = Play(Deck([Blank], [Land, payoff, piece], combo));

        Assert.Equal(wins, game.Result == Outcome.Combo);
    }

    /// <summary>Requires the correct drain effect for a triggered combo result.</summary>
    [Theory]
    [InlineData(GoldfishComboResult.CreatureEnters, Trigger.OtherCreatureEnters, true)]
    [InlineData(GoldfishComboResult.CreatureLeaves, Trigger.CreatureDies, false)]
    [InlineData(GoldfishComboResult.CreatureLeaves | GoldfishComboResult.CreatureDies, Trigger.CreatureDies, true)]
    [InlineData(GoldfishComboResult.SpellCast, Trigger.SpellCast, true)]
    [InlineData(GoldfishComboResult.SpellCast, Trigger.InstantOrSorceryCast, true)]
    [InlineData(GoldfishComboResult.SpellCast, Trigger.NoncreatureCast, false)]
    [InlineData(GoldfishComboResult.CardDraw, Trigger.CardDrawn, true)]
    [InlineData(GoldfishComboResult.CardDrawn, Trigger.CardDrawn, true)]
    [InlineData(GoldfishComboResult.LifeGained, Trigger.LifeGained, true)]
    [InlineData(GoldfishComboResult.LifeGained, Trigger.CardDrawn, false)]
    public void TriggerResultsRequireAMatchingDrain(GoldfishComboResult results, Trigger trigger, bool wins)
    {
        GoldfishCard piece = Spell("Engine", 0);
        GoldfishCard payoff = DrainPayoff(trigger);
        var combo = new GoldfishCombo([piece.Name], results);

        GoldfishGame game = Play(Deck([Blank], [Land, payoff, piece], combo));

        Assert.Equal(wins, game.Result == Outcome.Combo);
    }

    /// <summary>Creates a drain payoff fixture for the listed trigger.</summary>
    private static GoldfishCard DrainPayoff(Trigger trigger) => Spell("Payoff", 1) with
    {
        IsPermanent = true,
        Types = CardType.Artifact,
        Effects = [new Effect(EffectKind.TargetOpponentLifeLoss, trigger, 1)],
    };

    /// <summary>Finds the missing combo card without charging for a piece already in play.</summary>
    [Fact]
    public void TutorCompletesComboAndBoardPieceIsNotChargedAgain()
    {
        GoldfishCard piece = Spell("Engine", 1) with { IsPermanent = true, Types = CardType.Artifact };
        GoldfishCard payoff = Spell("Payoff", 2) with { Types = CardType.Instant };
        GoldfishCard tutor = Spell("Tutor", 0) with { Search = new Tutor(CardType.None, null, Destination.Hand) };
        var combo = new GoldfishCombo([piece.Name, payoff.Name]);
        GoldfishDeck fast = Deck([Blank], [Land, Land, Land, piece, tutor, Blank, Blank, Blank, payoff], combo);
        GoldfishCard creature = Spell("Creature", 1) with
        {
            IsPermanent = true,
            IsCreature = true,
            Types = CardType.Creature,
            Power = 12,
        };

        GoldfishGame game = Play(fast);
        Assert.Equal(Outcome.Combo, game.Result);
        Assert.Equal(2, game.Turn);
        GoldfishGame creatures = Play(Deck([creature], [Land, Blank]));
        Assert.NotEqual(Outcome.Combo, creatures.Result);
        Assert.True(game.Turn < creatures.Turn);

        var creatureTutor = tutor with { Search = new Tutor(CardType.Creature, null, Destination.Hand) };
        GoldfishCard legalTarget = creature with { Name = "Legal target", Power = 0 };
        GoldfishCard[] restrictedLibrary =
            [Land, Land, piece, creatureTutor, .. Enumerable.Repeat(Blank, 30), legalTarget, payoff];
        GoldfishGame restricted = Play(Deck([Blank], restrictedLibrary, combo));
        GoldfishPlayer restrictedPlayer = restricted.Player!;
        Assert.DoesNotContain(restrictedPlayer.Hand, id => restrictedPlayer.Card(id).Name == payoff.Name);
        Assert.Contains(restrictedPlayer.Library.ToArray(), id => restrictedPlayer.Card(id).Name == payoff.Name);
        Assert.Contains(restrictedPlayer.Board, permanent => permanent.Card == legalTarget);
        Assert.Equal(Outcome.None, restricted.Result);

        GoldfishCard bluePayoff = payoff with
        {
            CastingCost = new Cost { Generic = 1, Symbols = [new Symbol(ManaColor.Blue)] },
        };
        GoldfishGame missingColor = Play(Deck([Blank], [Land, Land, Land, piece, bluePayoff], combo));
        Assert.Equal(Outcome.None, missingColor.Result);
    }

    [Fact]
    public void Attack_TemporaryDoubleStrike_AssignsRemainingAttackerToNextRival()
    {
        var first = TableTestDecks.Creature("Giant", 20);
        var second = TableTestDecks.Creature("Ally", 5);
        var game = new GoldfishGame(Deck([Blank], [first, second]), null, 1, 0, null,
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true });
        var player = game.Player!;
        player.Open();
        Assert.False(player.HasCombatKeywords);
        for (int id = 1; id <= 2; id++)
        {
            Assert.True(player.Hand.Remove(id));
            player.Resolve(id);
        }
        player.Board[0].TemporaryDoubleStrike = true;

        player.Driver.Attack([.. player.Board]);

        Assert.Equal([0d, 35d, 40d], game.Rivals.Select(rival => rival.Life).Order().ToArray());
    }

    /// <summary>Keeps the scripted opposed win from occurring before the solo win.</summary>
    [Fact]
    public void ScriptedPodWinIsNoEarlierThanSoloWin()
    {
        GoldfishCard commander = Spell("Commander", 1) with
        {
            IsPermanent = true,
            IsCreature = true,
            Power = 21,
            HasHaste = true,
        };
        GoldfishDeck deck = Deck([commander], [Land]);
        GoldfishGame solo = Play(deck);
        GoldfishGame pod = Play(deck, PodProfile.ForBracket(3));
        Assert.Equal(Outcome.CommanderDamage, solo.Result);
        Assert.Equal(Outcome.CommanderDamage, pod.Result);
        Assert.True(pod.Turn >= solo.Turn);
        Assert.All(pod.Rivals, rival => Assert.Equal(21, rival.CommanderDamage[0]));
    }

    /// <summary>Checks that delaying rivals preserves the other seeded game inputs.</summary>
    [Fact]
    public void RivalDelayMovesSampledTurnsAndPreservesSeededInputs()
    {
        GoldfishDeck deck = Deck([Blank], [Land, Land, Land, Land, Land, Land, Land]);
        PodProfile profile = PodProfile.ForBracket(5);
        var first = new GoldfishGame(deck, profile, 17, 0, null);
        var delayed = new GoldfishGame(deck, profile, 17, 0, null, rivalDelay: 4);
        first.Player!.Open();
        delayed.Player!.Open();
        Assert.Equal(first.Player.Hand.ToArray(), delayed.Player.Hand.ToArray());

        for (int seat = 0; seat < first.Rivals.Length; seat++)
        {
            var rival = first.Rivals[seat];
            var slower = delayed.Rivals[seat];
            Assert.Same(rival.Profile, slower.Profile);
            Assert.Equal(rival.WinTurn + 4, slower.WinTurn);
            for (int turn = 1; turn <= PodRules.TurnLimit; turn++)
            {
                rival.TakeTurn();
                slower.TakeTurn();
                Assert.Equal(rival.Pressure, slower.Pressure);
                Assert.Equal(rival.Roll(), slower.Roll());
                foreach (var answer in new[] { RivalAnswer.Counterspell, RivalAnswer.Removal, RivalAnswer.Sweeper })
                {
                    Assert.Equal(rival.Use(answer, 1), slower.Use(answer, 1));
                }
            }
        }
    }

    /// <summary>Checks that slower unanswered clocks cannot lower the win rate in a scripted game.</summary>
    [Fact]
    public void UnansweredRivalDelaysGiveTheScriptedDeckTimeToWin()
    {
        var commander = Spell("Commander", 1) with { IsPermanent = true, IsCreature = true, HasHaste = true, Power = 21 };
        GoldfishDeck deck = Deck([commander], [Land]);
        PodProfile profile = PodProfile.ForBracket(3);
        var outcomes = new[] { 0, 2, 4 }.Select(delay =>
        {
            var game = new GoldfishGame(deck, profile, 1, 0, null, Script with { RivalWinTurn = 2 }, rivalDelay: delay);
            game.Play();
            return game.Result;
        });
        Assert.Equal(new[] { Outcome.RivalWin, Outcome.CommanderDamage, Outcome.CommanderDamage }, outcomes);
    }

    /// <summary>Checks answer consumption and the existing retry interval after a delayed attempt.</summary>
    [Fact]
    public void DelayedRivalWinConsumesAnswerAndRetriesAtTheUsualInterval()
    {
        PodProfile profile = PodProfile.ForBracket(3);
        var script = Script with
        {
            RivalWinTurn = 3,
            RivalAnswers = [[], [RivalAnswer.Counterspell], []],
            RivalRoll = _ => .5,
        };
        var game = new GoldfishGame(null, profile, 1, 0, null, script, rivalDelay: 4);
        game.Rivals[1].WinTurn = game.Rivals[2].WinTurn = PodRules.TurnLimit + 1;
        game.Play();

        Assert.Equal(Outcome.RivalWin, game.Result);
        Assert.Equal(7 + profile.RetryDelay, game.Turn);
        Assert.False(game.Rivals[1].Use(RivalAnswer.Counterspell, 1));
    }

    /// <summary>Checks that a newly delayed attempt beyond turn 20 does not run.</summary>
    [Fact]
    public void DelayedAttemptBeyondTheTurnLimitNeverRuns()
    {
        var game = new GoldfishGame(null, PodProfile.ForBracket(3), 1, 0, null, Script with { RivalWinTurn = 19 }, rivalDelay: 2);
        game.Play();
        Assert.Equal(Outcome.None, game.Result);
        Assert.Equal(PodRules.TurnLimit, game.Turn);
    }

    /// <summary>Checks that the policy starts reserving mana later when rivals are delayed.</summary>
    [Theory]
    [InlineData(0, false)]
    [InlineData(2, true)]
    public void RivalDelayMovesThePolicyThresholdForReservingMana(int delay, bool castsCreature)
    {
        var creature = Spell("Three mana creature", 3) with { IsPermanent = true, IsCreature = true, Power = 3 };
        var removal = Spell("One mana removal", 1) with { IsTargetedRemoval = true, IsInstantSpeed = true };
        GoldfishDeck deck = Deck([Blank], [Land, Land, Land, creature, removal]);
        PodProfile profile = PodProfile.ForBracket(5);
        var game = new GoldfishGame(deck, profile, 1, 0, null, Script, rivalDelay: delay);
        foreach (var rival in game.Rivals)
        {
            rival.WinTurn = profile.WinTurns.Mode - 2;
        }

        game.Play();
        Assert.Equal(profile.WinTurns.Mode - 2, game.Turn);
        Assert.Equal(castsCreature, game.Player!.Board.Any(permanent => permanent.Card == creature));
    }

    /// <summary>Requires the rival to draw and fund its available answer.</summary>
    [Fact]
    public void RivalMustDrawAndPayForItsSingleAnswer()
    {
        double roll = 0;
        RivalAnswer[] library = [.. new RivalAnswer[7], RivalAnswer.Counterspell];
        var rival = new GoldfishRival(PodProfile.ForBracket(3), new Random(1), 0, Script with
        {
            RivalAnswers = [library, [], []],
            RivalRoll = _ => roll,
        });

        Assert.False(rival.Use(RivalAnswer.Counterspell, 1));
        rival.Draw();
        roll = .9;
        Assert.False(rival.Use(RivalAnswer.Counterspell, 1));
        roll = 0;
        Assert.True(rival.Use(RivalAnswer.Counterspell, 1));
        Assert.False(rival.Use(RivalAnswer.Counterspell, 1));
    }

    /// <summary>Counts countered commander casts toward tax and keeps partner taxes separate.</summary>
    [Fact]
    public void CommanderTaxCountsCounteredCastsAndTracksPartnersSeparately()
    {
        GoldfishCard commander = Spell("Alpha", 1) with { IsPermanent = true, IsCreature = true, HasBoardProtection = true };
        GoldfishCard partner = commander with { Name = "Beta" };
        var stats = new GoldfishStatistics();
        var game = new GoldfishGame(Deck([commander, partner], [Land]), PodProfile.ForBracket(3), 1, 0, stats,
            Script with { RivalAnswers = [[RivalAnswer.Counterspell], [], []] });
        GoldfishPlayer player = game.Player!;
        player.Cast(0);
        Assert.Empty(player.Board);
        Assert.Equal(1, stats.Counters);
        player.Cast(0);
        player.Remove(Assert.Single(player.Board));
        Cost commanderCost = player.CostToPay(0, out int commanderTax);
        Cost partnerCost = player.CostToPay(1, out int partnerTax);
        Assert.Equal(4, commanderTax);
        Assert.Equal(0, partnerTax);
        player.EnterLand(2, forceTapped: false);
        Assert.False(player.Mana.Pay(commanderCost, commanderTax, spend: false));
        Assert.True(player.Mana.Pay(partnerCost, partnerTax, spend: false));
        Assert.False(player.CommanderInPlay[0]);
    }

    /// <summary>Restarts the relevant clock after a sweeper and delays the bracket-three win.</summary>
    [Fact]
    public void SweeperRestartsClockAndDelaysBracketThreeWin()
    {
        var game = new GoldfishGame(Deck([Blank], [Land]), PodProfile.ForBracket(3), 1, 0, null, Script);
        foreach (var rival in game.Rivals)
        {
            rival.Pressure = 3;
            rival.WinTurn = 6;
        }

        Assert.True(game.CanSweep);
        game.Sweep();
        Assert.All(game.Rivals, rival =>
        {
            Assert.Equal(0, rival.Pressure);
            Assert.Equal(7, rival.WinTurn);
        });
    }

    /// <summary>Requires haste or an earlier entry before a creature can use its tap mana.</summary>
    [Fact]
    public void CreatureManaRequiresHasteOrAnEarlierTurn()
    {
        GoldfishCard birds = Spell("Birds of Paradise", 1) with
        {
            IsPermanent = true,
            IsCreature = true,
            PermanentMana = new Mana(GoldfishMana.AnyColor, 1),
        };
        GoldfishCard payoff = Spell("Drain", 1) with { Effects = [new Effect(EffectKind.OpponentLifeLoss, Trigger.Resolution, 40)] };

        Assert.Equal(2, Play(Deck([Blank], [Land, birds, payoff])).Turn);
        Assert.Equal(1, Play(Deck([Blank], [Land, birds with { HasHaste = true }, payoff])).Turn);
    }

    /// <summary>Holds a ritual until it enables a spell currently beyond reach.</summary>
    [Fact]
    public void RitualWaitsForAnOtherwiseUnaffordableSpell()
    {
        GoldfishCard ritual = Spell("Ritual", 1) with { RitualMana = new Mana(ManaColor.Black, 3) };
        GoldfishCard payoff = Spell("Drain", 3) with { Effects = [new Effect(EffectKind.OpponentLifeLoss, Trigger.Resolution, 40)] };

        Assert.Equal(1, Play(Deck([Blank], [Land, ritual, payoff])).Turn);
        GoldfishGame delayed = Play(Deck([Blank], [Land, ritual, Blank, Blank, Blank, Blank, Blank, Blank, payoff]));
        Assert.Equal(Outcome.Drain, delayed.Result);
        Assert.Equal(2, delayed.Turn);
    }

    /// <summary>Leaves a ritual in hand when there is no spell it can enable.</summary>
    [Fact]
    public void RitualWithoutAFollowUpStaysInHand()
    {
        GoldfishCard ritual = Spell("Ritual", 1) with { RitualMana = new Mana(ManaColor.Black, 3) };
        GoldfishPlayer player = Play(Deck([Blank], [Land, ritual])).Player!;

        Assert.Contains(player.Hand, id => player.Card(id) == ritual);
    }

    /// <summary>Blocks the planned follow-up when a countered ritual produces no mana.</summary>
    [Fact]
    public void CounteredRitualDoesNotPayForItsFollowUp()
    {
        GoldfishCard ritual = Spell("Ritual", 3) with { RitualMana = new Mana(ManaColor.Black, 5) };
        GoldfishCard payoff = Spell("Drain", 5) with
        {
            Effects = [new Effect(EffectKind.OpponentLifeLoss, Trigger.Resolution, 40)],
        };
        var stats = new GoldfishStatistics();
        var game = new GoldfishGame(Deck([Blank], [Land, Land, Land, ritual, payoff]),
            PodProfile.ForBracket(3), 1, 0, stats,
            Script with { RivalAnswers = [[RivalAnswer.Counterspell, RivalAnswer.Counterspell, RivalAnswer.Counterspell, RivalAnswer.Counterspell, RivalAnswer.Counterspell], [], []] });

        game.Play();

        Assert.Equal(1, stats.Counters);
        Assert.Equal(Outcome.None, game.Result);
    }

    /// <summary>Uses two real rituals to fund the turn-six combo.</summary>
    [Fact]
    public void TwoRitualsCanPayForAComboDrawnOnTurnSix()
    {
        GoldfishCard first = Spell("First ritual", 1) with { RitualMana = new Mana(ManaColor.Black, 3) };
        GoldfishCard second = Spell("Second ritual", 3) with { RitualMana = new Mana(ManaColor.Black, 5) };
        GoldfishCard piece = Spell("Engine", 2);
        GoldfishCard payoff = Spell("Payoff", 3);
        GoldfishGame game = Play(Deck([Blank],
            [Land, first, second, piece, .. Enumerable.Repeat(Blank, 8), payoff],
            new GoldfishCombo([piece.Name, payoff.Name])));

        Assert.Equal(Outcome.Combo, game.Result);
        Assert.Equal(6, game.Turn);
    }

    /// <summary>Plays the scripted removal creature and commander through normal casting.</summary>
    [Fact]
    public void RemovalCreatureAndCommanderAreCast()
    {
        GoldfishCard creature = Spell("Reclamation Sage", 0) with
        {
            IsPermanent = true,
            IsCreature = true,
            IsTargetedRemoval = true,
            Types = CardType.Creature,
            Power = 1,
        };
        var commander = creature with { Name = "Removal commander" };
        GoldfishPlayer player = Play(Deck([commander], [creature])).Player!;

        Assert.Contains(player.Board, permanent => permanent.Card == commander);
        Assert.Contains(player.Board, permanent => permanent.Card == creature);
    }

    /// <summary>Resolves a sweeper permanent without applying a nonexistent creature sweep.</summary>
    [Fact]
    public void SweeperPermanentCastsWithoutKillingCreatures()
    {
        GoldfishCard creature = Spell("Creature", 0) with
        {
            IsPermanent = true,
            IsCreature = true,
            Types = CardType.Creature,
            Power = 1,
        };
        var sweeper = creature with { Name = "Sweeper permanent", IsSweeper = true };
        GoldfishPlayer player = Play(Deck([creature], [sweeper]), PodProfile.ForBracket(3)).Player!;

        Assert.Contains(player.Board, permanent => permanent.Card == creature);
        Assert.Contains(player.Board, permanent => permanent.Card == sweeper);
    }

    /// <summary>Allows separate attacks to eliminate two rivals in one solo turn.</summary>
    [Fact]
    public void AttackersCanKillTwoOpponentsOnTheSameTurn()
    {
        GoldfishCard attacker = Spell("Attacker", 0) with
        {
            IsPermanent = true,
            IsCreature = true,
            HasHaste = true,
            Types = CardType.Creature,
            Power = 40,
        };
        GoldfishGame game = Play(Deck([Blank], [attacker, attacker]));

        Assert.Equal(Outcome.Combat, game.Result);
        Assert.Equal(2, game.Turn);
    }

    /// <summary>Plays a useful late-drawn mana rock and land-ramp spell.</summary>
    [Fact]
    public void ManaRockAndLandRampAreCastWhenDrawnAfterTurnFive()
    {
        GoldfishCard rock = Spell("Rock", 0) with
        {
            IsPermanent = true,
            Types = CardType.Artifact,
            PermanentMana = new Mana(ManaColor.Colorless, 1),
        };
        GoldfishCard ramp = Spell("Ramp", 0) with { LandsToBattlefield = 1 };
        GoldfishPlayer player = Play(Deck([Blank],
            [.. Enumerable.Repeat(Blank, 12), rock, ramp, .. Enumerable.Repeat(Blank, 40), Land])).Player!;

        Assert.Contains(player.Board, permanent => permanent.Card == rock);
        Assert.Contains(player.Board, permanent => permanent.Land);
    }

    /// <summary>Prevents a modal land's spell face from also resolving after it is played as a land.</summary>
    [Fact]
    public void ModalLandUsesItsDropAndItsSpellFaceCannotAlsoResolve()
    {
        GoldfishCard modal = Land with
        {
            Name = "Modal",
            IsLand = false,
            CastingCost = new Cost(),
            Effects = [new Effect(EffectKind.OpponentLifeLoss, Trigger.Resolution, 40)],
        };
        GoldfishGame game = Play(Deck([Blank], [modal]));
        GoldfishPlayer player = game.Player!;
        Assert.Equal(Outcome.None, game.Result);
        Assert.DoesNotContain(player.Hand, id => player.Card(id).Name == modal.Name);
        Assert.True(Assert.Single(player.Board).Land);
    }

    /// <summary>Fires the attack trigger only for a declared attacker.</summary>
    [Fact]
    public void AttackTriggerRequiresADeclaredAttack()
    {
        GoldfishCard attacker = Spell("Attacker", 1) with
        {
            IsPermanent = true,
            IsCreature = true,
            Power = 1,
            Effects = [new Effect(EffectKind.OpponentLifeLoss, Trigger.SelfAttack, 40)],
        };
        GoldfishGame game = Play(Deck([attacker], [Land]));
        Assert.Equal(Outcome.Drain, game.Result);
        Assert.Equal(2, game.Turn);
    }

    /// <summary>Finds the permitted nonbasic land and spends the created Treasure only once.</summary>
    [Fact]
    public void TypedRampFindsLegalNonbasicAndTreasurePaysOnce()
    {
        GoldfishCard ramp = Spell("Farseek", 1) with
        {
            LandsToBattlefield = 1,
            SearchedLandTypes = ManaColor.Blue,
            SearchedLandsEnterTapped = true,
        };
        GoldfishCard dual = Land with
        {
            Name = "Hallowed Fountain",
            IsBasicLand = false,
            LandTypes = ManaColor.White | ManaColor.Blue,
            LandMana = new Mana(ManaColor.White | ManaColor.Blue, 1),
        };
        GoldfishCard treasure = Spell("Treasure maker", 0) with
        {
            Effects = [new Effect(EffectKind.Treasure, Trigger.Resolution, 1)],
        };
        GoldfishCard redDrain = Spell("Red drain", 1) with
        {
            CastingCost = new Cost { Symbols = [new Symbol(ManaColor.Red)] },
            Effects = [new Effect(EffectKind.OpponentLifeLoss, Trigger.Resolution, 10)],
        };
        GoldfishCard blueDrain = redDrain with
        {
            Name = "Blue drain",
            CastingCost = new Cost { Symbols = [new Symbol(ManaColor.Blue)] },
            Effects = [new Effect(EffectKind.OpponentLifeLoss, Trigger.Resolution, 30)],
        };
        GoldfishGame game = Play(Deck([Blank],
            [Land, ramp, treasure, redDrain, redDrain, Blank, Blank, Land, blueDrain, dual]));

        Assert.Equal(Outcome.Drain, game.Result);
        Assert.Equal(2, game.Turn);
        Assert.Equal(0, game.Player!.Mana.Treasure);
        Assert.Contains(game.Player!.Board, permanent => permanent.Land && permanent.Card == dual);
        Assert.Contains(game.Player!.Hand, id => game.Player!.Card(id) == redDrain);
    }

    /// <summary>Runs a fixture game with the supplied deck and settings.</summary>
    private static GoldfishGame Play(GoldfishDeck deck, PodProfile? profile = null)
    {
        var game = new GoldfishGame(deck, profile, 1, 0, new GoldfishStatistics(), Script);
        game.Play();
        return game;
    }
}
