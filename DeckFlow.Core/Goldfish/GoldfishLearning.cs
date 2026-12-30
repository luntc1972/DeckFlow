namespace DeckFlow.Core.Goldfish;

/// <summary>Trains sampled play decisions and compares learned and baseline policies on paired games.</summary>
internal sealed class GoldfishLearning(GoldfishDeck deck, GoldfishOptions options, GoldfishLearnSettings settings)
{
    internal const int ScreeningStart = 1_000_000;
    internal const int ChoosingStart = 2_000_000;
    internal const int ComparisonStart = 3_000_000;
    internal const int RoundLimit = 3;
    private const int PracticeBatch = 4096;
    private Training? _speedTraining;

    private readonly GoldfishLearnFeatures _features = new(deck.Commanders.Concat(deck.Library).Select(card => card.Name));
    private readonly HashSet<string> _simplified = deck.Commanders.Concat(deck.Library)
        .Where(card => card.HasApproximateReading || card.HasApproximateEffects).Select(card => card.Name).ToHashSet(StringComparer.Ordinal);

    /// <summary>Reserves the starting game number for a practice round.</summary>
    internal static int PracticeStart(int round) => (round + 1) * 10_000_000;

    /// <summary>Screens the deck, trains the appropriate objective, and reports matched comparisons.</summary>
    internal GoldfishLearnReport Run(int bracket, CancellationToken token, List<GoldfishLearnFit>? keptTables = null,
        Random? controlSigns = null)
    {
        var opposed = new Games(deck, options, PodProfile.ForBracket(bracket));
        var solo = new Games(deck, options, null);
        int wins = TableGameRunner.Run(ScreeningStart, settings.ScreeningGames, settings.Workers, token, (start, count, ct) =>
        {
            int chunkWins = 0;
            for (int game = start; game < start + count; game++)
            {
                chunkWins += opposed.Play(game, null, ct).Win;
            }

            return chunkWins;
        }).Sum();
        bool speed = wins * 50 < settings.ScreeningGames;
        bool reuseSpeed = speed && keptTables is null && controlSigns is null;
        var shared = reuseSpeed ? _speedTraining : null;
        token.ThrowIfCancellationRequested();
        var training = shared ?? Train(speed ? solo : opposed, speed, keptTables ?? [], controlSigns, token);
        if (reuseSpeed)
        {
            _speedTraining = training;
        }

        var tables = training.Tables;
        var comparison = Pair(opposed, [], tables, ComparisonStart, settings.ComparisonGames, speed: false,
            observe: false, countChanges: tables.Count != 0, token);
        var soloComparison = bracket == 3
            ? Pair(solo, [], tables, ComparisonStart, settings.ComparisonGames, speed: true,
                observe: false, countChanges: false, token).Comparison
            : null;
        var changes = comparison.Changes?.OrderByDescending(entry => entry.Value)
            .ThenBy(entry => entry.Key.From, StringComparer.Ordinal).ThenBy(entry => entry.Key.To, StringComparer.Ordinal)
            .ThenBy(entry => entry.Key.TurnBand, StringComparer.Ordinal).ThenBy(entry => entry.Key.Threat, StringComparer.Ordinal)
            .Take(10).Select(entry => entry.Key with { Count = entry.Value }).ToArray();
        var result = comparison.Comparison;
        string summary = tables.Count == 0 ? "Today's play was kept."
            : result.WinRate.Low > 0 ? "Learned play won more often."
            : result.WinRate.High < 0 ? "Learned play won less often."
            : result.MeanWinTurn.High < 0 ? "Learned play won sooner when both ways won."
            : "Learned play did not show an improvement.";
        // Why: Each bracket report owns its sample counts and helpful-card arrays.
        var sampleCounts = shared is null ? training.SampleCounts : training.SampleCounts.ToList();
        var helpful = shared is null ? training.Helpful : training.Helpful?.ToDictionary(
            entry => entry.Key, entry => (string[])entry.Value.Clone());
        return new(bracket, speed ? "Speed without rivals" : "Wins at this bracket",
            sampleCounts, tables.Count, result, soloComparison, helpful, changes, summary);
    }

