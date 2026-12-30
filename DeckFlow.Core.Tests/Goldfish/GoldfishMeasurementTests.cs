using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Goldfish.GoldfishStatistics;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Exercises chooser decisions and paired goldfish measurements.</summary>
public sealed class GoldfishMeasurementTests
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

    /// <summary>Checks that recording leaves seeded play unchanged.</summary>
    [Fact]
    public void RecordingPreservesPlayAcrossFiveHundredSeeds()
    {
        var deck = Deck([Setup], [.. Enumerable.Repeat(Land, 20), .. Enumerable.Repeat(Drain("Payoff", 2), 20)]);
        var profile = PodProfile.ForBracket(3);
        int recorded = 0;
        for (int seed = 0; seed < 500; seed++)
        {
            var chooser = new GoldfishRecorder(PodRules.Stream(seed, 0, 6));
            var ordinary = new GoldfishGame(deck, profile, seed, 0, null);
            var recording = new GoldfishGame(deck, profile, seed, 0, null, chooser: chooser);

            ordinary.Play();
            recording.Play();

            Assert.Equal((ordinary.Result, ordinary.Turn, Snapshot(ordinary)), (recording.Result, recording.Turn, Snapshot(recording)));
            recorded += chooser.Decisions;
        }

        Assert.True(recorded > 500);
    }

    /// <summary>Compares replay state through the forced decision, including the result of the token roll.</summary>
    [Fact]
    public void ReplayMatchesTheOriginalStateThroughTheForcedChoice()
    {
        var deck = Deck([Setup], [Land, Land, Drain("Expensive", 2), Drain("Other", 2)]);
        var originalTrace = new List<string>();
        var decisions = new List<GoldfishDecision>();
        GoldfishGame original = null!;
        var observer = new ChooseWith(decision =>
        {
            decisions.Add(decision);
            originalTrace.Add(Snapshot(original));
            return decision.DefaultId;
        });
        original = Scripted(deck, observer);
        original.Play();

        GoldfishDecision forced = decisions[1];
        Assert.Equal(GoldfishDecisionKind.Cast, forced.Kind);
        Assert.All(forced.Options.Where(option => option.Id >= 0), option => Assert.Equal<int?>(0, option.ManaLeft));
        Assert.Contains("Setup", originalTrace[1]);
        var replayTrace = new List<string>();
        var replay = new GoldfishReplay(forced, -1);
        GoldfishGame twin = null!;
        twin = Scripted(deck, new ChooseWith(decision =>
        {
            if (decision.Number <= forced.Number)
            {
                replayTrace.Add(Snapshot(twin));
            }

            return replay.Choose(decision);
        }, replay.Complete));
        twin.Play();

        Assert.Equal(originalTrace.Take(forced.Number), replayTrace);
    }

    /// <summary>Checks that replay rejects altered decisions and missing checkpoints.</summary>
    [Fact]
    public void ReplayThrowsOnChangedOptionsWrongDecisionAndEarlyFinish()
    {
        var deck = Deck([Blank], [Land, Drain("Drain", 1)]);
        GoldfishDecision? target = null;
        Scripted(deck, new ChooseWith(decision =>
        {
            target = decision;
            return decision.DefaultId;
        })).Play();

        var expected = Assert.IsType<GoldfishDecision>(target);
        Assert.Equal(1, expected.Number);
        Assert.Throws<InvalidOperationException>(() => Scripted(deck, new GoldfishReplay(
            expected with { Options = expected.Options.Reverse().ToArray() }, -1)).Play());
        Assert.Throws<InvalidOperationException>(() => Scripted(deck, new GoldfishReplay(
            expected with { Number = 2 }, -1)).Play());
        Assert.Throws<InvalidOperationException>(() => Scripted(Deck([Blank], [Land]),
            new GoldfishReplay(expected, -1)).Play());
        Assert.Throws<InvalidOperationException>(() => new GoldfishReplay(expected, -1)
            .Choose(expected with { Turn = expected.Turn + 1 }));
    }

    /// <summary>Replay rejects an otherwise identical decision in a different casting pass.</summary>
    [Fact]
    public void ReplayThrowsWhenOnlyCastingPassChanges()
    {
        var expected = ScriptedDecision;
        var actual = expected with { Pass = GoldfishCastingPass.AfterCombat };

        Assert.Equal(1, new GoldfishReplay(expected, 1).Choose(expected));
        Assert.Throws<InvalidOperationException>(() => new GoldfishReplay(expected, 1).Choose(actual));
    }

    /// <summary>Each position in a short sequence has an equal chance of being recorded.</summary>
    [Fact]
    public void RecorderSamplesEveryDecisionPositionEvenly()
    {
        const int seeds = 4096;
        const int positions = 4;
        var counts = new int[positions];
        for (int seed = 0; seed < seeds; seed++)
        {
            var recorder = new GoldfishRecorder(new Random(seed));
            for (int number = 1; number <= positions; number++)
            {
                recorder.Choose(ScriptedDecision with { Number = number });
            }

            counts[Assert.IsType<GoldfishDecision>(recorder.Sample).Number - 1]++;
        }

        Assert.All(counts, count => Assert.InRange(count, 900, 1150));
    }

    /// <summary>Each legal alternative has an equal chance of being selected.</summary>
    [Fact]
    public void PicksEveryNonDefaultOptionEvenly()
    {
        const int seeds = 4096;
        var decision = ScriptedDecision;
        var counts = new int[decision.Options.Count];
        for (int seed = 0; seed < seeds; seed++)
        {
            var recorder = new GoldfishRecorder(new Random(seed));
            counts[recorder.PickAlternative(decision).Id]++;
        }

        Assert.Equal(0, counts[decision.DefaultId]);
        Assert.All(counts.Skip(1), count => Assert.InRange(count, 1250, 1480));
    }

    /// <summary>Checks that holding leaves the hand and mana available for directly payable exile spells.</summary>
    [Theory]
    [InlineData(1, true, 0)]
    [InlineData(2, false, 1)]
    public void HoldStopsRitualsAndAllowsExileOnlyWhenAlreadyPayable(int exileCost, bool castExile, int manaLeft)
    {
        var ritual = Spell("Ritual", 1) with { RitualMana = new Mana(ManaColor.Black, 3) };
        var convoke = Drain("Convoke", 1) with { HasConvoke = true };
        var exileSource = Blank with { Effects = [new Effect(EffectKind.PlayExiledTop, Trigger.EndStep, 1)] };
        var deck = Deck([exileSource], [Land, ritual, convoke, Blank, Blank, Blank, Blank, Drain("Exiled", exileCost)]);
        GoldfishPlayer player = Scripted(deck, Hold()).Player!;
        player.Open();
        player.StartOwnTurn();
        Assert.True(player.Policy.PlayLand());
        player.ExilePlayableTop();
        int[] hand = player.Hand.ToArray();

        Assert.Equal(GoldfishCastResult.Hold, player.Policy.CastNext());
        Assert.Equal(GoldfishCastResult.Hold, player.Policy.CastNext(convokeOnly: true));
        Assert.Equal(hand, player.Hand.ToArray());
        Assert.Equal(1, player.Mana.Available);

        Assert.Equal(castExile ? GoldfishCastResult.Progress : GoldfishCastResult.None, player.Policy.CastNext(exileOnly: true));
        Assert.Equal(hand, player.Hand.ToArray());
        Assert.Equal(manaLeft, player.Mana.Available);
    }

    /// <summary>Checks that a hold persists through combat while a newly payable combo can still win.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HoldStopsPostCombatPaymentButAllowsCombos(bool combo)
    {
        var legend = Spell("Legend", 0) with
        {
            IsCreature = true,
            IsPermanent = true,
            IsLegendary = true,
            HasVigilance = true,
            Effects = [new Effect(EffectKind.LegendaryCreatureMana, Trigger.Continuous, 1)],
        };
        var paid = Drain("Paid", 1) with { HasConvoke = !combo };
        GoldfishCombo[] combos = combo ? [new GoldfishCombo([paid.Name])] : [];
        var deck = Deck([legend], [Drain("Hold option", 0), paid], combos);
        var game = new GoldfishGame(deck, PodProfile.ForBracket(3), 1, 0, null,
            Script with { RivalWinTurn = 1 }, chooser: Hold());
        var player = game.Player!;
        player.Resolve(0);

        game.Play();

        Assert.Equal(combo ? Outcome.Combo : Outcome.RivalWin, game.Result);
        Assert.Equal(1, game.Turn);
        Assert.Contains(1, player.Hand);
        Assert.Equal(!combo, player.Hand.Contains(2));
        Assert.Equal(combo, Assert.Single(player.Board).Tapped);
    }

    /// <summary>Checks that an attack can still cast a spell for free after a hold.</summary>
    [Fact]
    public void HoldAllowsFreeCastFromAnAttack()
    {
        var attacker = Spell("Attacker", 0) with
        {
            IsPermanent = true,
            IsCreature = true,
            Power = 1,
            Effects = [new Effect(EffectKind.RevealTop, Trigger.SelfAttack, 1)],
        };
        var winner = Drain("Free winner", 1) with { Effects = [new Effect(EffectKind.OpponentLifeLoss, Trigger.Resolution, 40)] };
        var deck = Deck([attacker], [Land, Drain("Hold option", 0), Blank, Blank, Blank, Blank, Blank, Blank, winner]);
        var game = Scripted(deck, Hold());
        game.Player!.Resolve(0);

        game.Play();

        Assert.Equal(Outcome.Drain, game.Result);
        Assert.Equal(1, game.Turn);
        Assert.Contains(2, game.Player!.Hand);
        Assert.Equal(1, game.Player!.Mana.Available);
    }

    /// <summary>Checks that spacecraft previews are silent and real tutors offer one copy per name.</summary>
    [Fact]
    public void SpacecraftPeekDoesNotRecordAndTutorOffersDistinctNames()
    {
        var craft = Spell("A craft", 1) with { Types = CardType.Spacecraft, IsPermanent = true };
        var second = craft with { Name = "B craft" };
        var tutor = Spell("Tutor", 0) with { Search = new Tutor(CardType.Spacecraft, null, Destination.Hand) };
        GoldfishDecision? decision = null;
        var game = Scripted(Deck([Blank], [.. Enumerable.Repeat(Blank, 7), craft, craft, second]),
            new ChooseWith(next =>
            {
                decision = next;
                return next.Options.Single(option => option.Name == second.Name).Id;
            }));
        var player = game.Player!;
        player.Open();
        int index = player.Policy.Search.FindSpacecraft();
        int defaultId = player.Library[index];
        Assert.Null(decision);

        player.Policy.Search.Resolve(tutor);

        var recorded = Assert.IsType<GoldfishDecision>(decision);
        Assert.Equal(GoldfishDecisionKind.Tutor, recorded.Kind);
        Assert.Equal(defaultId, recorded.DefaultId);
        Assert.Equal(new[] { "B craft", "A craft" }, recorded.Options.Select(option => option.Name));
        Assert.Contains(player.Hand, id => player.Card(id).Name == second.Name);
    }

    /// <summary>Checks the threat priority and expiration rules.</summary>
    [Fact]
    public void ThreatsExpireAtTheEndOfTheCorrectOwnTurnInPrecedenceOrder()
    {
        var situation = new GoldfishSituation();
        Assert.Equal(GoldfishThreat.Normal, situation.Current(false));
        Assert.Equal(GoldfishThreat.RivalAboutToWin, situation.Current(true));
        situation.Wiped();
        situation.StartTurn();
        situation.Countered();
        situation.Removed();
        Assert.Equal(GoldfishThreat.AfterWipe, situation.Current(true));
        situation.EndTurn();
        situation.StartTurn();
        Assert.Equal(GoldfishThreat.AfterWipe, situation.Current(false));
        situation.Removed();
        situation.EndTurn();
        Assert.Equal(GoldfishThreat.AfterRemoval, situation.Current(true));
        situation.StartTurn();
        situation.Countered();
        situation.EndTurn();
        Assert.Equal(GoldfishThreat.AfterCounterspell, situation.Current(true));
        situation.StartTurn();
        Assert.Equal(GoldfishThreat.AfterCounterspell, situation.Current(false));
        situation.EndTurn();
        Assert.Equal(GoldfishThreat.RivalAboutToWin, situation.Current(true));
        Assert.Equal(GoldfishThreat.Normal, situation.Current(false));
    }

    /// <summary>Checks that a stopped or empty sweep leaves the threat unchanged.</summary>
    [Theory]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(false, false, false)]
    public void OnlyASweeperThatActuallyDestroysACreatureCounts(bool creature, bool protect, bool wiped)
    {
        var body = Blank with { IsCreature = true, IsPermanent = true };
        var answer = Spell("Protection", 0) with { Answers = Answer.Destroy };
        var deck = Deck([body], [protect ? answer : Blank, .. Enumerable.Repeat(Blank, 10), Drain("Check", 0)]);
        var decisions = new List<GoldfishDecision>();
        var game = new GoldfishGame(deck, PodProfile.ForBracket(3), 1, 0, null,
            Script with { RivalAnswers = [[GoldfishRival.Answer.Sweeper], [], []] },
            chooser: new ChooseWith(decision =>
            {
                decisions.Add(decision);
                return decision.DefaultId;
            }));
        if (creature)
        {
            game.Player!.Resolve(0);
        }

        game.Play();

        Assert.Equal(wiped ? GoldfishThreat.AfterWipe : GoldfishThreat.Normal,
            Assert.Single(decisions, decision => decision.Turn == 5).Threat);
        Assert.Equal(creature && protect, game.Player!.Board.Any(permanent => permanent.Creature));
    }

    /// <summary>Removal of a combo piece cast from hand labels the next decision.</summary>
    [Fact]
    public void ComboPieceRemovedFromHandStartsAfterRemoval()
    {
        var chooser = new GoldfishRecorder(new Random(1));
        var piece = Spell("Engine", 0) with { IsPermanent = true };
        var deck = Deck([Blank], [piece]);
        var game = WithRivalAnswer(deck, chooser, GoldfishRival.Answer.Removal);
        var player = game.Player!;
        player.Open();
        int id = Assert.Single(player.Hand, cardId => player.Card(cardId).Name == piece.Name);
        Assert.Empty(player.Board);

        Assert.False(((IGoldfishDriver)game).ResolveComboPieces([id], null, []));
        Assert.Empty(player.Board);

        AssertNextThreat(player, chooser, GoldfishThreat.AfterRemoval);
    }

    /// <summary>Ordinary rival removal labels the next decision.</summary>
    [Fact]
    public void OrdinaryRemovalStartsAfterRemoval()
    {
        var chooser = new GoldfishRecorder(new Random(1));
        var creature = Spell("Creature", 0) with { IsCreature = true, IsPermanent = true, Power = 1 };
        // Why: Skip the extra draw and removal elsewhere, then let the rival remove our creature.
        var rolls = new Queue<double>([.99, .99, 0, 0]);
        var game = WithRivalAnswer(Deck([creature], []), chooser, GoldfishRival.Answer.Removal, _ => rolls.Dequeue());
        var player = game.Player!;
        player.Resolve(0);

        game.RivalTurn(0);

        Assert.Empty(player.Board);
        AssertNextThreat(player, chooser, GoldfishThreat.AfterRemoval);
    }

    /// <summary>Removing a board piece and countering a pending piece label the next decision.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StoppedComboStartsItsThreat(bool countered)
    {
        var chooser = new GoldfishRecorder(new Random(1));
        var piece = Spell("Engine", 0) with { IsPermanent = true };
        var game = WithRivalAnswer(Deck([piece], []), chooser,
            countered ? GoldfishRival.Answer.Counterspell : GoldfishRival.Answer.Removal);
        var player = game.Player!;
        List<GoldfishPlayer.Permanent>? boardPieces = null;
        int[] pending = [0];
        if (!countered)
        {
            player.Resolve(0);
            boardPieces = [Assert.Single(player.Board)];
            pending = [];
        }

        Assert.False(((IGoldfishDriver)game).ResolveComboPieces(pending, boardPieces, []));
        Assert.Empty(player.Board);
        AssertNextThreat(player, chooser, countered ? GoldfishThreat.AfterCounterspell : GoldfishThreat.AfterRemoval);
    }

    /// <summary>A countered ordinary spell labels the next decision.</summary>
    [Fact]
    public void CounteredSpellStartsAfterCounter()
    {
        var chooser = new GoldfishRecorder(new Random(1));
        var spell = Spell("Spell", 3);
        var game = WithRivalAnswer(Deck([Blank], []), chooser, GoldfishRival.Answer.Counterspell);

        Assert.True(((IGoldfishDriver)game).AnswerSpell(spell, commander: false));

        AssertNextThreat(game.Player!, chooser, GoldfishThreat.AfterCounterspell);
    }

    private static GoldfishDecision ScriptedDecision => new(1, GoldfishDecisionKind.Cast, 1, GoldfishCastingPass.Main,
        0, [new(0, "Default"), new(1, "First"), new(2, "Second"), new(3, "Third")], GoldfishThreat.Normal);

    /// <summary>Adds a scripted answer to the rival profile for measurement.</summary>
    private static GoldfishGame WithRivalAnswer(GoldfishDeck deck, GoldfishChooser chooser, GoldfishRival.Answer answer,
        Func<int, double>? roll = null) =>
        new(deck, PodProfile.ForBracket(3), 1, 0, null,
            Script with { RivalAnswers = [[answer], [], []], RivalRoll = roll ?? Script.RivalRoll }, chooser: chooser);

    /// <summary>Checks which opponent the simulator treats as the next threat.</summary>
    private static void AssertNextThreat(GoldfishPlayer player, GoldfishRecorder chooser, GoldfishThreat threat)
    {
        var decision = ScriptedDecision;
        player.Policy.Choose(decision.Kind, decision.Pass, decision.DefaultId, decision.Options);
        Assert.Equal(threat, Assert.IsType<GoldfishDecision>(chooser.Sample).Threat);
    }

    private static GoldfishCard Setup => Spell("Setup", 0) with
    {
        IsPermanent = true,
        Effects =
        [
            new Effect(EffectKind.Tokens, Trigger.Resolution, 1, TokenPower: 1)
            {
                Approximation = new(1.5m, null, 0, .75m, 0, 2),
            },
            new Effect(EffectKind.SpellsCostLess, Trigger.Continuous, 1),
        ],
    };

    /// <summary>Creates a drain spell with the specified value for the fixture.</summary>
    private static GoldfishCard Drain(string name, int cost) => Spell(name, cost) with
    {
        Effects = [new Effect(EffectKind.OpponentLifeLoss, Trigger.Resolution, 1)],
    };

    /// <summary>Builds a scripted simulation with the supplied sequence of cards.</summary>
    private static GoldfishGame Scripted(GoldfishDeck deck, GoldfishChooser chooser) =>
        new(deck, null, 1, 0, null, Script, chooser: chooser);

    /// <summary>Creates an option that holds the card for the measurement run.</summary>
    private static GoldfishChooser Hold() => new ChooseWith(decision =>
        decision.Kind == GoldfishDecisionKind.Cast ? -1 : decision.DefaultId);

    /// <summary>Captures the report fields compared by the fixture.</summary>
    private static string Snapshot(GoldfishGame game)
    {
        var player = game.Player!;
        return string.Join("|", game.Life, player.Mana.Treasure, string.Join(",", player.Hand),
            string.Join(",", player.Library.ToArray()),
            string.Join(",", player.Board.Select(permanent => (permanent.Id, permanent.Card.Name, permanent.Tapped, permanent.Power, permanent.Charge))),
            string.Join(",", game.Rivals.Select(rival => rival.Life)));
    }

    /// <summary>Adapts a test delegate to the simulator's chooser.</summary>
    private sealed class ChooseWith(Func<GoldfishDecision, int> choose, Action? complete = null) : GoldfishChooser
    {
        /// <summary>Delegates the selection to the configured test policy.</summary>
        internal override int Choose(GoldfishDecision decision) => choose(decision);

        /// <summary>Runs the completion callback after the final recorded decision.</summary>
        internal override void Complete() => complete?.Invoke();
    }
}
