using DeckFlow.CLI.ScryfallBulk;
using DeckFlow.Core.OracleTags;
using Microsoft.Extensions.DependencyInjection;

namespace DeckFlow.CLI;

internal static class ScryfallOracleTagsCommandRunner
{
    internal static async Task<int> RunAsync(string outputDirectory, string cacheDirectory, bool refresh, bool offline)
    {
        var services = new ServiceCollection();
        services.AddScryfallBulkPipeline();
        using var provider = services.BuildServiceProvider();
        return await RunAsync(outputDirectory, cacheDirectory, refresh, offline,
            provider.GetRequiredService<IScryfallBulkDataClient>(), Console.Out, Console.Error, CancellationToken.None);
    }

    internal static async Task<int> RunAsync(string outputDirectory, string cacheDirectory, bool refresh, bool offline,
        IScryfallBulkDataClient client, TextWriter stdout, TextWriter stderr, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(outputDirectory) || string.IsNullOrWhiteSpace(cacheDirectory))
        {
            stderr.WriteLine("--output and --cache-dir must be non-empty directory paths.");
            return 1;
        }

        try
        {
            var (tagsPath, sourceUpdatedAt) = await ScryfallBulkCache.GetAsync(client, "oracle_tags",
                cacheDirectory, refresh, offline, cancellationToken);
            var tags = OracleTagBulkParser.ParseGzipFile(tagsPath);
            var (cardsPath, _) = await ScryfallBulkCache.GetAsync(client, "oracle_cards",
                cacheDirectory, refresh, offline, cancellationToken);
            var cardNames = new Dictionary<Guid, string>();
            await foreach (var card in OracleCardBulkReader.ReadAsync(cardsPath, cancellationToken))
            {
                foreach (var id in card.OracleIds) cardNames[id] = card.Name;
            }

            var index = OracleTagCardIndexBuilder.Build(tags, cardNames, DateTimeOffset.UtcNow, sourceUpdatedAt,
                out var droppedTagCount);
            var json = OracleTagCardIndexJson.Serialize(index);
            cancellationToken.ThrowIfCancellationRequested();
            Directory.CreateDirectory(outputDirectory);
            var latestPath = Path.Combine(outputDirectory, "latest.json");
            var temporaryPath = Path.Combine(outputDirectory, $"oracle-tags-{Guid.NewGuid():N}.tmp");
            try
            {
                SnapshotFileWriter.WriteLfFile(temporaryPath, json);
                File.Move(temporaryPath, latestPath, overwrite: true);
            }
            finally
            {
                File.Delete(temporaryPath);
            }

            stdout.WriteLine($"Wrote oracle tag card index to {latestPath}.");
            stdout.WriteLine($"Cards: {index.Cards.Count}. Tags kept: {tags.Count - droppedTagCount}. Tags dropped as noise: {droppedTagCount}.");
            return 0;
        }
        catch (Exception exception) when (OracleTagCommandFailures.IsExpected(exception) || exception is ArgumentException)
        {
            stderr.WriteLine(exception.Message);
            return 2;
        }
    }
}