    /// <summary>Holds the fitted policy tables, sample counts, and recorded contributors.</summary>
    private sealed record Training(List<GoldfishLearnFit> Tables, List<int> SampleCounts,
        IReadOnlyDictionary<string, string[]>? Helpful);

    /// <summary>Fits and retains policy tables from the selected practice objective.</summary>
    private Training Train(Games practice, bool speed, List<GoldfishLearnFit> tables, Random? controlSigns,
        CancellationToken token)
    {
        List<int> sampleCounts = [];
        IReadOnlyDictionary<string, string[]>? helpful = null;
        for (int round = 0; round < RoundLimit; round++)
        {
            token.ThrowIfCancellationRequested();
            int scoreScale = speed ? PodRules.TurnLimit + 1 : 1;
            var samples = new GoldfishLearnSample[Math.Min(settings.PracticeGames, settings.PracticeSamples)];
            int usable = Practice(practice, tables, round, speed, samples, token);
            sampleCounts.Add(usable);
            if (usable == 0)
            {
                break;
            }

            if (controlSigns is not null)
            {
                for (int i = 0; i < usable; i++)
                {
                    token.ThrowIfCancellationRequested();
                    if (controlSigns.Next(2) == 0)
                    {
                        samples[i] = samples[i] with { ScoreDifference = -samples[i].ScoreDifference };
                    }
                }
            }

            var fit = GoldfishLearnFit.Fit(samples.AsSpan(0, usable), _features.Size, scoreScale, settings.Workers, token);
            GoldfishLearnFit[] candidate = [.. tables, fit];
            var chosen = Pair(practice, tables, candidate, ChoosingStart, settings.ChoosingGames, speed,
                observe: true, countChanges: false, token);
            if (!chosen.Score.HasMean || chosen.Score.Mean <= chosen.Score.Error)
            {
                break;
            }

            tables.Add(fit);
            helpful = chosen.Opportunities!.Helpful(fit, Label, token);
        }

        return new(tables, sampleCounts, helpful);
    }

    /// <summary>Samples game decisions and records which options improve the objective.</summary>
    private int Practice(Games games, IReadOnlyList<GoldfishLearnFit> tables, int round, bool speed,
        GoldfishLearnSample[] samples, CancellationToken token)
    {
        int usable = 0;
        int first = PracticeStart(round);
        Func<GoldfishDecision, int>? policy = tables.Count == 0 ? null : decision => Choose(tables, decision, token);
        for (int offset = 0; offset < settings.PracticeGames && usable < samples.Length;)
        {
            token.ThrowIfCancellationRequested();
            int batch = Math.Min(Math.Min(PracticeBatch, settings.PracticeGames - offset), samples.Length - usable);
            var chunks = TableGameRunner.Run(first + offset, batch, settings.Workers, token, (start, count, ct) =>
            {
                var data = new GoldfishLearnSample[count];
                for (int i = 0; i < count; i++)
                {
                    int game = start + i;
                    var recorder = new GoldfishRecorder(PodRules.Stream(options.Seed, game, PodRules.ChoiceStream), policy);
                    var original = games.Play(game, recorder, ct);
                    if (recorder.Sample is not { } decision)
                    {
                        continue;
                    }

                    var alternative = recorder.PickAlternative(decision);
                    var twin = games.Play(game, new GoldfishReplay(decision, alternative.Id, policy), ct);
                    var current = decision.Options.First(option => option.Id == decision.DefaultId);
                    data[i] = new(_features.Terms(decision, current), _features.Terms(decision, alternative),
                        recorder.Decisions, twin.Score(speed) - original.Score(speed));
                }

                return data;
            });

            foreach (var chunk in chunks)
            {
                foreach (var sample in chunk)
                {
                    token.ThrowIfCancellationRequested();
                    if (sample.Weight != 0)
                    {
                        samples[usable++] = sample;
                        if (usable == samples.Length)
                        {
                            return usable;
                        }
                    }
                }
            }

            offset += batch;
        }

        return usable;
    }

