using System.Globalization;
using System.Text;
using System.Text.Json;
using DeckFlow.CLI.ScryfallBulk;
using DeckFlow.Core.CutLab;
using DeckFlow.Core.Manabase;
using DeckFlow.Core.OracleTags;
using DeckFlow.Web.Services.CutLab;
using Microsoft.Extensions.DependencyInjection;

namespace DeckFlow.CLI;

internal static class OracleTagShadowReportCommandRunner
{
    internal const string Limitation = "Hand roles are single-card CutLabRoleAssigner.AssignRoles output in cEDH mode; pool-aware passes (CutLabEnablersPass, CutLabTokenRampPass, CutLabComboWinconPass) and crowd categories are excluded.";

    public static async Task<int> RunAsync(string indexPath, string? mapPath, string staplesPath,
        string outputDirectory, string cacheDirectory, bool refresh, int examples, bool offline = false)
    {
        var services = new ServiceCollection();
        services.AddScryfallBulkPipeline();
        using var provider = services.BuildServiceProvider();
        return await RunAsync(indexPath, mapPath, staplesPath, outputDirectory, cacheDirectory, refresh,
            examples, provider.GetRequiredService<IScryfallBulkDataClient>(), Console.Out, Console.Error,
            CancellationToken.None, offline);
    }

    internal static async Task<int> RunAsync(string indexPath, string? mapPath, string staplesPath,
        string outputDirectory, string cacheDirectory, bool refresh, int examples,
        IScryfallBulkDataClient client, TextWriter stdout, TextWriter stderr, CancellationToken cancellationToken, bool offline = false)
    {
        if (examples < 0 || new[] { indexPath, staplesPath, outputDirectory, cacheDirectory }.Any(string.IsNullOrWhiteSpace)
            || mapPath is not null && string.IsNullOrWhiteSpace(mapPath))
        {
            stderr.WriteLine("Paths must be nonempty and --examples must be nonnegative.");
            return 1;
        }

        string markdown;
        string csv;
        string sample;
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
                stderr.WriteLine($"Index map version {index.MapVersion} differs from map version {map.Version}. Rebuild the index.");
                return 2;
            }

            string tagPath;
            string tagsUpdatedAt;
            try
            {
                (tagPath, tagsUpdatedAt) = await ScryfallBulkCache.ReadCachedAsync("oracle_tags", cacheDirectory, cancellationToken);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or FormatException)
            {
                stderr.WriteLine($"{exception.Message} Rebuild the index.");
                return 2;
            }

            if (!string.Equals(tagsUpdatedAt, index.SourceUpdatedAt, StringComparison.Ordinal))
            {
                stderr.WriteLine("Cached oracle_tags updated_at differs from index sourceUpdatedAt. Rebuild the index.");
                return 2;
            }

            List<OracleCardBulkReader.Card>? cachedCards = null;
            Dictionary<Guid, OracleTagCardFacts>? cardFacts = null;
            var cardsUpdatedAt = "";
            if (map.RoleFilters.Count > 0)
            {
                var (cardsPath, updatedAt) = await ScryfallBulkCache.GetAsync(client, "oracle_cards",
                    cacheDirectory, refresh, offline, cancellationToken);
                cardsUpdatedAt = updatedAt;
                cachedCards = [];
                cardFacts = [];
                await foreach (var card in OracleCardBulkReader.ReadAsync(cardsPath, cancellationToken))
                {
                    cachedCards.Add(card);
                    foreach (var facts in card.AllFacts())
                    {
                        cardFacts[facts.OracleId] = facts;
                    }
                }
            }

            var tags = OracleTagBulkParser.ParseGzipFile(tagPath);
            var attribution = OracleTagRoleIndexBuilder.BuildAttribution(tags, map, CutLabRoleKeys.Scorable, cardFacts);
            if (attribution.Sources.Count != index.Roles.Count || index.Roles.Any(card =>
                    !attribution.Sources.TryGetValue(card.Key, out var roles) ||
                    !roles.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(card.Value)))
            {
                stderr.WriteLine("Recomputed oracle tag roles differ from the index. Rebuild the index.");
                return 2;
            }

