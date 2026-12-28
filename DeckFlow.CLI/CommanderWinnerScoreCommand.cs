using System.CommandLine;
using System.CommandLine.Invocation;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DeckFlow.Core.Parsing;

namespace DeckFlow.CLI;

internal static class CommanderWinnerScoreCommand
{
    private const int SeatCount = 4;
    private const decimal UniformProbability = 0.25m;
    private const decimal UniformBrier = 0.75m;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    internal static Command Create(TextWriter stdout, TextWriter stderr)
    {
        var command = new Command("score-commander-winners", "Score a saved Commander forecast against reviewed winners.");
        var manifest = new Option<FileInfo>("--manifest", "Reviewed-games manifest with frozen deck snapshots.") { IsRequired = true };
        var forecast = new Option<FileInfo>("--forecast", "Saved winner forecast JSON.") { IsRequired = true };
        command.AddOption(manifest);
        command.AddOption(forecast);
        command.SetHandler(async (InvocationContext invocation) =>
        {
            invocation.ExitCode = await RunAsync(
                invocation.ParseResult.GetValueForOption(manifest)!,
                invocation.ParseResult.GetValueForOption(forecast)!,
                stdout, stderr, invocation.GetCancellationToken()).ConfigureAwait(false);
        });
        return command;
    }

    private static async Task<int> RunAsync(
        FileInfo manifestFile, FileInfo forecastFile, TextWriter output, TextWriter error, CancellationToken cancellationToken)
    {
        try
        {
            var manifest = await ReadAsync<ReviewedManifest>(manifestFile, cancellationToken).ConfigureAwait(false);
            var forecast = await ReadAsync<Forecast>(forecastFile, cancellationToken).ConfigureAwait(false);
            var result = await ScoreAsync(manifest, forecast, manifestFile.DirectoryName!, cancellationToken).ConfigureAwait(false);
            await output.WriteLineAsync(JsonSerializer.Serialize(result, JsonOptions)).ConfigureAwait(false);
            return 0;
        }
        catch (Exception ex) when (ex is InvalidDataException or JsonException or IOException or UnauthorizedAccessException or ArgumentException or DeckParseException)
        {
            await error.WriteLineAsync($"Winner scoring failed: {ex.Message}").ConfigureAwait(false);
            return 1;
        }
    }

    private static async Task<T> ReadAsync<T>(FileInfo file, CancellationToken cancellationToken)
    {
        await using var stream = file.OpenRead();
        return await JsonSerializer.DeserializeAsync<T>(stream, JsonOptions, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidDataException($"{file.Name} does not contain a JSON object.");
    }

    private static async Task<Report> ScoreAsync(
        ReviewedManifest manifest, Forecast forecast, string manifestDirectory, CancellationToken cancellationToken)
    {
        Require(manifest.Games is { Length: > 0 }, "The manifest must contain at least one reviewed game.");
        Require(forecast.GamesPerEpisode is > 0, "The forecast must declare a positive gamesPerEpisode.");
        int seed = forecast.Seed ?? throw new InvalidDataException("The forecast must declare a seed.");
        string engine = Digest(forecast.EngineSha256, "forecast engine");
        var forecasts = new Dictionary<string, ForecastEpisode>(StringComparer.Ordinal);
        foreach (var episode in forecast.Episodes ?? [])
        {
            string id = Required(episode?.Episode, "forecast episode ID");
            Require(forecasts.TryAdd(id, episode!), $"Duplicate forecast episode '{id}'.");
        }

        var cases = new List<CaseScore>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var game in manifest.Games!)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string id = Required(game?.VideoId, "reviewed video ID");
            Require(seen.Add(id), $"Duplicate reviewed video '{id}'.");
            if (!forecasts.TryGetValue(id, out var episode))
            {
                throw new InvalidDataException($"No forecast for reviewed video '{id}'.");
            }

            cases.Add(await ScoreCaseAsync(game!, episode, id, manifestDirectory, forecast.GamesPerEpisode!.Value, cancellationToken)
                .ConfigureAwait(false));
        }
        Require(cases.Count == forecasts.Count, "Forecast episodes must match the reviewed video IDs exactly.");

