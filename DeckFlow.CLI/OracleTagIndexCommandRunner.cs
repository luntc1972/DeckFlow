using System.Globalization;
using System.Text.Json;
using DeckFlow.CLI.ScryfallBulk;
using DeckFlow.Core.OracleTags;
using DeckFlow.Web.Extensions;
using DeckFlow.Web.Services.CutLab;
using DeckFlow.Web.Services.Http;
using Microsoft.Extensions.DependencyInjection;

namespace DeckFlow.CLI;

internal static class OracleTagIndexCommandRunner
{
    public static async Task<int> RunAsync(string? generated, string mapPath, string outputDirectory,
        string cacheDirectory, bool refresh)
    {
        var services = new ServiceCollection();
        services.AddDeckFlowHttpClients();
        services.AddDeckFlowResiliencePipelines();
        services.AddScryfallBulkPipeline();
        services.AddSingleton<IScryfallBulkDataClient, ScryfallBulkDataClient>();
        using var provider = services.BuildServiceProvider();
        return await RunAsync(generated, mapPath, outputDirectory, cacheDirectory, refresh,
            provider.GetRequiredService<IScryfallBulkDataClient>(), Console.Out, Console.Error, CancellationToken.None);
    }

    internal static async Task<int> RunAsync(string? generated, string mapPath, string outputDirectory,
        string cacheDirectory, bool refresh, IScryfallBulkDataClient client, TextWriter stdout,
        TextWriter stderr, CancellationToken cancellationToken)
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
            var roleOrder = CutLabRoleKeys.Display.Where(role => role != CutLabRoleKeys.Residual).ToArray();
            var (path, entry) = await ScryfallBulkCache.EnsureAsync(client, "oracle_tags",
                cacheDirectory, refresh, cancellationToken);
            var tags = OracleTagBulkParser.ParseGzipFile(path);
            var index = OracleTagRoleIndexBuilder.Build(tags, map, roleOrder, generated!, entry.UpdatedAt);
            json = OracleTagRoleIndexJson.Serialize(index);
        }
        catch (Exception exception) when (exception is OracleTagMapException or JsonException or FormatException
            or IOException or UnauthorizedAccessException or InvalidOperationException or HttpRequestException)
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
