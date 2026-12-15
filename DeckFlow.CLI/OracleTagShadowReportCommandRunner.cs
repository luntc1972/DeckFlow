using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using DeckFlow.CLI.ScryfallBulk;
using DeckFlow.Core.Commander;
using DeckFlow.Core.Manabase;
using DeckFlow.Core.OracleTags;
using DeckFlow.Web.Services.CutLab;
using Microsoft.Extensions.DependencyInjection;

namespace DeckFlow.CLI;

internal static class OracleTagShadowReportCommandRunner
{
    internal const string Limitation = "Hand roles are single-card CutLabRoleAssigner.AssignRoles output in cEDH mode; pool-aware passes (CutLabEnablersPass, CutLabTokenRampPass, CutLabComboWinconPass) and crowd categories are excluded.";

    public static async Task<int> RunAsync(string indexPath, string? mapPath, string staplesPath,
        string outputDirectory, string cacheDirectory, bool refresh, int examples)
    {
        var services = new ServiceCollection();
        services.AddScryfallBulkPipeline();
        using var provider = services.BuildServiceProvider();
        return await RunAsync(indexPath, mapPath, staplesPath, outputDirectory, cacheDirectory, refresh,
            examples, provider.GetRequiredService<IScryfallBulkDataClient>(), Console.Out, Console.Error,
            CancellationToken.None);
    }

    internal static async Task<int> RunAsync(string indexPath, string? mapPath, string staplesPath,
        string outputDirectory, string cacheDirectory, bool refresh, int examples,
        IScryfallBulkDataClient client, TextWriter stdout, TextWriter stderr, CancellationToken cancellationToken)
    {
        if (examples < 0 || new[] { indexPath, staplesPath, outputDirectory, cacheDirectory }.Any(string.IsNullOrWhiteSpace)
            || mapPath is not null && string.IsNullOrWhiteSpace(mapPath))
        {
            stderr.WriteLine("Paths must be nonempty and --examples must be nonnegative.");
            return 1;
        }

        string markdown;
        string csv;
        try
        {
            var provider = new OracleTagRoleIndexProvider(indexPath);
            if (provider.LoadStatus != OracleTagRoleIndexLoadStatus.Loaded)
            {
                stderr.WriteLine($"Oracle tag role index unavailable: {provider.LoadStatus}.");
                return 2;
            }
            mapPath ??= Path.Combine(Path.GetDirectoryName(indexPath) ?? ".", "tag-role-map.json");
            var map = OracleTagRoleMap.Parse(await File.ReadAllTextAsync(mapPath, cancellationToken));
            var index = provider.Index!;
            if (index.MapVersion != map.Version)
            {
                stderr.WriteLine($"Index map version {index.MapVersion} differs from map version {map.Version}.");
                return 2;
            }

            var mapped = map.Entries.Select(entry => entry.RoleKey).Distinct(StringComparer.Ordinal).ToArray();
            if (mapped.Any(role => !CutLabRoleKeys.Scorable.Contains(role)))
            {
                stderr.WriteLine("Role map contains an invalid role key.");
                return 2;
            }
            var staples = await ReadStaplesAsync(staplesPath, cancellationToken);
            var (path, entry) = await ScryfallBulkCache.EnsureAsync(client, "oracle_cards", cacheDirectory,
                refresh, cancellationToken);
            var commanderCards = new List<OracleTagShadowCard>();
            var stapleCards = new List<OracleTagShadowCard>();
            var bulkCount = 0;
            await using (var file = File.OpenRead(path))
            await using (var gzip = new GZipStream(file, CompressionMode.Decompress))
            using (var reader = new StreamReader(gzip))
            {
                while (await reader.ReadLineAsync(cancellationToken) is { } line)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    var data = JsonSerializer.Deserialize<ScryfallCardData>(line)
                        ?? throw new FormatException("Bulk line must contain a card.");
                    var projection = JsonSerializer.Deserialize<CardProjection>(line)
                        ?? throw new FormatException("Bulk line must contain card report fields.");
                    if (!Guid.TryParse(data.OracleId, out var oracleId))
                        throw new FormatException($"Invalid oracle_id for {projection.Name}.");
                    bulkCount++;
                    var status = projection.Legalities?.GetValueOrDefault("commander");
                    var banStatus = string.IsNullOrEmpty(projection.Name)
                        ? CommanderBanStatus.Defer
                        : CommanderBanResolver.Default.Resolve(projection.Name, upstreamCommanderStatus: status).Status;
                    var legal = banStatus switch
                    {
                        CommanderBanStatus.Banned => false,
                        CommanderBanStatus.Legal => true,
                        _ => status == "legal",
                    };
                    var staple = staples.Contains(projection.Name);
                    if (!legal && !staple) continue;
                    var card = new OracleTagShadowCard(oracleId, projection.Name, projection.EdhrecRank,
                        ScryfallCardFactMapper.ToCardFact(data, 1));
                    if (legal) commanderCards.Add(card);
                    if (staple) stapleCards.Add(card);
                }
            }

            var slices = new[]
            {
                (Name: "Commander-legal", Result: OracleTagShadowComparer.Compare(commanderCards, provider.GetRoles, mapped)),
                (Name: "cEDH staples", Result: OracleTagShadowComparer.Compare(stapleCards, provider.GetRoles, mapped)),
            };
            (markdown, csv) = Render(slices, entry.UpdatedAt, map.Version, bulkCount, examples);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
            or JsonException or FormatException or InvalidOperationException or OracleTagMapException or HttpRequestException)
        {
            stderr.WriteLine(exception.Message);
            return 2;
        }

