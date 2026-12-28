using System.CommandLine;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using DeckFlow.CLI;
using DeckFlow.CLI.AgentTools;
using Xunit;

namespace DeckFlow.Core.Tests;

public sealed class CommanderWinnerScoreCommandTests
{
    [Fact]
    public async Task InvokeAsync_ReviewedWinner_ScoresThreeForecasts()
    {
        var result = await InvokeAsync();

        Assert.Equal(0, result.Exit);
        Assert.Empty(result.Error);
        using var document = JsonDocument.Parse(result.Output);
        var report = document.RootElement;
        Assert.Equal(1, report.GetProperty("caseCount").GetInt32());
        Assert.Equal(5, report.GetProperty("simulations").GetInt32());
        Assert.Equal(1, report.GetProperty("noWinner").GetInt32());
        Assert.Equal(42, report.GetProperty("seed").GetInt32());
        Assert.Equal(1, report.GetProperty("defaultLeadersMatchingWinner").GetInt32());

        var mean = report.GetProperty("meanBrier");
        Assert.Equal(0.125m, mean.GetProperty("default").GetDecimal());
        Assert.Equal(0.75m, mean.GetProperty("uniform").GetDecimal());
        Assert.Equal(0.34375m, mean.GetProperty("halfBlend").GetDecimal());

        var scored = report.GetProperty("cases")[0];
        Assert.Equal("A", scored.GetProperty("winner").GetString());
        Assert.Equal("A", scored.GetProperty("defaultLeaders")[0].GetString());
        Assert.Equal(4, scored.GetProperty("decisiveSimulations").GetInt32());
        var probabilities = scored.GetProperty("observedWinnerProbability");
        Assert.Equal(0.75m, probabilities.GetProperty("default").GetDecimal());
        Assert.Equal(0.25m, probabilities.GetProperty("uniform").GetDecimal());
        Assert.Equal(0.5m, probabilities.GetProperty("halfBlend").GetDecimal());
    }

    [Fact]
    public async Task InvokeAsync_OrdinalMetadataMatchesForecastDeckOrder_ScoresReviewedWinner()
    {
        var result = await InvokeAsync((_, forecast) =>
        {
            var episode = forecast["episodes"]![0]!;
            var inputs = episode["deckInputs"]!.AsArray();
            episode["deckInputs"] = new JsonArray(inputs.Reverse().Select(input => input!.DeepClone()).ToArray());
            episode["listedPilots"] = new JsonArray("D", "C", "B", "A");
            episode["observedWinnerDeckIndex"] = 3;
            var predictions = episode["deckForecasts"]!.AsArray();
            for (int i = 0; i < predictions.Count; i++)
            {
                predictions[i]!["deckIndex"] = 3 - i;
            }
        });

        Assert.Equal(0, result.Exit);
        Assert.Empty(result.Error);
        using var report = JsonDocument.Parse(result.Output);
        Assert.Equal("A", report.RootElement.GetProperty("cases")[0].GetProperty("winner").GetString());
    }

    [Theory]
    [InlineData("snapshotDigest", "Snapshot SHA-256 mismatch")]
    [InlineData("forecastDigest", "Forecast deck SHA-256 disagrees")]
    [InlineData("unreviewed", "not reviewed")]
    [InlineData("ineligible", "not reviewed")]
    [InlineData("counts", "Simulation counts disagree")]
    [InlineData("undecided", "no decisive trial")]
    [InlineData("duplicatePilot", "Duplicate forecast pilot")]
    [InlineData("wrongEpisode", "No forecast for reviewed video")]
    [InlineData("listedPilots", "listedPilots disagrees")]
    [InlineData("winnerIndexWrong", "observedWinnerDeckIndex")]
    [InlineData("winnerIndexOutside", "observedWinnerDeckIndex")]
    [InlineData("deckIndexWrong", "deckIndex for 'A'")]
    [InlineData("deckIndexOutside", "deckIndex for 'A'")]
    [InlineData("deckIndexNull", "deckIndex for 'A'")]
    public async Task InvokeAsync_InvalidEvidence_ReturnsFailureWithoutReport(string badField, string error)
    {
        var result = await InvokeAsync((manifest, forecast) =>
        {
            var game = manifest["games"]![0]!;
            var episode = forecast["episodes"]![0]!;
            switch (badField)
            {
                case "snapshotDigest": game["players"]![0]!["currentExportSha256"] = new string('0', 64); break;
                case "forecastDigest": episode["deckInputs"]![0]!["sha256"] = new string('0', 64); break;
                case "unreviewed": game["winnerReviewed"] = false; break;
                case "ineligible": game["eligibleForCalibration"] = false; break;
                case "counts": episode["noWinner"] = 2; break;
                case "undecided":
                    episode["noWinner"] = 5;
                    episode["decisiveGames"] = 0;
                    episode["deckForecasts"]![0]!["wins"] = 0;
                    episode["deckForecasts"]![1]!["wins"] = 0;
                    break;
                case "duplicatePilot": episode["deckForecasts"]![1]!["player"] = "A"; break;
                case "wrongEpisode":
                    episode["episode"] = "wrong-video";
                    break;
                case "listedPilots":
                    episode["listedPilots"] = new JsonArray("B", "A", "C", "D");
                    break;
                case "winnerIndexWrong":
                    episode["observedWinnerDeckIndex"] = 1;
                    break;
                case "winnerIndexOutside":
                    episode["observedWinnerDeckIndex"] = 4;
                    break;
                case "deckIndexWrong":
                    episode["deckForecasts"]![0]!["deckIndex"] = 2;
                    break;
                case "deckIndexOutside":
                    episode["deckForecasts"]![0]!["deckIndex"] = -1;
                    break;
                case "deckIndexNull":
                    episode["deckForecasts"]![0]!["deckIndex"] = null;
                    break;
            }
        });

        Assert.NotEqual(0, result.Exit);
        Assert.Empty(result.Output);
        Assert.Contains(error, result.Error);
    }

