namespace DeckFlow.Core.Goldfish;

internal sealed record GoldfishChoice(GoldfishDecisionKind Kind, string Option, string TurnBand)
{
    internal static GoldfishChoice From(GoldfishDecision decision, GoldfishOption option)
    {
        string band = decision.Kind switch
        {
            GoldfishDecisionKind.OpeningHand => "before turn 1",
            GoldfishDecisionKind.Tutor => decision.Turn <= 5 ? "1-5" : "6+",
            _ => decision.Turn switch { <= 3 => "1-3", <= 6 => "4-6", <= 9 => "7-9", _ => "10+" }
        };

        return new GoldfishChoice(decision.Kind, option.Name, band);
    }
}

internal static class GoldfishMeasurement
{
    private const int ChoiceStream = 6;

    internal sealed record Counts(int Samples, int WinChanges, int SpeedChanges)
    {
        internal Counts Add(bool winChanged, bool speedChanged) =>
            new(Samples + 1, WinChanges + (winChanged ? 1 : 0), SpeedChanges + (speedChanged ? 1 : 0));
    }

    internal sealed record ChoiceCounts(int LegalGames, int LegalDecisions, Counts Samples, Counts Forced);

    internal sealed record Result(int Games, int GamesWithUsableDecision, IReadOnlyList<int> DecisionsPerGame,
        Counts Samples, IReadOnlyDictionary<GoldfishChoice, ChoiceCounts> Choices);

    private sealed record Sample(GoldfishDecision Decision, GoldfishOption Alternative, int WinDifference, double SpeedDifference)
    {
        internal GoldfishChoice Default => GoldfishChoice.From(Decision,
            Decision.Options.Single(option => option.Id == Decision.DefaultId));
        internal GoldfishChoice Forced => GoldfishChoice.From(Decision, Alternative);
        internal bool WinChanged => WinDifference != 0;
        internal bool SpeedChanged => SpeedDifference != 0;
    }

    private sealed record Game(int Decisions, Dictionary<GoldfishChoice, int> LegalDecisions, Sample? Sample);

    internal static Result Run(GoldfishDeck deck, int? bracket, int seed, int firstGame, int gameCount, int workers,
        CancellationToken cancellationToken)
    {
        PodProfile? profile = bracket is int number ? PodProfile.ForBracket(number) : null;
        var archetypes = profile is null ? null : PodProfile.ArchetypesForBracket(profile.Bracket);
        var chunks = TableGameRunner.Run(firstGame, gameCount, workers, cancellationToken, (start, count, token) =>
        {
            var games = new Game[count];
            for (int offset = 0; offset < count; offset++)
            {
                token.ThrowIfCancellationRequested();
                int game = start + offset;
                var lineup = archetypes is null ? null : GoldfishSimulator.DrawLineup(archetypes, null, seed, game);
                games[offset] = Play(deck, profile, lineup, seed, game, token);
            }

            return games;
        });

        return Merge(chunks.SelectMany(chunk => chunk), gameCount);
    }

    private static Game Play(GoldfishDeck deck, PodProfile? profile, PodProfile[]? lineup, int seed, int game,
        CancellationToken cancellationToken)
    {
        var recorder = new GoldfishRecorder(PodRules.Stream(seed, game, ChoiceStream));
        var original = new GoldfishGame(deck, profile, seed, game, null, lineup: lineup, chooser: recorder);
        original.Play();

        if (recorder.Sample is not { } decision)
        {
            return new Game(recorder.Decisions, recorder.LegalDecisions, null);
        }

        cancellationToken.ThrowIfCancellationRequested();
        GoldfishOption alternative = recorder.PickAlternative(decision);
        var replay = new GoldfishReplay(decision, alternative.Id);
        var twin = new GoldfishGame(deck, profile, seed, game, null, lineup: lineup, chooser: replay);
        twin.Play();

        var sample = new Sample(decision, alternative, Win(twin) - Win(original), Speed(twin) - Speed(original));
        return new Game(recorder.Decisions, recorder.LegalDecisions, sample);
    }

    private static int Win(GoldfishGame game) => GoldfishStatistics.IsWin(game.Result) ? 1 : 0;

    private static double Speed(GoldfishGame game) =>
        GoldfishStatistics.IsWin(game.Result) ? 1 - (double)game.Turn / (PodRules.TurnLimit + 1) : 0;

    private static Result Merge(IEnumerable<Game> games, int gameCount)
    {
        Counts empty = new(0, 0, 0);
        Counts samples = empty;
        Dictionary<GoldfishChoice, ChoiceCounts> choices = [];
        var decisionsPerGame = new int[gameCount];
        int gameIndex = 0;
        foreach (Game game in games)
        {
            decisionsPerGame[gameIndex++] = game.Decisions;
            foreach (var (choice, decisions) in game.LegalDecisions)
            {
                var counts = choices.GetValueOrDefault(choice) ?? new ChoiceCounts(0, 0, empty, empty);
                choices[choice] = counts with { LegalGames = counts.LegalGames + 1, LegalDecisions = counts.LegalDecisions + decisions };
            }

            if (game.Sample is not { } sample)
            {
                continue;
            }

            samples = samples.Add(sample.WinChanged, sample.SpeedChanged);
            GoldfishChoice forcedChoice = sample.Forced;
            GoldfishChoice defaultChoice = sample.Default;
            var forced = choices[forcedChoice];
            choices[forcedChoice] = forced with
            {
                Forced = forced.Forced.Add(sample.WinChanged, sample.SpeedChanged),
                Samples = forced.Samples.Add(sample.WinChanged, sample.SpeedChanged),
            };
            if (defaultChoice != forcedChoice)
            {
                var counts = choices[defaultChoice];
                choices[defaultChoice] = counts with { Samples = counts.Samples.Add(sample.WinChanged, sample.SpeedChanged) };
            }
        }

        return new Result(gameCount, samples.Samples, decisionsPerGame, samples, choices);
    }
}
