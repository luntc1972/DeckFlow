namespace DeckFlow.Core.Goldfish;

/// <summary>Runs reproducible four-seat Commander goldfish games.</summary>
public static class TableSimulator
{
    /// <summary>Number of decks in a table simulation.</summary>
    public const int SeatCount = 4;

    /// <summary>Runs the requested games with one seat per deck.</summary>
    /// <exception cref="ArgumentException">There are fewer or more than four decks, or a deck is missing.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The number of games is out of range.</exception>
    /// <exception cref="OperationCanceledException">The cancellation token was canceled.</exception>
    public static TableReport Run(IReadOnlyList<GoldfishDeck> decks, TableOptions options, CancellationToken cancellationToken = default) =>
        Run(decks, options, new TableThreatSettings(), cancellationToken);

    /// <summary>Runs the requested table simulations and aggregates their seat outcomes.</summary>
    internal static TableReport Run(IReadOnlyList<GoldfishDeck> decks, TableOptions options,
        TableThreatSettings threatSettings, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(decks);
        ArgumentNullException.ThrowIfNull(options);
        if (decks.Count != SeatCount || decks.Any(deck => deck is null))
        {
            throw new ArgumentException("A table needs exactly four decks.", nameof(decks));
        }

        if (decks.Any(deck => deck.CardRules.Hash != decks[0].CardRules.Hash))
        {
            throw new ArgumentException("All four decks must use the same card rules.", nameof(decks));
        }

        if (options.Games is < GoldfishOptions.MinimumGames or > GoldfishOptions.MaximumGames)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "Games must be between 100 and 20,000.");
        }

        var totals = decks.Select(_ => new SeatTotals()).ToArray();
        var rounds = new int[PodRules.TurnLimit + 1];
        int noResult = 0;
        int forcedLoopDraws = 0;
        foreach (TableGame game in PlayGames(decks, options, cancellationToken))
        {
            rounds[game.Round]++;

            if (game.Winner is { } winner)
            {
                SeatTotals seat = totals[winner.Position];
                seat.Wins++;
                if (game.WonByWalkingBallista)
                {
                    seat.WalkingBallistaWins++;
                }

                seat.WinTurns[game.Round]++;
                switch (game.WinCause)
                {
                    case TableLossCause.Combat:
                    case TableLossCause.Poison:
                        seat.CombatWins++;
                        break;
                    case TableLossCause.CommanderDamage:
                        seat.CommanderDamageWins++;
                        break;
                    case TableLossCause.Combo:
                        seat.ComboWins++;
                        break;
                    case TableLossCause.Drain:
                        seat.DrainWins++;
                        break;
                    default:
                        seat.OutlastedWins++;
                        break;
                }
            }
            else
            {
                noResult++;
                if (game.ForcedLoopDraw)
                {
                    forcedLoopDraws++;
                }
            }

            foreach (TableGame.Seat seat in game.Seats)
            {
                SeatTotals total = totals[seat.Position];
                total.SweepersCast += seat.SweepersCast;
                total.SweepersSuffered += seat.SweepersSuffered;
                total.CommanderRemovals += seat.CommanderRemovals;
                total.PrecombatCommanderRemovalAttempts += seat.PrecombatCommanderRemovalAttempts;
                total.CoreRemovalCounterspellsUsed += seat.CoreRemovalCounterspellsUsed;
                total.CoreRemovalHeroicInterventionsUsed += seat.CoreRemovalHeroicInterventionsUsed;
                total.SpellsCountered += seat.SpellsCountered;
                total.CounterspellsUsed += seat.CounterspellsUsed;
                total.CombosStopped += seat.CombosStopped;
                if (seat.Loss is { } loss)
                {
                    if (loss.Cause == TableLossCause.Combo)
                    {
                        total.ComboLosses++;
                    }

                    var losses = total.Losses;
                    var key = (loss.Cause, loss.ResponsibleSeat);
                    losses[key] = losses.GetValueOrDefault(key) + 1;
                }
            }
        }

        bool hasApproximateCards = decks.Any(deck => deck.Coverage.HasApproximateCards);
        GoldfishScenarios[]? scenarios = hasApproximateCards ? BuildScenarios() : null;

        // Creates the seeded scenarios used to run the table games reproducibly.
        GoldfishScenarios[] BuildScenarios()
        {
            int[] low = ScenarioWins(low: true);
            int[] high = ScenarioWins(low: false);
            return Enumerable.Range(0, SeatCount)
                .Select(position => new GoldfishScenarios((double)low[position] / options.Games, (double)high[position] / options.Games))
                .ToArray();
        }

        // Collects the winning seat outcomes from the scenario runs.
        int[] ScenarioWins(bool low)
        {
            var adjusted = decks.Select(deck => GoldfishScenarios.WithAmounts(deck, low)).ToArray();
            int[][] chunks = TableGameRunner.Run(0, options.Games,
                threatSettings.Workers ?? TableThreatSettings.DefaultWorkers, cancellationToken, (first, count, token) =>
                {
                    var chunkWins = new int[SeatCount];
                    for (int index = first; index < first + count; index++)
                    {
                        token.ThrowIfCancellationRequested();
                        var game = new TableGame(adjusted, options.Seed, index, enableRepeatableUntapFinish: options.EnableRepeatableUntapFinish);
                        game.Run(token);
                        if (game.Winner is { } winner)
                        {
                            chunkWins[winner.Position]++;
                        }
                    }

                    return chunkWins;
                });

            var wins = new int[SeatCount];
            foreach (int[] chunk in chunks)
            {
                for (int seat = 0; seat < SeatCount; seat++)
                {
                    wins[seat] += chunk[seat];
                }
            }

            return wins;
        }

        var results = totals.Select((seat, position) => seat.Report(options.Games, Unmodelled(decks[position])) with
        {
            Position = position + 1,
            Name = string.Join(" and ", decks[position].Commanders.Select(card => card.Name)),
            ReadShare = decks[position].Coverage.Share,
            Explanation = TableDeckExplanation.FromDeck(decks[position]),
            ApproximateCoverage = hasApproximateCards ? (decks[position].Coverage.HasApproximateCards
                ? decks[position].Coverage
                : new GoldfishCoverage(decks[position].Commanders, decks[position].Library, showApproximation: true)) : null,
            Scenarios = scenarios?[position],
        }).ToArray();
        return new TableReport(options.Games, Array.AsReadOnly(results), (double)noResult / options.Games,
            GoldfishStatistics.Quantile(rounds, options.Games, .5))
        {
            ForcedLoopDrawShare = (double)forcedLoopDraws / options.Games,
            CardRulesHash = decks[0].CardRules.Hash,
            CardRulesDetails = decks.SelectMany(deck => deck.CardRules.Describe(deck)).Distinct().ToArray(),
            Seed = options.Seed,
            Threats = options.Threats
                ? new TableThreatFinder(decks, options.EnableRepeatableUntapFinish).Analyze(options.Seed, threatSettings, cancellationToken)
                : null,
        };
    }

    /// <summary>Enumerates completed table games for the requested simulation options.</summary>
    private static IEnumerable<TableGame> PlayGames(
        IReadOnlyList<GoldfishDeck> decks, TableOptions options, CancellationToken cancellationToken)
    {
        for (int index = 0; index < options.Games; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var game = new TableGame(decks, options.Seed, index, enableRepeatableUntapFinish: options.EnableRepeatableUntapFinish);
            game.Run(cancellationToken);
            yield return game;
        }
    }

    /// <summary>Lists deck cards whose relevant behavior still needs a reading.</summary>
    private static IReadOnlyList<string> Unmodelled(GoldfishDeck deck) => Array.AsReadOnly(deck.Commanders.Concat(deck.Library)
        .Where(card => TableCounterspell.IsCounter(card)
            ? !TableCounterspell.IsSupported(card)
            : !card.TableInteraction.IsSupported && (!card.IsModelled || card.TableInteraction.Kind == TableRemoval.Kind.Unsupported))
        .Select(card => card.Name)
        .Distinct(StringComparer.OrdinalIgnoreCase).ToArray());

    /// <summary>Accumulates one seat's results across all completed games.</summary>
    private sealed class SeatTotals
    {
        internal int Wins { get; set; }
        internal int DrainWins { get; set; }
        internal int WalkingBallistaWins { get; set; }
        internal int CombatWins { get; set; }
        internal int CommanderDamageWins { get; set; }
        internal int OutlastedWins { get; set; }
        internal long SweepersCast { get; set; }
        internal long SweepersSuffered { get; set; }
        internal long CommanderRemovals { get; set; }
        internal long PrecombatCommanderRemovalAttempts { get; set; }
        internal long CoreRemovalCounterspellsUsed { get; set; }
        internal long CoreRemovalHeroicInterventionsUsed { get; set; }
        internal long SpellsCountered { get; set; }
        internal long CounterspellsUsed { get; set; }
        internal int ComboWins { get; set; }
        internal int ComboLosses { get; set; }
        internal long CombosStopped { get; set; }
        internal int[] WinTurns { get; } = new int[PodRules.TurnLimit + 1];
        internal Dictionary<(TableLossCause Cause, int? ResponsibleSeat), int> Losses { get; } = new();

        /// <summary>Converts accumulated seat totals into the final report values and rates.</summary>
        internal SeatResult Report(int games, IReadOnlyList<string> unmodelled)
        {
            (double lower, double upper) = GoldfishStatistics.Wilson(Wins, games);
            TableLoss[] losses = Losses.OrderBy(entry => entry.Key.Cause).ThenBy(entry => entry.Key.ResponsibleSeat)
                .Select(entry => new TableLoss(entry.Key.Cause, entry.Key.ResponsibleSeat, entry.Value)).ToArray();
            return new SeatResult(Wins, (double)Wins / games, lower, upper, WinTurn(.25), WinTurn(.5), WinTurn(.75),
                DrainWins, Array.AsReadOnly(losses), unmodelled)
            {
                CombatWins = CombatWins,
                WalkingBallistaWins = WalkingBallistaWins,
                CommanderDamageWins = CommanderDamageWins,
                OutlastedWins = OutlastedWins,
                SweepersCast = (double)SweepersCast / games,
                SweepersSuffered = (double)SweepersSuffered / games,
                CommanderRemovals = (double)CommanderRemovals / games,
                PrecombatCommanderRemovalAttempts = (double)PrecombatCommanderRemovalAttempts / games,
                CoreRemovalCounterspellsUsed = (double)CoreRemovalCounterspellsUsed / games,
                CoreRemovalHeroicInterventionsUsed = (double)CoreRemovalHeroicInterventionsUsed / games,
                SpellsCountered = (double)SpellsCountered / games,
                CounterspellsUsed = (double)CounterspellsUsed / games,
                ComboWins = (double)ComboWins / games,
                ComboLosses = (double)ComboLosses / games,
                CombosStopped = (double)CombosStopped / games,
            };
        }

        /// <summary>Reads the requested percentile of the seat's recorded winning turns.</summary>
        private double? WinTurn(double fraction) => Wins == 0 ? null : GoldfishStatistics.Quantile(WinTurns, Wins, fraction);
    }
}