        var mean = new Values(cases.Average(c => c.Brier.Default), UniformBrier, cases.Average(c => c.Brier.HalfBlend));
        return new Report(seed, engine, cases.Count, cases.Sum(c => (long)c.DecisiveSimulations + c.NoWinner),
            cases.Sum(c => (long)c.NoWinner), mean, cases.Count(c => c.DefaultLeaders.Contains(c.Winner)), cases);
    }

    private static async Task<CaseScore> ScoreCaseAsync(
        ReviewedGame game, ForecastEpisode episode, string id, string manifestDirectory, int trials, CancellationToken cancellationToken)
    {
        Require(game.WinnerReviewed && game.EligibleForCalibration != false, $"Video '{id}' is not reviewed for winner scoring.");
        string winner = Required(game.Winner, $"winner for '{id}'");
        Require(episode.ObservedWinner == winner, $"Forecast winner disagrees with the reviewed winner for '{id}'.");
        var decks = await VerifyDecksAsync(game.Players, id, manifestDirectory, cancellationToken).ConfigureAwait(false);
        Require(decks.ContainsKey(winner), $"Reviewed winner '{winner}' is outside the lineup for '{id}'.");
        var order = ValidateForecastDecks(episode.DeckInputs, id, decks);
        var listedPilots = episode.ListedPilots;
        if (listedPilots.ValueKind != JsonValueKind.Undefined)
        {
            Require(listedPilots.ValueKind == JsonValueKind.Array && listedPilots.GetArrayLength() == order.Count
                && Enumerable.Range(0, order.Count).All(index => listedPilots[index].ValueKind == JsonValueKind.String
                    && listedPilots[index].GetString() == order[index]),
                $"Forecast listedPilots disagrees with deckInputs order for '{id}'.");
        }
        ValidateOptionalIndex(episode.ObservedWinnerDeckIndex, winner, order, $"observedWinnerDeckIndex for '{id}'");

        Require(episode.DeckForecasts is { Length: SeatCount }, $"Video '{id}' must forecast exactly four pilots.");
        var wins = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var prediction in episode.DeckForecasts!)
        {
            string player = Required(prediction?.Player, $"forecast pilot in '{id}'");
            Require(decks.ContainsKey(player), $"Unexpected forecast pilot '{player}' in '{id}'.");
            ValidateOptionalIndex(prediction!.DeckIndex, player, order, $"deckIndex for '{player}' in '{id}'");
            Require(prediction.Wins is >= 0, $"Invalid win count for '{player}' in '{id}'.");
            Require(wins.TryAdd(player, prediction.Wins!.Value), $"Duplicate forecast pilot '{player}' in '{id}'.");
        }

        long decisive = wins.Values.Sum(value => (long)value);
        Require(episode.SimulatedGames == trials && episode.DecisiveGames == decisive && decisive > 0
            && episode.NoWinner is >= 0 && decisive + episode.NoWinner == trials,
            $"Simulation counts disagree for '{id}' or there is no decisive trial.");

        int mostWins = wins.Values.Max();
        decimal defaultBrier = 0m;
        decimal blendBrier = 0m;
        foreach (var (player, count) in wins)
        {
            decimal actual = player == winner ? 1m : 0m;
            decimal probability = (decimal)count / decisive;
            decimal defaultError = probability - actual;
            decimal blendError = Blend(probability) - actual;
            defaultBrier += defaultError * defaultError;
            blendBrier += blendError * blendError;
        }

        decimal winnerProbability = (decimal)wins[winner] / decisive;
        return new CaseScore(id, game.Title ?? episode.Title ?? id, game.PublicationDate, winner,
            wins.Where(pair => pair.Value == mostWins).Select(pair => pair.Key).ToArray(),
            wins, (int)decisive, episode.NoWinner!.Value,
            new Values(winnerProbability, UniformProbability, Blend(winnerProbability)),
            new Values(defaultBrier, UniformBrier, blendBrier));
    }

    private static async Task<Dictionary<string, string>> VerifyDecksAsync(
        ReviewedPlayer?[]? lineup, string id, string manifestDirectory, CancellationToken cancellationToken)
    {
        Require(lineup is { Length: SeatCount }, $"Video '{id}' must have exactly four reviewed pilots.");
        var decks = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in lineup!)
        {
            string player = Required(entry?.Player, $"reviewed pilot in '{id}'");
            Require(entry?.CountedCards == 100, $"Pilot '{player}' in '{id}' does not have a 100-card snapshot.");
            string expected = Digest(entry!.CurrentExportSha256, $"reviewed deck for '{player}' in '{id}'");
            Require(decks.TryAdd(player, expected), $"Duplicate reviewed pilot '{player}' in '{id}'.");
            string path = Path.GetFullPath(Required(entry.CurrentExport, $"snapshot for '{player}' in '{id}'"), manifestDirectory);
            byte[] snapshot = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
            string actual = Convert.ToHexString(SHA256.HashData(snapshot));
            Require(string.Equals(expected, actual, StringComparison.OrdinalIgnoreCase),
                $"Snapshot SHA-256 mismatch for '{player}' in '{id}'.");

            using var reader = new StreamReader(new MemoryStream(snapshot), Encoding.UTF8);
            var entries = new MoxfieldParser().ParseText(reader.ReadToEnd());
            var commanders = entries.Where(card => card.Board == "commander").ToArray();
            Require(commanders.Length is 1 or 2 && commanders.All(card => card.Quantity == 1),
                $"Snapshot for '{player}' in '{id}' must contain one or two commander entries with one copy each.");
            long count = entries.Where(card => card.Board is "commander" or "mainboard").Sum(card => (long)card.Quantity);
            Require(count == 100, $"Snapshot for '{player}' in '{id}' contains {count} Commander and mainboard cards. Expected 100.");
        }
        return decks;
    }

    private static IReadOnlyList<string> ValidateForecastDecks(
        ForecastDeck?[]? inputs, string id, Dictionary<string, string> decks)
    {
        Require(inputs is { Length: SeatCount }, $"Video '{id}' must have exactly four forecast deck inputs.");
        var order = new List<string>(SeatCount);
        foreach (var input in inputs!)
        {
            string player = Required(input?.Player, $"forecast deck pilot in '{id}'");
            Require(!order.Contains(player), $"Duplicate forecast deck pilot '{player}' in '{id}'.");
            string hash = Digest(input!.Sha256, $"forecast deck for '{player}' in '{id}'");
            Require(decks.TryGetValue(player, out var expected) && string.Equals(expected, hash, StringComparison.OrdinalIgnoreCase),
                $"Forecast deck SHA-256 disagrees for '{player}' in '{id}'.");
            order.Add(player);
        }
        return order;
    }

    private static void ValidateOptionalIndex(JsonElement ordinal, string player, IReadOnlyList<string> order, string label)
    {
        if (ordinal.ValueKind != JsonValueKind.Undefined)
        {
            Require(ordinal.ValueKind == JsonValueKind.Number && ordinal.TryGetInt32(out int index)
                && index >= 0 && index < order.Count && order[index] == player,
                $"Forecast {label} disagrees with deckInputs order.");
        }
    }

    private static decimal Blend(decimal probability) => (probability + UniformProbability) / 2;

    private static string Required(string? value, string label) =>
        !string.IsNullOrWhiteSpace(value) ? value : throw new InvalidDataException($"Missing {label}.");

    private static string Digest(string? value, string label) =>
        value is { Length: 64 } && value.All(Uri.IsHexDigit)
            ? value.ToLowerInvariant()
            : throw new InvalidDataException($"Invalid SHA-256 for {label}.");

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidDataException(message);
        }
    }

    private sealed record ReviewedManifest(ReviewedGame?[]? Games);

    private sealed record ReviewedGame(
        string? VideoId, string? Title, string? PublicationDate, string? Winner,
        bool WinnerReviewed, bool? EligibleForCalibration, ReviewedPlayer?[]? Players);

    private sealed record ReviewedPlayer(string? Player, string? CurrentExport, string? CurrentExportSha256, int? CountedCards);

    private sealed record Forecast(int? Seed, string? EngineSha256, int? GamesPerEpisode, ForecastEpisode?[]? Episodes);

    private sealed record ForecastEpisode(
        string? Episode, string? Title, string? ObservedWinner, int? SimulatedGames, int? DecisiveGames, int? NoWinner,
        ForecastDeck?[]? DeckInputs, ForecastWins?[]? DeckForecasts, JsonElement ListedPilots, JsonElement ObservedWinnerDeckIndex);

    private sealed record ForecastDeck(string? Player, string? Sha256);

    private sealed record ForecastWins(string? Player, int? Wins, JsonElement DeckIndex);

    private sealed record Values(decimal Default, decimal Uniform, decimal HalfBlend);

    private sealed record CaseScore(
        string VideoId, string Title, string? PublicationDate, string Winner, IReadOnlyList<string> DefaultLeaders,
        IReadOnlyDictionary<string, int> WinsByPlayer, int DecisiveSimulations, int NoWinner,
        Values ObservedWinnerProbability, Values Brier);

    private sealed record Report(
        int Seed, string EngineSha256, int CaseCount, long Simulations, long NoWinner, Values MeanBrier,
        int DefaultLeadersMatchingWinner, IReadOnlyList<CaseScore> Cases);
}
