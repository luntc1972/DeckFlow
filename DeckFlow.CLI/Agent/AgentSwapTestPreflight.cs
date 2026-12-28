using System.Globalization;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Knowledge.CardGrounding;
using DeckFlow.Core.Normalization;
using DeckFlow.Web.Services.Goldfish;

namespace DeckFlow.CLI.Agent;

internal static class AgentSwapTestPreflight
{
    private const int DefaultBracket = 4;
    private const int MaxVariants = 20;
    private static readonly StringComparer NameComparer = StringComparer.Create(
        CultureInfo.InvariantCulture, CompareOptions.IgnoreNonSpace);

    internal static void CheckRun(AgentRunState state)
    {
        var spec = state.RunSpec;
        if (spec.Mode is not (AgentMode.Tune or AgentMode.Analyze))
        {
            throw new AgentCommandException("Swap tests are supported only in Tune and Analyze runs.",
                AgentErrorCode.ObservationUnsupported);
        }

        if (spec.Mode == AgentMode.Tune && spec.Pool.Mode == AgentPoolMode.OriginalOnly)
        {
            throw new AgentCommandException("Swap tests are unsupported for original-pool-only runs.",
                AgentErrorCode.UnsupportedPool);
        }

        if (spec.ToolSettings.Bracket is int bracket && bracket is < 3 or > 5)
        {
            throw new AgentCommandException($"Swap tests cover brackets 3 to 5. This run uses bracket {bracket}.",
                AgentErrorCode.ObservationUnsupported);
        }

        var missing = new List<string>(2);
        if (!AgentRunAuthorization.AllowsProviderData(spec.Authorization.Providers, AgentProvider.Scryfall, AgentProviderData.CardName))
        {
            missing.Add("Scryfall");
        }

        if (!AgentRunAuthorization.AllowsProviderData(spec.Authorization.Providers, AgentProvider.Spellbook, AgentProviderData.CardName))
        {
            missing.Add("Commander Spellbook");
        }

        if (missing.Count > 0)
        {
            throw new AgentCommandException($"Swap tests need card-name permission for {string.Join(" and ", missing)}.",
                AgentErrorCode.UnsupportedProvider);
        }
    }

