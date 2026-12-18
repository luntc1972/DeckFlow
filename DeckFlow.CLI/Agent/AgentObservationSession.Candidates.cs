using DeckFlow.CLI.AgentTools;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Normalization;
using DeckFlow.Web.Services.Edhrec;
using Microsoft.Extensions.DependencyInjection;

namespace DeckFlow.CLI.Agent;

public sealed partial class AgentObservationSession
{
    internal const string Candidates = "candidates";
    private const string EdhrecEndpoint = "https://json.edhrec.com/pages/";
    private const int MaxEdhrecMainCandidates = 75;

    internal Task<AgentRunStoreResult<AgentEvidence<ObservedCandidates>>> ObserveCandidatesAsync(
        AgentKnowledgeSource source, AgentRunSpec spec, AgentDeckRevision revision, IReadOnlyDictionary<Guid, string> names,
        CancellationToken cancellationToken = default)
    {
        if (spec.Commanders.Any(commander => !names.ContainsKey(commander.CardId))
            || spec.CandidateBoards?.Any(board => board.CardIds.Any(id => !names.ContainsKey(id))) == true)
        {
            return Task.FromResult(Failure<ObservedCandidates>(AgentErrorCode.InvalidRunInput));
        }

        var authorized = AllowsEdhrec(spec.Authorization);
        return ObserveAsync<ObservedCandidates, ObservedCandidates>(
            source, Candidates, new { }, [],
            async (services, token) =>
            {
                EdhrecCommanderCardListResult? edhrec = null;
                if (authorized)
                {
                    var commanders = spec.Commanders.OrderBy(commander => commander.Slot)
                        .Select(commander => names[commander.CardId]).ToArray();
                    edhrec = await services.GetRequiredService<IEdhrecCommanderCardListSource>()
                        .GetCardListsAsync(commanders, EdhrecCommanderCardListSource.GetBracketSlug(spec.ToolSettings.Bracket), token);
                }

                return new AgentToolOutcome(ProjectCandidates(spec, revision, names, edhrec), null, [], null);
            },
            result => (result.Sources.All(candidateSource => candidateSource.Candidates.Count == 0), AgentEvidenceCompleteness.Complete),
            cancellationToken, project: result => result);
    }

    private static bool AllowsEdhrec(AgentRunAuthorization authorization) =>
        authorization.Providers.Any(permission => permission.Provider == AgentProvider.Edhrec
            && permission.AllowedData.Contains(AgentProviderData.CommanderName));

    private static ObservedCandidates ProjectCandidates(AgentRunSpec spec, AgentDeckRevision revision,
        IReadOnlyDictionary<Guid, string> names, EdhrecCommanderCardListResult? edhrec)
    {
        var seen = revision.Entries.Select(entry => names[entry.CardId])
            .Concat(spec.Commanders.Select(commander => names[commander.CardId]))
            .Select(CardNormalizer.Normalize).ToHashSet(StringComparer.Ordinal);
        var approvedIds = spec.Pool.Entries.Select(entry => entry.CardId).ToHashSet();
        var allLegal = spec.Pool.Mode == AgentPoolMode.AllLegal;
        var newEntries = edhrec?.Entries.Where(entry => IsNewList(entry.ListHeader)).ToArray() ?? [];
        var newNames = newEntries.Select(entry => CardNormalizer.Normalize(entry.CardName)).ToHashSet(StringComparer.Ordinal);
        var sources = new List<ObservedCandidateSource>();

        foreach (var board in spec.CandidateBoards ?? [])
        {
            var candidates = new List<ObservedCandidate>();
            foreach (var id in board.CardIds)
            {
                var name = names[id];
                var normalized = CardNormalizer.Normalize(name);
                if (seen.Add(normalized))
                {
                    candidates.Add(new()
                    {
                        CardName = name,
                        CanonicalCardId = id,
                        Rank = candidates.Count + 1,
                        InPool = allLegal || approvedIds.Contains(id),
                        IsNew = newNames.Contains(normalized),
                    });
                }
            }

            sources.Add(new()
            {
                Kind = board.Kind.ToString(),
                Rank = sources.Count + 1,
                Status = candidates.Count == 0 ? "Empty" : "Ok",
                Note = candidates.Count == 0 ? "No eligible cards remain on this sealed board." : "Sealed candidate board.",
                Candidates = candidates,
            });
        }

        var remoteCandidates = edhrec is { Succeeded: true }
            ? RankEdhrecCandidates(edhrec.Entries, newEntries, newNames, seen, names, approvedIds, allLegal)
            : [];
        var (status, note) = edhrec switch
        {
            null when sources.Count == 0 => ("NotAuthorized", "EDHREC commander-name access is not authorized and no boards are sealed."),
            null => ("NotAuthorized", "EDHREC commander-name access is not authorized."),
            { Succeeded: false } => ("Unavailable", edhrec.UnavailableReason ?? "EDHREC is unavailable."),
            _ when remoteCandidates.Count == 0 => ("Empty", "No eligible cards remain on the EDHREC page."),
            _ => ("Ok", "EDHREC commander card lists."),
        };
        sources.Add(new()
        {
            Kind = nameof(AgentProvider.Edhrec),
            Rank = sources.Count + 1,
            Status = status,
            Note = note,
            Page = edhrec?.Page,
            FallbackReason = edhrec?.FallbackReason,
            Candidates = remoteCandidates,
        });

        return new()
        {
            Sources = sources,
            Note = "EDHREC candidates are not checked for legality or color identity. Preview validates proposed adds.",
        };
    }

    private static IReadOnlyList<ObservedCandidate> RankEdhrecCandidates(
        IReadOnlyList<EdhrecCommanderCardListEntry> entries, IReadOnlyList<EdhrecCommanderCardListEntry> newEntries,
        HashSet<string> newNames, HashSet<string> seen, IReadOnlyDictionary<Guid, string> names, HashSet<Guid> approvedIds,
        bool allLegal)
    {
        var approvedNames = approvedIds.Where(names.ContainsKey).Select(id => CardNormalizer.Normalize(names[id]))
            .ToHashSet(StringComparer.Ordinal);
        var main = entries.Where(entry => !IsNewList(entry.ListHeader))
            .OrderByDescending(entry => entry.PotentialDecks is > 0
                ? (decimal?)(entry.Decks ?? 0) / entry.PotentialDecks.Value : null)
            .ThenByDescending(entry => entry.Decks)
            .ThenBy(entry => entry.CardName, StringComparer.OrdinalIgnoreCase)
            .Where(entry => seen.Add(CardNormalizer.Normalize(entry.CardName)))
            .Take(MaxEdhrecMainCandidates);

        // Enumerate the capped main list first so only the entries it returns suppress New Cards entries.
        return main.Concat(newEntries.Where(entry => seen.Add(CardNormalizer.Normalize(entry.CardName))))
            .Select((entry, index) =>
            {
                var normalized = CardNormalizer.Normalize(entry.CardName);
                return new ObservedCandidate
                {
                    CardName = entry.CardName,
                    Rank = index + 1,
                    InPool = allLegal || approvedNames.Contains(normalized),
                    IsNew = newNames.Contains(normalized),
                    ListHeader = entry.ListHeader,
                    Decks = entry.Decks,
                    PotentialDecks = entry.PotentialDecks,
                    Lift = entry.Lift,
                    Synergy = entry.Synergy,
                };
            }).ToArray();
    }

    private static bool IsNewList(string header) => header.Equals("New Cards", StringComparison.OrdinalIgnoreCase);
}