    /// <summary>Runs both policies on matched game numbers and tallies differences.</summary>
    private PairTally Pair(Games games, IReadOnlyList<GoldfishLearnFit> current, IReadOnlyList<GoldfishLearnFit> candidate,
        int first, int count, bool speed, bool observe, bool countChanges, CancellationToken token)
    {
        var chunks = TableGameRunner.Run(first, count, settings.Workers, token, (start, length, ct) =>
        {
            var tally = new PairTally(observe ? new(_features) : null, countChanges ? [] : null);
            Func<GoldfishDecision, int>? today = current.Count != 0 || observe ? decision =>
            {
                tally.Opportunities?.Observe(decision, ct);
                return Choose(current, decision, ct);
            }
            : null;
            Func<GoldfishDecision, int>? learned = candidate.Count != 0 ? decision =>
            {
                int selected = Choose(candidate, decision, ct);
                if (tally.Changes is { } changes && selected != decision.DefaultId)
                {
                    var from = decision.Options.First(option => option.Id == decision.DefaultId);
                    var to = decision.Options.First(option => option.Id == selected);
                    var key = new GoldfishLearnChange(OptionLabel(decision, from), OptionLabel(decision, to),
                        GoldfishLearnFeatures.BandName(decision), GoldfishLearnObservations.ThreatName(decision.Threat), 0);
                    changes[key] = changes.GetValueOrDefault(key) + 1;
                }

                return selected;
            }
            : null;
            for (int game = start; game < start + length; game++)
            {
                var before = games.Play(game, today is null ? null : new PolicyChooser(today), ct);
                var after = learned is null ? before : games.Play(game, new PolicyChooser(learned), ct);
                tally.Add(before, after, speed);
            }

            return tally;
        });

        var total = new PairTally(observe ? new(_features) : null, countChanges ? [] : null);
        foreach (var chunk in chunks)
        {
            token.ThrowIfCancellationRequested();
            total.Merge(chunk, token);
        }

        return total;
    }

    /// <summary>Selects an option from the learned policy or keeps the baseline decision.</summary>
    private int Choose(IReadOnlyList<GoldfishLearnFit> tables, GoldfishDecision decision, CancellationToken token)
    {
        int choice = decision.DefaultId;
        if (tables.Count == 0)
        {
            return choice;
        }

        token.ThrowIfCancellationRequested();
        var options = _features.OptionTerms(decision);
        foreach (var table in tables)
        {
            token.ThrowIfCancellationRequested();
            choice = table.Choose(options, choice);
        }

        return choice;
    }

    /// <summary>Marks simplified card behavior in the report's card label.</summary>
    private string Label(string name) => _simplified.Contains(name) ? name + " (simplified)" : name;

    /// <summary>Builds the display label for the option associated with a decision.</summary>
    private string OptionLabel(GoldfishDecision decision, GoldfishOption option) =>
        decision.Kind == GoldfishDecisionKind.OpeningHand || (decision.Kind == GoldfishDecisionKind.Cast && option.Id == GoldfishOption.HoldId)
            ? option.Name : Label(option.Name);

    /// <summary>Adapts the learned decision function to the simulator's chooser interface.</summary>
    private sealed class PolicyChooser(Func<GoldfishDecision, int> choose) : GoldfishChooser
    {
        /// <summary>Returns the configured policy's selection for this decision.</summary>
        internal override int Choose(GoldfishDecision decision) => choose(decision);
    }

    /// <summary>Prepares reusable simulation inputs for numbered games under one opponent profile.</summary>
    private sealed class Games
    {
        private readonly GoldfishDeck _deck;
        private readonly GoldfishOptions _options;
        private readonly PodProfile? _profile;
        private readonly GoldfishSimulator.OpponentLineup _lineup;

        /// <summary>Initializes the simulation inputs and seed scope used by the numbered games.</summary>
        internal Games(GoldfishDeck deck, GoldfishOptions options, PodProfile? profile)
        {
            _deck = deck;
            _options = options;
            _profile = profile;
            _lineup = new(profile, options);
        }

        /// <summary>Runs one numbered game with the supplied decision policy.</summary>
        internal Outcome Play(int number, GoldfishChooser? chooser, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var lineup = _lineup.Draw(number);
            var game = new GoldfishGame(_deck, _profile, _options.Seed, number, null,
                rivalDelay: _options.RivalDelay ?? 0, lineup: lineup, chooser: chooser);
            game.Play(token);
            return new(GoldfishStatistics.IsWin(game.Result) ? 1 : 0, game.Turn);
        }
    }

