using System.CommandLine;
using DeckFlow.CLI.Agent;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Loading;
using DeckFlow.Core.Manabase;
using DeckFlow.Core.Models;
using DeckFlow.Core.Normalization;
using DeckFlow.Web.Models;
using DeckFlow.Web.Services;
using DeckFlow.Web.Services.Scryfall;
using Microsoft.Extensions.DependencyInjection;
using RestSharp;

namespace DeckFlow.CLI.AgentTools.Commands;

/// <summary>Drafts a run spec from a deck without opening a run.</summary>
internal static class DraftRunSpecTool
{
    private const string Commander = "commander";
    private const string Mainboard = "mainboard";

    internal static Command Create(AgentToolCommandContext context)
    {
        var command = new Command("draft-run-spec", "Draft an agent run spec from a deck source.");
        var deck = AgentToolOptions.Deck();
        var output = new Option<string>("--output", "Path for the new run-spec JSON file.") { IsRequired = true };
        command.AddOption(deck);
        command.AddOption(output);
        AgentToolCommands.Configure(command, context, (parsed, services, cancellationToken) => DraftAsync(
            AgentDeckInput.Parse(parsed.GetValueForOption(deck)!, context.Stdin), parsed.GetValueForOption(output)!,
            services, cancellationToken), requiresKnowledge: false, localOnly: true);
        return command;
    }

    private static async Task<AgentToolOutcome> DraftAsync(AgentDeckInput input, string output, IServiceProvider services,
        CancellationToken cancellationToken = default)
    {
        var isUrl = input.Source != DeckInputSource.PasteText;
        var source = isUrl ? input.Url : input.Text;
        var loaded = await services.GetRequiredService<IDeckEntryLoader>()
            .LoadFromSourceAsync(source, cancellationToken: cancellationToken);
        var boardKinds = BoardKinds(isUrl ? new Uri(input.Url) : null);
        var entries = loaded.Entries.Where(entry => entry.Board is Commander or Mainboard
            || boardKinds.Any(board => board.Zone == entry.Board)).ToArray();
        var warnings = AgentToolOutcome.WarningsFrom(loaded.FallbackNotice).ToList();
        var (ids, canonicalCards) = await ResolveAsync(entries, services.GetRequiredService<IScryfallRestClientFactory>(),
            cancellationToken);
        var unresolvedDeck = new List<string>();
        foreach (var group in entries.GroupBy(entry => CardNormalizer.Normalize(entry.Name)))
        {
            if (ids.ContainsKey(group.Key))
            {
                continue;
            }

            var name = group.First().Name;
            if (group.Any(entry => entry.Board is Commander or Mainboard))
            {
                unresolvedDeck.Add(name);
            }
            else
            {
                warnings.Add($"Unresolved board card omitted: {name}");
            }
        }

        if (unresolvedDeck.Count > 0)
        {
            return new AgentToolOutcome(null, null, warnings, $"Unresolved initial deck cards: {string.Join(", ", unresolvedDeck)}");
        }

        var initialDeck = entries.Where(entry => entry.Board is Commander or Mainboard)
            .GroupBy(entry => (Id: ids[CardNormalizer.Normalize(entry.Name)],
                Zone: entry.Board == Commander ? AgentZone.CommandZone : AgentZone.MainDeck))
            .Select(group => new AgentCardQuantity
            {
                CardId = group.Key.Id,
                Zone = group.Key.Zone,
                Quantity = group.Sum(entry => entry.Quantity)
            }).ToArray();
        var commanders = initialDeck.Where(entry => entry.Zone == AgentZone.CommandZone)
            .Select((entry, index) => new AgentCommanderSlot { CardId = entry.CardId, Slot = index + 1 }).ToArray();
        if (commanders.Length is < 1 or > 2 || initialDeck.Any(entry => entry.Quantity <= 0))
        {
            return new AgentToolOutcome(null, null, warnings,
                "The initial deck needs one or two distinct commanders and positive card quantities.");
        }

        var boards = BuildBoards(entries, boardKinds, ids, commanders, warnings);
        if (boards.Count == 0)
        {
            warnings.Add(loaded.IncludedBoardsUnavailable
                ? "No candidate boards: the fallback import did not provide boards."
                : entries.Any(entry => entry.Board is not (Commander or Mainboard))
                    ? "No candidate boards: no board cards remained after filtering."
                    : "No candidate boards: the deck source supplied no candidate board entries.");
        }

        var spec = new AgentCommandRunSpec
        {
            SchemaVersion = 1,
            Mode = AgentMode.Analyze,
            KnowledgeSource = AgentProvider.Local,
            ToolSettings = new()
            {
                Parameters = new Dictionary<string, string> { ["analyze.maxLineageDepth"] = "4" }
            },
            Commanders = commanders,
            InitialDeck = initialDeck,
            CanonicalCards = canonicalCards,
            CandidateBoards = boards.Count > 0 ? boards : null,
        };
        var path = Path.GetFullPath(output);
        await WriteDraftAsync(path, AgentCommandJson.SerializeDraft(spec), cancellationToken);
        return new AgentToolOutcome(new
        {
            Path = path,
            CandidateBoards = boards.Select(board => new { Kind = board.Kind.ToString(), Count = board.CardIds.Count }).ToArray(),
            OwnerSettings = new[]
            {
                "Review mode (Analyze) and knowledge source (Local).",
                "Set goals, constraints, tool settings (including bracket), pool mode, and any provider permissions.",
                "An omitted pool mode seals OriginalOnly, so candidates is refused with UnsupportedPool.",
                "With a pool that allows additions, the EDHREC source reports NotAuthorized unless you grant Edhrec permission."
            }
        }, null, warnings, null);
    }