    [Fact]
    public async Task InvokeAsync_SnapshotHasFewerCardsThanDeclared_ReturnsFailureWithoutReport()
    {
        var result = await InvokeAsync(libraryCards: 98);

        Assert.NotEqual(0, result.Exit);
        Assert.Empty(result.Output);
        Assert.Contains("contains 99 Commander and mainboard cards", result.Error);
    }

    [Theory]
    [InlineData("", 100)]
    [InlineData("1 Isamaru, Hound of Konda\n1 Yoshimaru, Ever Faithful\n1 Rograkh, Son of Rohgahh", 97)]
    [InlineData("2 Isamaru, Hound of Konda", 98)]
    public async Task InvokeAsync_InvalidCommanderSection_ReturnsFailureWithoutReport(string commanders, int libraryCards)
    {
        var result = await InvokeAsync(libraryCards: libraryCards, commanders: commanders);

        Assert.NotEqual(0, result.Exit);
        Assert.Empty(result.Output);
        Assert.Contains("one or two commander entries with one copy each", result.Error);
    }

    [Fact]
    public async Task InvokeAsync_MalformedForecast_ReturnsFailureWithoutReport()
    {
        var result = await InvokeAsync(forecastText: "{");

        Assert.NotEqual(0, result.Exit);
        Assert.Empty(result.Output);
        Assert.StartsWith("Winner scoring failed:", result.Error);
    }

    private static async Task<(int Exit, string Output, string Error)> InvokeAsync(
        Action<JsonObject, JsonObject>? update = null, int libraryCards = 99, string? forecastText = null,
        string commanders = "1 Isamaru, Hound of Konda")
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var manifestDirectory = directory.CreateSubdirectory("manifests");
            var decksDirectory = directory.CreateSubdirectory("decks");
            var players = new JsonArray();
            var inputs = new JsonArray();
            var forecasts = new JsonArray();
            string[] names = ["A", "B", "C", "D"];
            int[] wins = [3, 1, 0, 0];
            for (int i = 0; i < names.Length; i++)
            {
                string pilot = names[i];
                string file = $"{pilot}.txt";
                string path = Path.Combine(decksDirectory.FullName, file);
                string commanderSection = commanders.Length == 0 ? string.Empty : $"Commander:\n{commanders}\n\n";
                await File.WriteAllTextAsync(path, $"{commanderSection}Mainboard:\n{libraryCards} Plains\n");
                string hash = Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(path)));
                players.Add(new JsonObject
                {
                    ["player"] = pilot,
                    ["currentExport"] = $"../decks/{file}",
                    ["currentExportSha256"] = hash,
                    ["countedCards"] = 100,
                });
                inputs.Add(new JsonObject { ["player"] = pilot, ["sha256"] = hash.ToLowerInvariant() });
                forecasts.Add(new JsonObject { ["player"] = pilot, ["wins"] = wins[i] });
            }

            var manifest = new JsonObject
            {
                ["games"] = new JsonArray(new JsonObject
                {
                    ["videoId"] = "sample-video",
                    ["winner"] = "A",
                    ["winnerReviewed"] = true,
                    ["players"] = players,
                }),
            };
            var forecast = new JsonObject
            {
                ["seed"] = 42,
                ["engineSha256"] = new string('e', 64),
                ["gamesPerEpisode"] = 5,
                ["episodes"] = new JsonArray(new JsonObject
                {
                    ["episode"] = "sample-video",
                    ["observedWinner"] = "A",
                    ["simulatedGames"] = 5,
                    ["decisiveGames"] = 4,
                    ["noWinner"] = 1,
                    ["deckInputs"] = inputs,
                    ["deckForecasts"] = forecasts,
                }),
            };
            update?.Invoke(manifest, forecast);
            string manifestPath = Path.Combine(manifestDirectory.FullName, "reviewed.json");
            string forecastPath = Path.Combine(directory.FullName, "forecasts.json");
            await File.WriteAllTextAsync(manifestPath, manifest.ToJsonString());
            await File.WriteAllTextAsync(forecastPath, forecastText ?? forecast.ToJsonString());

            using var output = new StringWriter();
            using var error = new StringWriter();
            var root = new RootCommand();
            root.AddCommand(CommanderWinnerScoreCommand.Create(output, error));
            int exit = await AgentToolCommandLine.InvokeAsync(root,
                ["score-commander-winners", "--manifest", manifestPath, "--forecast", forecastPath]);
            return (exit, output.ToString(), error.ToString());
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