        cancellationToken.ThrowIfCancellationRequested();
        Directory.CreateDirectory(outputDirectory);
        SnapshotFileWriter.WriteLfFile(Path.Combine(outputDirectory, "report.md"), markdown);
        SnapshotFileWriter.WriteLfFile(Path.Combine(outputDirectory, "disagreements.csv"), csv);
        stdout.WriteLine($"Wrote oracle tag shadow report to {outputDirectory}.");
        return 0;
    }

    private static async Task<HashSet<string>> ReadStaplesAsync(string path, CancellationToken cancellationToken)
    {
        using var document = JsonDocument.Parse(await File.ReadAllTextAsync(path, cancellationToken));
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var commander in document.RootElement.GetProperty("commanders").EnumerateArray())
            foreach (var staple in commander.GetProperty("staples").EnumerateArray())
                if (staple.GetString() is { } name && !string.IsNullOrWhiteSpace(name)) names.Add(name);
        return names;
    }

    private static (string Markdown, string Csv) Render(
        IReadOnlyList<(string Name, OracleTagShadowComparison Result)> slices, string updatedAt, int version, int bulkCount, int examples)
    {
        var md = new StringBuilder();
        md.AppendLine("# Oracle tag shadow report");
        md.AppendLine($"Generated: {DateTimeOffset.UtcNow:yyyy-MM-dd}");
        md.AppendLine($"Bulk updated_at: {updatedAt}");
        md.AppendLine($"Map version: {version}");
        md.AppendLine($"Bulk cards: {bulkCount}");
        md.AppendLine();
        md.AppendLine(Limitation);
        var csv = new StringBuilder("slice,role,bucket,oracle_id,name,edhrec_rank\n");
        foreach (var (name, result) in slices)
        {
            md.AppendLine();
            md.AppendLine($"## {name}");
            md.AppendLine($"Cards: {result.CardCount}");
            md.AppendLine();
            md.AppendLine("| role | both | hand-only | tag-only | agreement % |");
            md.AppendLine("| --- | ---: | ---: | ---: | ---: |");
            foreach (var role in result.Roles)
                md.AppendLine(FormattableString.Invariant($"| {role.Role} | {role.Both} | {role.HandOnly} | {role.TagOnly} | {role.Agreement * 100:0.00}% |"));
            md.AppendLine();
            md.AppendLine($"Unmapped roles (not scored): {string.Join(", ", result.UnmappedRoles)}");
            md.AppendLine($"Cards with no mapped tag roles: {result.NoMappedTagRoles}");
            foreach (var role in result.Roles)
            {
                foreach (var (bucket, disagreements) in new[]
                {
                    ("hand-only", role.HandOnlyDisagreements),
                    ("tag-only", role.TagOnlyDisagreements)
                })
                {
                    md.AppendLine();
                    md.AppendLine($"### {role.Role}: {bucket}");
                    if (examples == 0 || disagreements.Count == 0) md.AppendLine("None.");
                    foreach (var card in disagreements.Take(examples))
                    {
                        var rank = FormatRank(card);
                        md.AppendLine($"- {MarkdownName(card.Name)} ({card.OracleId}; EDHREC rank: {(rank.Length == 0 ? "unknown" : rank)})");
                    }
                    foreach (var card in disagreements)
                    {
                        var rank = FormatRank(card);
                        csv.AppendJoin(',', new[]
                        {
                            CsvField(name), CsvField(role.Role), CsvField(bucket),
                            card.OracleId.ToString(), CsvField(card.Name), rank
                        });
                        csv.Append('\n');
                    }
                }
            }
        }
        return (md.ToString(), csv.ToString());
    }

    private static string FormatRank(OracleTagShadowCard card) =>
        card.EdhrecRank?.ToString(CultureInfo.InvariantCulture) ?? "";

    private static string CsvField(string value)
    {
        // Why: card names are attacker-influenced; a leading =,+,-,@, tab, or carriage return can execute as a formula
        // when the CSV opens in Excel/Sheets, so neutralize with a quote prefix.
        var guarded = value.Length > 0 && value[0] is '=' or '+' or '-' or '@' or '\t' or '\r'
            ? "'" + value
            : value;
        return guarded.IndexOfAny([',', '"', '\r', '\n']) < 0
            ? guarded : "\"" + guarded.Replace("\"", "\"\"") + "\"";
    }

    private static string MarkdownName(string name) => name.Replace("\\", "\\\\")
        .Replace("[", "\\[").Replace("]", "\\]").Replace("*", "\\*").Replace("_", "\\_")
        .Replace("`", "\\`").Replace("\r", " ").Replace("\n", " ");

    private sealed record CardProjection(
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("edhrec_rank")] int? EdhrecRank,
        [property: JsonPropertyName("legalities")] Dictionary<string, string>? Legalities);
}
