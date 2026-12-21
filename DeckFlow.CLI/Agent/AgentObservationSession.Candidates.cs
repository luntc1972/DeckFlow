using DeckFlow.CLI.AgentTools;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Integration.Scryfall;
using DeckFlow.Core.Normalization;
using DeckFlow.Web.Services;
using DeckFlow.Web.Services.Edhrec;
using Microsoft.Extensions.DependencyInjection;
using Polly.Timeout;
using RestSharp;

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
        return ObserveAsync<CandidateObservation, ObservedCandidates>(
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

                var candidates = await ProjectCandidatesAsync(spec, revision, names, edhrec, services, token);
                return new AgentToolOutcome(candidates, null, [], null);
            },
            result => (result.Candidates.Sources.All(candidateSource => candidateSource.Candidates.Count == 0), AgentEvidenceCompleteness.Complete),
            // Why: Older cached evidence treated capped or failed name resolution as complete.
            cancellationToken, project: result => result.Candidates,
            settingsFingerprint: spec.Mode == AgentMode.Build ? "build-pool-candidates-v2" : "canonical-card-ids-v2",
            // Why: Retry incomplete name resolution without marking the EDHREC and board evidence truncated.
            canCache: result => result.CanCache);
    }

    private static bool AllowsEdhrec(AgentRunAuthorization authorization) =>
        authorization.Providers.Any(permission => permission.Provider == AgentProvider.Edhrec
            && permission.AllowedData.Contains(AgentProviderData.CommanderName));

    private async Task<CandidateObservation> ProjectCandidatesAsync(AgentRunSpec spec, AgentDeckRevision revision,
        IReadOnlyDictionary<Guid, string> names, EdhrecCommanderCardListResult? edhrec, IServiceProvider services,
        CancellationToken cancellationToken)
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
            foreach (var id in board.CardIds.Where(id => spec.Mode != AgentMode.Build || approvedIds.Contains(id)))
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
            ? RankEdhrecCandidates(edhrec.Entries, newEntries, newNames, seen, names, approvedIds, allLegal,
                approvedOnly: spec.Mode == AgentMode.Build)
            : [];
        var (status, note) = edhrec switch
        {
            null when sources.Count == 0 => ("NotAuthorized", "EDHREC commander-name access is not authorized and no boards are sealed."),
            null => ("NotAuthorized", "EDHREC commander-name access is not authorized."),
            { Succeeded: false } => ("Unavailable", edhrec.UnavailableReason ?? "EDHREC is unavailable."),
            _ when remoteCandidates.Length == 0 => ("Empty", "No eligible cards remain on the EDHREC page."),
            _ => ("Ok", "EDHREC commander card lists."),
        };
        var canCache = true;
        if (edhrec is { Succeeded: true } && remoteCandidates.Any(candidate => candidate.CanonicalCardId is null))
        {
            // Why: A fallback consumes both the bracket attempt and the unfiltered page.
            var pageRequests = edhrec.FallbackReason is null ? 1 : 2;
            var (resolutionNote, resolutionCanCache) = await ResolveCandidateIdsAsync(remoteCandidates, spec.Authorization, services,
                pageRequests, cancellationToken);
            canCache = resolutionCanCache;
            if (resolutionNote is not null)
            {
                note += " " + resolutionNote;
            }
        }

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

        return new(new ObservedCandidates
        {
            Sources = sources,
            Note = "EDHREC candidates are not checked for legality or color identity. Preview validates proposed adds.",
        }, canCache);
    }

    private sealed record CandidateObservation(ObservedCandidates Candidates, bool CanCache);

    private async Task<(string? Note, bool CanCache)> ResolveCandidateIdsAsync(ObservedCandidate[] candidates, AgentRunAuthorization authorization,
        IServiceProvider services, int requestCount, CancellationToken cancellationToken)
    {
        if (!AgentRunAuthorization.AllowsProviderData(authorization.Providers, AgentProvider.Scryfall, AgentProviderData.CardId)
            || !AgentRunAuthorization.AllowsProviderData(authorization.Providers, AgentProvider.Scryfall, AgentProviderData.CardName))
        {
            // Why: An unauthorized lookup is outside the sealed scope of the evidence.
            return ("Scryfall name resolution is not authorized.", true);
        }

        var resolver = services.GetRequiredService<IScryfallCardResolver>();
        var unresolved = candidates.Select((candidate, index) => (candidate, index))
            .Where(item => item.candidate.CanonicalCardId is null).ToArray();
        var unprocessed = unresolved.Length;
        foreach (var batch in unresolved.Chunk(AgentCostTable.MaxScryfallCollectionIds))
        {
            if (requestCount >= _maxNestedRequests)
            {
                return (CapNote(), false);
            }

            var request = new RestRequest("cards/collection", Method.Post);
            request.AddJsonBody(new
            {
                identifiers = batch.Select(item => new { name = SplitCardName(item.candidate.CardName)[0].Trim() }).ToArray(),
            });

            RestResponse<ScryfallCollectionResponse> response;
            try
            {
                // Why: Admission runs for each Polly attempt before the transport can exceed the observation cap.
                response = await resolver.ExecuteCollectionAsync(request, cancellationToken, CountRequest);
            }
            catch (CandidateNameRequestCapException)
            {
                return (CapNote(), false);
            }
            catch (Exception exception) when (exception is HttpRequestException or IOException or TimeoutRejectedException
                || exception is OperationCanceledException && !cancellationToken.IsCancellationRequested)
            {
                cancellationToken.ThrowIfCancellationRequested();
                return (FailureNote(), false);
            }

            if (!response.IsSuccessful || response.Data?.Data is not { } cards)
            {
                return (FailureNote(), false);
            }

            var normalizedCards = cards
                .Where(card => !string.IsNullOrWhiteSpace(card.Name))
                .Select(card => (card.Id, NameParts: SplitCardName(card.Name!).Select(CardNormalizer.Normalize).ToArray()))
                .ToArray();

            foreach (var (candidate, index) in batch)
            {
                var requested = SplitCardName(candidate.CardName).Select(CardNormalizer.Normalize).ToArray();
                // Why: Match a front-face request or the full name, preserving the back face in a full-name request.
                var match = normalizedCards.FirstOrDefault(card => card.NameParts.Take(requested.Length).SequenceEqual(requested));
                if (Guid.TryParse(match.Id, out var id) && id != Guid.Empty)
                {
                    candidates[index] = candidate with { CanonicalCardId = id };
                }
            }

            unprocessed -= batch.Length;
        }

        return (null, true);

        // Why: A completed collection batch can still leave candidates without IDs.
        int UnresolvedCount() => candidates.Count(candidate => candidate.CanonicalCardId is null);

        string CapNote()
        {
            var total = UnresolvedCount();
            return $"Scryfall name resolution stopped at the provider request cap. Unresolved name count is {total}. "
                + $"Names stopped by cap: {unprocessed}. Names left unresolved by earlier batches: {total - unprocessed}.";
        }

        string FailureNote() => $"Scryfall name resolution failed. Unresolved name count is {UnresolvedCount()}.";

        void CountRequest()
        {
            if (requestCount >= _maxNestedRequests)
            {
                throw new CandidateNameRequestCapException();
            }

            requestCount++;
        }
    }

    private sealed class CandidateNameRequestCapException : Exception
    {
    }

    // Why: Unspaced slashes are part of names such as SP//dr, Piloted by Peni.
    private static string[] SplitCardName(string name) => name.Split([" // ", " / "], 2, StringSplitOptions.None);

    private static HashSet<string> GetApprovedNames(IEnumerable<Guid> approvedIds, IReadOnlyDictionary<Guid, string> names) =>
        approvedIds.Where(names.ContainsKey).Select(id => CardNormalizer.Normalize(names[id]))
            .ToHashSet(StringComparer.Ordinal);

    private static ObservedCandidate[] RankEdhrecCandidates(
        IReadOnlyList<EdhrecCommanderCardListEntry> entries, IReadOnlyList<EdhrecCommanderCardListEntry> newEntries,
        HashSet<string> newNames, HashSet<string> seen, IReadOnlyDictionary<Guid, string> names, HashSet<Guid> approvedIds,
        bool allLegal, bool approvedOnly)
    {
        var approvedNames = GetApprovedNames(approvedIds, names);
        var catalogIds = names.Where(pair => !approvedOnly || approvedIds.Contains(pair.Key))
            .GroupBy(pair => CardNormalizer.Normalize(pair.Value), StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Min(pair => pair.Key), StringComparer.Ordinal);
        // Why: Unapproved Build entries must not consume rank slots or reach name resolution.
        bool AddIfEligible(EdhrecCommanderCardListEntry entry)
        {
            var normalized = CardNormalizer.Normalize(entry.CardName);
            return (!approvedOnly || approvedNames.Contains(normalized)) && seen.Add(normalized);
        }

        var main = entries.Where(entry => !IsNewList(entry.ListHeader))
            .OrderByDescending(entry => entry.PotentialDecks is > 0
                ? (decimal?)(entry.Decks ?? 0) / entry.PotentialDecks.Value : null)
            .ThenByDescending(entry => entry.Decks)
            .ThenBy(entry => entry.CardName, StringComparer.OrdinalIgnoreCase)
            .Where(AddIfEligible)
            .Take(MaxEdhrecMainCandidates);

        // Enumerate the capped main list first so only the entries it returns suppress New Cards entries.
        return main.Concat(newEntries.Where(AddIfEligible))
            .Select((entry, index) =>
            {
                var normalized = CardNormalizer.Normalize(entry.CardName);
                return new ObservedCandidate
                {
                    CardName = entry.CardName,
                    CanonicalCardId = catalogIds.TryGetValue(normalized, out var id) ? id : null,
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
