using System.Globalization;
using DeckFlow.CLI.ScryfallBulk;
using DeckFlow.Core.CutLab;
using DeckFlow.Core.OracleTags;
using DeckFlow.Web.Services.CutLab;
using Microsoft.Extensions.DependencyInjection;

namespace DeckFlow.CLI;

internal static class OracleTagIndexCommandRunner
{
    public static async Task<int> RunAsync(string? generated, string mapPath, string outputDirectory,
        string cacheDirectory, bool refresh, bool offline = false)
    {
        var services = new ServiceCollection();
        services.AddScryfallBulkPipeline();
        using var provider = services.BuildServiceProvider();
        return await RunAsync(generated, mapPath, outputDirectory, cacheDirectory, refresh,
            provider.GetRequiredService<IScryfallBulkDataClient>(), Console.Out, Console.Error, CancellationToken.None, offline);
    }

    internal static async Task<int> RunAsync(string? generated, string mapPath, string outputDirectory,
        string cacheDirectory, bool refresh, IScryfallBulkDataClient client, TextWriter stdout,
        TextWriter stderr, CancellationToken cancellationToken, bool offline = false)
    {
        if (!DateOnly.TryParseExact(generated, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out _))
        {
            stderr.WriteLine("--generated must be a date in YYYY-MM-DD format.");
            return 1;
        }

        if (!File.Exists(mapPath))
        {
            stderr.WriteLine($"Role map not found: {mapPath}");
            return 2;
        }

        string json;
        try
        {
            var map = OracleTagRoleMap.Parse(await File.ReadAllTextAsync(mapPath, cancellationToken));
            var roleOrder = CutLabRoleKeys.Scorable;
            var (path, updatedAt) = await ScryfallBulkCache.GetAsync(client, "oracle_tags",
                cacheDirectory, refresh, offline, cancellationToken);
            var tags = OracleTagBulkParser.ParseGzipFile(path);
            Dictionary<Guid, OracleTagCardFacts>? cardFacts = null;
            if (map.RoleFilters.Count > 0)
            {
                var (cardsPath, _) = await ScryfallBulkCache.GetAsync(client, "oracle_cards",
                    cacheDirectory, refresh, offline, cancellationToken);
                cardFacts = [];
                await foreach (var card in OracleCardBulkReader.ReadAsync(cardsPath, cancellationToken))
                {
                    foreach (var facts in card.AllFacts())
                    {
                        cardFacts[facts.OracleId] = facts;
                    }
                }
            }

            var index = OracleTagRoleIndexBuilder.Build(tags, map, roleOrder, generated!, updatedAt, cardFacts);
            json = OracleTagRoleIndexJson.Serialize(index);
        }
        catch (Exception exception) when (OracleTagCommandFailures.IsExpected(exception))
        {
            stderr.WriteLine(exception.Message);
            return 2;
        }

        Directory.CreateDirectory(outputDirectory);
        var latestPath = Path.Combine(outputDirectory, "latest.json");
        SnapshotFileWriter.WriteLfFile(latestPath, json);
        stdout.WriteLine($"Wrote oracle tag role index to {latestPath}.");
        return 0;
    }
}