    internal static AgentSwapTestPlan Check(
        AgentSwapTestInput input,
        AgentRunState state,
        AgentDeckRevision revision,
        AgentCommandCardCatalog catalog)
    {
        CheckRun(state);
        if (input.Variants is not { Count: > 0 } variants || variants.Any(variant => variant?.Swaps is not { Count: > 0 }))
        {
            throw Invalid("Supply 1 to 20 variants, each with at least one swap.");
        }

        if (variants.Count > MaxVariants)
        {
            throw Invalid($"Supply at most 20 variants. This file has {variants.Count}.");
        }

        var spec = state.RunSpec;
        var keptIds = spec.Constraints.LockedCards.Select(card => card.CardId)
            .Concat(spec.Constraints.RequiredPackages.SelectMany(package => package.Cards.Select(card => card.CardId)))
            .ToHashSet();
        string[] keep = revision.Entries.Where(entry => keptIds.Contains(entry.CardId))
            .Select(entry => catalog.Names[entry.CardId]).Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase).ToArray();
        var approvedNames = spec.Mode == AgentMode.Tune && spec.Pool.Mode == AgentPoolMode.ApprovedList
            ? spec.Pool.Entries.Select(entry => catalog.Names[entry.CardId]).Distinct(StringComparer.OrdinalIgnoreCase)
                .ToLookup(Key, NameComparer)
            : null;
        var prepared = new List<IReadOnlyList<CardSwap>>(variants.Count);
        var signatures = new List<(CardSwap[] Swaps, string Label)>(variants.Count);
        foreach (var variant in variants)
        {
            var swaps = new List<CardSwap>(variant!.Swaps!.Count);
            var inputNames = new List<string>(variant.Swaps.Count);
            var cuts = new Dictionary<Guid, int>();
            var seenIn = new HashSet<string>(NameComparer);
            foreach (var pair in variant.Swaps)
            {
                if (string.IsNullOrWhiteSpace(pair?.Out) || string.IsNullOrWhiteSpace(pair.In))
                {
                    throw Invalid("Every swap needs a card out and a card in.");
                }

                string outgoing = pair.Out.Trim();
                string incoming = pair.In.Trim();
                var outEntry = FindInDeck(outgoing, revision, catalog) ??
                    throw Invalid($"'{outgoing}' is not in the deck.");
                var outCard = catalog.Cards[outEntry.CardId];
                if (outEntry.Zone == AgentZone.CommandZone)
                {
                    throw Invalid($"'{outgoing}' is a commander.");
                }

                if (keptIds.Contains(outEntry.CardId))
                {
                    throw Invalid($"'{outgoing}' is on the keep list.");
                }

                string[] approvedMatches = approvedNames?[Key(incoming)].ToArray() ?? [];
                string? approvedName = ApprovedName(incoming, approvedMatches);
                var inEntry = FindInDeck(approvedName ?? incoming, revision, catalog, permitAlias: approvedName is null);
                string preparedIncoming = approvedName ?? (inEntry is null ? incoming : catalog.Names[inEntry.CardId]);
                string inKey = FullKey(preparedIncoming);
                if (NameComparer.Equals(FullKey(outCard.Name), inKey))
                {
                    throw Invalid($"'{outgoing}' is swapped for itself.");
                }

                int previousCuts = cuts.GetValueOrDefault(outEntry.CardId);
                if (previousCuts >= outEntry.Quantity || (previousCuts > 0 && KnownNonbasic(outCard.TypeLine)))
                {
                    string count = previousCuts == 1 ? "twice" : $"{previousCuts + 1} times";
                    throw Invalid($"'{outgoing}' is removed {count} in one variant.");
                }

                cuts[outEntry.CardId] = previousCuts + 1;

                if (inEntry is not null && KnownNonbasic(catalog.Cards[inEntry.CardId].TypeLine))
                {
                    throw Invalid($"'{incoming}' is already in the deck.");
                }

                if (!seenIn.Add(inKey) && catalog.Cards.Values.Any(card =>
                    NameComparer.Equals(FullKey(card.Name), inKey) && KnownNonbasic(card.TypeLine)))
                {
                    throw Invalid($"'{incoming}' is added twice in one variant.");
                }

                if (approvedNames is not null && approvedName is null)
                {
                    throw approvedMatches.Length == 0
                        ? Invalid($"'{incoming}' is not in the run's allowed cards.")
                        : Invalid($"'{incoming}' matches multiple allowed cards. Use the complete card name.");
                }

                swaps.Add(new CardSwap(outCard.Name, preparedIncoming));
                inputNames.Add($"{outgoing} > {incoming}");
            }

            CardSwap[] signature = swaps.OrderBy(swap => FullKey(swap.Out), NameComparer)
                .ThenBy(swap => FullKey(swap.In), NameComparer).ToArray();
            foreach (var prior in signatures)
            {
                if (prior.Swaps.Length == signature.Length && prior.Swaps.Zip(signature).All(pair =>
                    NameComparer.Equals(FullKey(pair.First.Out), FullKey(pair.Second.Out)) &&
                    NameComparer.Equals(FullKey(pair.First.In), FullKey(pair.Second.In))))
                {
                    throw Invalid($"The swap '{prior.Label}' is listed twice.");
                }
            }

            signatures.Add((signature, string.Join(", ", inputNames)));
            prepared.Add(swaps.ToArray());
        }

        return new AgentSwapTestPlan(prepared.ToArray(), keep, spec.ToolSettings.Bracket ?? DefaultBracket,
            BracketDefaulted: spec.ToolSettings.Bracket is null);
    }

    private static AgentCardQuantity? FindInDeck(
        string name, AgentDeckRevision revision, AgentCommandCardCatalog catalog, bool permitAlias = true)
    {
        string key = Key(name);
        string fullKey = FullKey(name);
        var matches = revision.Entries.Where(entry => NameComparer.Equals(Key(catalog.Names[entry.CardId]), key)).ToArray();
        var exact = matches.Where(entry => NameComparer.Equals(FullKey(catalog.Names[entry.CardId]), fullKey)).ToArray();
        if (exact.Length == 1)
        {
            return exact[0];
        }

        if (exact.Length > 1 || (permitAlias && NameComparer.Equals(key, fullKey) && matches.Length > 1))
        {
            throw Invalid($"'{name}' matches multiple cards in the deck. Use the complete card name.");
        }

        return permitAlias && NameComparer.Equals(key, fullKey) && matches.Length == 1 ? matches[0] : null;
    }

    private static string? ApprovedName(string incoming, string[] names)
    {
        if (names.Length == 1)
        {
            return names[0];
        }

        string fullKey = FullKey(incoming);
        string[] exact = names.Where(name => NameComparer.Equals(FullKey(name), fullKey)).ToArray();
        return exact.Length == 1 ? exact[0] : null;
    }

    private static bool KnownNonbasic(string? typeLine) =>
        !string.IsNullOrWhiteSpace(typeLine) && !CardGroundingRules.IsBasicLandTypeLine(typeLine);

    private static string Key(string name) => CardNormalizer.Normalize(name);

    private static string FullKey(string name) => string.Join(" // ",
        name.Split([" // ", " / "], StringSplitOptions.None).Select(Key));

    private static AgentCommandException Invalid(string message) => new(message, AgentErrorCode.InvalidRunInput);
}