            var slugs = tags.ToDictionary(tag => tag.Id, tag => tag.Slug);
            var mapped = map.GetMappedRoles();
            var staples = await ReadStaplesAsync(staplesPath, cancellationToken);
            var commanderCards = new List<OracleTagShadowCard>();
            var stapleCards = new List<OracleTagShadowCard>();
            var bulkCount = 0;

            void AddCard(OracleCardBulkReader.Card bulkCard)
            {
                bulkCount++;
                var staple = staples.Contains(bulkCard.Name);
                if (!bulkCard.CommanderLegal && !staple) return;

                var data = bulkCard.Data;
                var card = new OracleTagShadowCard(bulkCard.OracleId, bulkCard.Name, bulkCard.EdhrecRank,
                    ScryfallCardFactMapper.ToCardFact(data, 1))
                {
                    TypeLine = data.TypeLine ?? string.Join("\n//\n", data.CardFaces?.Select(face => face.TypeLine) ?? []),
                    OracleText = data.OracleText ?? string.Join("\n//\n", data.CardFaces?.Select(face => face.OracleText) ?? [])
                };
                if (bulkCard.CommanderLegal) commanderCards.Add(card);
                if (staple) stapleCards.Add(card);
            }

            if (cachedCards is not null)
            {
                foreach (var card in cachedCards) AddCard(card);
            }
            else
            {
                var (cardsPath, updatedAt) = await ScryfallBulkCache.GetAsync(client, "oracle_cards", cacheDirectory,
                    refresh, offline, cancellationToken);
                cardsUpdatedAt = updatedAt;
                await foreach (var card in OracleCardBulkReader.ReadAsync(cardsPath, cancellationToken))
                {
                    AddCard(card);
                }
            }