    private static async Task<(Dictionary<string, Guid> Ids, Dictionary<Guid, AgentCommandRunSpec.CardIdentity> Cards)> ResolveAsync(
        IReadOnlyList<DeckEntry> entries, IScryfallRestClientFactory factory, CancellationToken cancellationToken = default)
    {
        var distinct = entries.GroupBy(entry => CardNormalizer.Normalize(entry.Name))
            .Select(group => group.FirstOrDefault(entry => PrintingKey(entry) is not null) ?? group.First()).ToArray();
        using var client = factory.Create();
        var resolved = await ScryfallCollectionResolver.ResolveCardsAsync(distinct, (request, token) =>
            ScryfallThrottle.ExecuteAsync(ScryfallEndpoint.Collection,
                ct => client.ExecuteAsync<ScryfallCollectionResponse>(request, ct), token),
            "agent run-spec drafting", cancellationToken);
        var cardsByPrinting = resolved.ToLookup(card => ScryfallCardNameIndex.PrintingKey(card.SetCode, card.CollectorNumber));
        var cardsByName = resolved.ToLookup(card => CardNormalizer.Normalize(card.Name));
        var ids = new Dictionary<string, Guid>(StringComparer.Ordinal);
        var canonicalIds = new Dictionary<string, Guid>(StringComparer.Ordinal);
        var cards = new Dictionary<Guid, AgentCommandRunSpec.CardIdentity>();
        foreach (var entry in distinct)
        {
            var sourceName = CardNormalizer.Normalize(entry.Name);
            var card = (PrintingKey(entry) is { } printing ? cardsByPrinting[printing].FirstOrDefault() : null)
                ?? cardsByName[sourceName].FirstOrDefault();
            if (card is null || !Guid.TryParse(card.Id, out var id) || id == Guid.Empty)
            {
                continue;
            }

            var name = CardNormalizer.Normalize(card.Name);
            if (string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            if (canonicalIds.TryAdd(name, id))
            {
                cards.Add(id, new AgentCommandRunSpec.CardIdentity { Name = card.Name });
            }

            ids.Add(sourceName, canonicalIds[name]);
        }

        return (ids, cards);
    }

    private static string? PrintingKey(DeckEntry entry) =>
        ScryfallCardNameIndex.PrintingKey(entry.SetCode, entry.CollectorNumber);

    private static IReadOnlyList<(string Zone, AgentCandidateBoardKind Kind)> BoardKinds(Uri? uri)
    {
        if (uri is not null && DeckSourceHost.IsArchidekt(uri))
        {
            return [("maybeboard", AgentCandidateBoardKind.Maybeboard)];
        }

        if (uri is not null && DeckSourceHost.IsMoxfield(uri))
        {
            return [("sideboard", AgentCandidateBoardKind.Sideboard), ("maybeboard", AgentCandidateBoardKind.Considering)];
        }

        return [("sideboard", AgentCandidateBoardKind.Sideboard), ("maybeboard", AgentCandidateBoardKind.Maybeboard),
            ("considering", AgentCandidateBoardKind.Considering)];
    }

    private static IReadOnlyList<AgentCandidateBoard> BuildBoards(IReadOnlyList<DeckEntry> entries,
        IReadOnlyList<(string Zone, AgentCandidateBoardKind Kind)> boardKinds, IReadOnlyDictionary<string, Guid> ids,
        IReadOnlyList<AgentCommanderSlot> commanders, List<string> warnings)
    {
        var commanderIds = commanders.Select(slot => slot.CardId).ToHashSet();
        var boards = new List<AgentCandidateBoard>();
        var remaining = AgentCostTable.MaxCandidateBoardCards;
        var dropped = 0;
        foreach (var (zone, kind) in boardKinds)
        {
            var seen = new HashSet<Guid>();
            var kept = new List<Guid>();
            foreach (var entry in entries.Where(entry => entry.Board == zone))
            {
                if (!ids.TryGetValue(CardNormalizer.Normalize(entry.Name), out var id))
                {
                    continue;
                }

                if (commanderIds.Contains(id))
                {
                    warnings.Add($"Commander omitted from {kind}: {entry.Name}");
                    continue;
                }

                if (!seen.Add(id))
                {
                    warnings.Add($"Duplicate omitted from {kind}: {entry.Name}");
                    continue;
                }

                if (remaining == 0)
                {
                    dropped++;
                    continue;
                }

                kept.Add(id);
                remaining--;
            }

            if (kept.Count > 0)
            {
                boards.Add(new AgentCandidateBoard { Kind = kind, CardIds = kept });
            }
        }

        if (dropped > 0)
        {
            warnings.Add($"Dropped {dropped} candidate cards beyond the {AgentCostTable.MaxCandidateBoardCards}-card cap.");
        }

        return boards;
    }

    private static async Task WriteDraftAsync(string path, byte[] bytes, CancellationToken cancellationToken = default)
    {
        // Stage beside the destination so a failed write cannot leave a partial run spec.
        var temporary = Path.Combine(Path.GetDirectoryName(path)!, Path.GetRandomFileName());
        var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            await using (stream)
            {
                await stream.WriteAsync(bytes, cancellationToken);
            }

            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporary, path);
        }
        catch
        {
            File.Delete(temporary);
            throw;
        }
    }
}