    /// <summary>Stores whether the game was won and the turn it ended.</summary>
    private readonly record struct Outcome(int Win, int Turn)
    {
        /// <summary>Scores the outcome by wins alone or by how early a win occurred.</summary>
        internal int Score(bool speed) => speed ? Win * (PodRules.TurnLimit + 1 - Turn) : Win;
    }

    /// <summary>Accumulates paired policy outcomes and recorded decision changes.</summary>
    private sealed class PairTally(GoldfishLearnObservations? opportunities, Dictionary<GoldfishLearnChange, int>? changes)
    {
        private int _todayWins;
        private int _learnedWins;
        private int _todayWinTurns;
        private int _learnedWinTurns;
        private Moments _wins;
        private Moments _turns;
        private Moments _score;

        internal Moments Score => _score;
        internal GoldfishLearnObservations? Opportunities { get; } = opportunities;
        internal Dictionary<GoldfishLearnChange, int>? Changes { get; } = changes;
        internal GoldfishLearnComparison Comparison => new(_wins.Count, _turns.Count,
            _wins.Metric((double)_todayWins / _wins.Count, (double)_learnedWins / _wins.Count),
            _turns.Metric(_turns.Count == 0 ? null : (double)_todayWinTurns / _turns.Count,
                _turns.Count == 0 ? null : (double)_learnedWinTurns / _turns.Count));

        /// <summary>Adds one paired result to the win, turn, and objective measurements.</summary>
        internal void Add(Outcome before, Outcome after, bool speed)
        {
            _todayWins += before.Win;
            _learnedWins += after.Win;
            _wins.Add(after.Win - before.Win);
            _score.Add(after.Score(speed) - before.Score(speed));
            if (before.Win != 0 && after.Win != 0)
            {
                _todayWinTurns += before.Turn;
                _learnedWinTurns += after.Turn;
                _turns.Add(after.Turn - before.Turn);
            }
        }

        /// <summary>Combines measurements and observations from another batch of game pairs.</summary>
        internal void Merge(PairTally other, CancellationToken token)
        {
            _todayWins += other._todayWins;
            _learnedWins += other._learnedWins;
            _todayWinTurns += other._todayWinTurns;
            _learnedWinTurns += other._learnedWinTurns;
            _wins.Merge(other._wins);
            _turns.Merge(other._turns);
            _score.Merge(other._score);
            if (other.Opportunities is { } source)
            {
                Opportunities!.Merge(source, token);
            }

            if (other.Changes is { } counts && Changes is { } merged)
            {
                foreach (var (key, count) in counts)
                {
                    token.ThrowIfCancellationRequested();
                    merged[key] = merged.GetValueOrDefault(key) + count;
                }
            }
        }
    }

    /// <summary>Accumulates the sums needed to report a sampled mean and error.</summary>
    private struct Moments
    {
        private double _sum;
        private double _squares;

        internal int Count { get; private set; }
        internal bool HasMean => Count > 1;
        internal double Mean => _sum / Count;
        internal double Error => Math.Sqrt(Math.Max(0, _squares - _sum * Mean) / (Count - 1) / Count);

        /// <summary>Records one sample for the running count, sum, and squared sum.</summary>
        internal void Add(int value)
        {
            Count++;
            _sum += value;
            _squares += value * value;
        }

        /// <summary>Combines the running statistics from another sample group.</summary>
        internal void Merge(Moments other)
        {
            Count += other.Count;
            _sum += other._sum;
            _squares += other._squares;
        }

        /// <summary>Reports the aggregate comparison and its estimated uncertainty.</summary>
        internal GoldfishLearnMetric Metric(double? today, double? learned) =>
            new(today, learned, Count == 0 ? null : Mean,
                HasMean ? Mean - GoldfishStatistics.Normal95Multiplier * Error : null,
                HasMean ? Mean + GoldfishStatistics.Normal95Multiplier * Error : null);
    }
}