            var slices = new[]
            {
                (Name: "Commander-legal", Result: OracleTagShadowComparer.Compare(commanderCards, provider.GetRoles, mapped)),
                (Name: "cEDH staples", Result: OracleTagShadowComparer.Compare(stapleCards, provider.GetRoles, mapped)),
            };
            (markdown, csv, sample) = Render(slices, attribution, slugs, cardsUpdatedAt, tagsUpdatedAt,
                map, commanderCards.Select(card => card.OracleId).ToHashSet(), bulkCount, examples);
        }
        catch (Exception exception) when (OracleTagCommandFailures.IsExpected(exception))
        {
            stderr.WriteLine(exception.Message);
            return 2;
        }

        cancellationToken.ThrowIfCancellationRequested();
        Directory.CreateDirectory(outputDirectory);
        SnapshotFileWriter.WriteLfFile(Path.Combine(outputDirectory, "report.md"), markdown);
        SnapshotFileWriter.WriteLfFile(Path.Combine(outputDirectory, "disagreements.csv"), csv);
        SnapshotFileWriter.WriteLfFile(Path.Combine(outputDirectory, "label-sample.csv"), sample);
        stdout.WriteLine($"Wrote oracle tag shadow report to {outputDirectory}.");
        return 0;
    }

    private static async Task<HashSet<string>> ReadStaplesAsync(string path, CancellationToken cancellationToken)
    {
        var json = await File.ReadAllTextAsync(path, cancellationToken);
        try
        {
            using var document = JsonDocument.Parse(json);
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var commander in document.RootElement.GetProperty("commanders").EnumerateArray())
                foreach (var staple in commander.GetProperty("staples").EnumerateArray())
                    if (staple.GetString() is { } name && !string.IsNullOrWhiteSpace(name)) names.Add(name);
            return names;
        }
        catch (Exception exception) when (OracleTagCommandFailures.IsInvalidJson(exception))
        {
            throw new FormatException($"Malformed staples JSON in {path}: {exception.Message}", exception);
        }
    }

    private static (string Markdown, string Csv, string Sample) Render(
        IReadOnlyList<(string Name, OracleTagShadowComparison Result)> slices, OracleTagRoleAttribution attribution,
        IReadOnlyDictionary<Guid, string> slugs, string cardsUpdatedAt, string tagsUpdatedAt,
        OracleTagRoleMap map, IReadOnlySet<Guid> commanderIds, int bulkCount, int examples)
    {
        var md = new StringBuilder();
        md.AppendLine("# Oracle tag shadow report");
        md.AppendLine($"Generated: {DateTimeOffset.UtcNow:yyyy-MM-dd}");
        md.AppendLine($"Bulk updated_at: {cardsUpdatedAt} (oracle_cards)");
        md.AppendLine($"Oracle tags updated_at: {tagsUpdatedAt}");
        md.AppendLine($"Map version: {map.Version}");
        md.AppendLine($"Bulk cards: {bulkCount}");
        md.AppendLine();
        md.AppendLine(Limitation);
        if (map.RoleFilters.Count > 0)
        {
            var removedByFilter = attribution.FilteredRoles.ToLookup(item => item.Filter, StringComparer.Ordinal);
            md.AppendLine();
            md.AppendLine("## Role filters");
            md.AppendLine();
            md.AppendLine($"Cards missing facts for at least one filter-eligible role: {attribution.MissingCardFacts.Count}");
            md.AppendLine();
            md.AppendLine("| filter | card-roles removed (all cards) | card-roles removed (Commander-legal) |");
            md.AppendLine("| --- | ---: | ---: |");
            foreach (var filter in map.RoleFilters.Select(item => item.Filter).Distinct(StringComparer.Ordinal))
            {
                var removed = removedByFilter[filter];
                md.AppendLine($"| {filter} | {removed.Count()} | {removed.Count(item => commanderIds.Contains(item.OracleId))} |");
            }
        }

        var csv = new StringBuilder("slice,role,bucket,oracle_id,name,edhrec_rank,tag_sources\n");
        var sample = new StringBuilder("role,bucket,oracle_id,name,edhrec_rank,tag_sources,type_line,oracle_text,label,reason\n");

        IReadOnlyList<Guid?> Sources(OracleTagShadowCard card, string role) =>
            attribution.Sources.GetValueOrDefault(card.OracleId)?.GetValueOrDefault(role) ?? [];

        string SourceName(Guid? id) => id is Guid tagId ? slugs[tagId] : "override";

        string SourceCell(OracleTagShadowCard card, string role) =>
            string.Join(";", Sources(card, role).Select(SourceName).Order(StringComparer.Ordinal));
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
            md.AppendLine();
            md.AppendLine("### Attribution");
            md.AppendLine("| role | tag slug | tag id | both | tag-only |");
            md.AppendLine("| --- | --- | --- | ---: | ---: |");
            foreach (var role in result.Roles)
            {
                var counts = role.BothCards.SelectMany(card => Sources(card, role.Role).Select(id => (Id: id, Both: true)))
                    .Concat(role.TagOnlyDisagreements.SelectMany(card => Sources(card, role.Role).Select(id => (Id: id, Both: false))))
                    .GroupBy(source => source.Id)
                    .OrderBy(group => SourceName(group.Key), StringComparer.Ordinal).ThenBy(group => group.Key);
                foreach (var group in counts)
                {
                    var both = group.Count(source => source.Both);
                    var slug = MarkdownName(SourceName(group.Key)).Replace("|", "\\|");
                    md.AppendLine($"| {role.Role} | {slug} | {group.Key:D} | {both} | {group.Count() - both} |");
                }
            }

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
                        AppendCsvRow(csv, name, role.Role, bucket, card.OracleId.ToString("D"),
                            card.Name, FormatRank(card), SourceCell(card, role.Role));
                    }
                }
                if (name == "cEDH staples")
                {
                    foreach (var (bucket, cards) in new[]
                    {
                        ("tag-only", role.TagOnlyDisagreements.Take(40)),
                        ("hand-only", role.HandOnlyDisagreements.Take(20)),
                        ("both", role.BothCards.Take(10))
                    })
                    {
                        foreach (var card in cards)
                        {
                            AppendCsvRow(sample, role.Role, bucket, card.OracleId.ToString("D"),
                                card.Name, FormatRank(card), SourceCell(card, role.Role),
                                card.TypeLine, card.OracleText, "", "");
                        }
                    }
                }
            }
        }
        return (md.ToString(), csv.ToString(), sample.ToString());
    }

    private static void AppendCsvRow(StringBuilder csv, params string[] cells) =>
        csv.AppendJoin(',', cells.Select(CsvField)).Append('\n');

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
}
