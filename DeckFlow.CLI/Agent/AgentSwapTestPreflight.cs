using System.Globalization;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Knowledge.CardGrounding;
using DeckFlow.Core.Normalization;
using DeckFlow.Web.Services.Goldfish;

namespace DeckFlow.CLI.Agent;

internal static class AgentSwapTestPreflight
{
    private static readonly StringComparer NameComparer = StringComparer.Create(
        CultureInfo.InvariantCulture, CompareOptions.IgnoreNonSpace);

    internal static void CheckRun(AgentRunState state)
    {
        var spec = state.RunSpec;
        if (spec.Mode is not (AgentMode.Tune or AgentMode.Analyze))
            throw new AgentCommandException("Swap tests are supported only in Tune and Analyze runs.",
                AgentErrorCode.ObservationUnsupported);

        if (spec.Mode == AgentMode.Tune && spec.Pool.Mode == AgentPoolMode.OriginalOnly)
            throw new AgentCommandException("Swap tests are unsupported for original-pool-only runs.",
                AgentErrorCode.UnsupportedPool);

        if (spec.ToolSettings.Bracket is int bracket && bracket is < 3 or > 5)
            throw new AgentCommandException($"Swap tests cover brackets 3 to 5. This run uses bracket {bracket}.",
                AgentErrorCode.ObservationUnsupported);

        var providers = spec.Authorization.Providers;
        bool scryfall = AgentRunAuthorization.AllowsProviderData(providers, AgentProvider.Scryfall, AgentProviderData.CardName);
        bool spellbook = AgentRunAuthorization.AllowsProviderData(providers, AgentProvider.Spellbook, AgentProviderData.CardName);
        if (!scryfall || !spellbook)
        {
            string missing = scryfall ? "Commander Spellbook" : spellbook ? "Scryfall" : "Scryfall and Commander Spellbook";
            throw new AgentCommandException($"Swap tests need card-name permission for {missing}.",
                AgentErrorCode.UnsupportedProvider);
        }
    }

    internal static AgentSwapTestPlan Check(
        AgentSwapTestInput input, AgentRunState state, AgentDeckRevision revision, AgentCommandCardCatalog catalog)
    {
        if (input.Variants is not { Count: > 0 } variants
            || variants.Any(variant => variant?.Swaps is not { Count: > 0 }))
            throw Invalid("Supply 1 to 20 variants, each with at least one swap.");

        if (variants.Count > 20)
            throw Invalid($"Supply at most 20 variants. This file has {variants.Count}.");

        if (variants.Any(variant => variant!.Swaps!.Any(swap =>
            string.IsNullOrWhiteSpace(swap?.Out) || string.IsNullOrWhiteSpace(swap?.In))))
            throw Invalid("Every swap needs a card out and a card in.");

        var swapsByVariant = variants.Select(variant =>
            variant!.Swaps!.Select(swap => new CardSwap(swap!.Out!.Trim(), swap!.In!.Trim())).ToArray()).ToArray();
        var swaps = swapsByVariant.SelectMany(variant => variant).ToArray();

        var spec = state.RunSpec;
        var keptIds = spec.Constraints.LockedCards.Concat(
            spec.Constraints.RequiredPackages.SelectMany(package => package.Cards)).Select(card => card.CardId).ToHashSet();
        var keep = revision.Entries.Where(entry => keptIds.Contains(entry.CardId))
            .Select(entry => catalog.Names.GetValueOrDefault(entry.CardId)).OfType<string>()
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();

        var outgoing = swaps.Select(swap => swap.Out).Distinct(StringComparer.Ordinal).ToDictionary(
            name => name, name => DeckMatches(name), StringComparer.Ordinal);

        // Apply each refusal to the entire input before moving to the next one.
        foreach (var swap in swaps)
        {
            var matches = outgoing[swap.Out];
            Refuse(matches.Length == 0 ? swap.Out : null, "is not in the deck");
            Refuse(matches.Length > 1 ? swap.Out : null, "matches multiple cards in the deck. Use the complete card name");
        }

        Refuse(swaps.Select(swap => swap.Out).FirstOrDefault(name => outgoing[name][0].Zone == AgentZone.CommandZone),
            "is a commander");
        Refuse(swaps.Select(swap => swap.Out).FirstOrDefault(name => keptIds.Contains(outgoing[name][0].CardId)),
            "is on the keep list");

        bool useApprovedList = spec.Mode == AgentMode.Tune && spec.Pool.Mode == AgentPoolMode.ApprovedList;
        bool approvedCardMissing = useApprovedList && spec.Pool.Entries.Any(entry => !catalog.Names.ContainsKey(entry.CardId));
        var approvedNames = useApprovedList
            ? spec.Pool.Entries.Select(entry => catalog.Names.GetValueOrDefault(entry.CardId)).OfType<string>()
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToLookup(ApprovedKey, NameComparer)
            : null;
        var incoming = swaps.Select(swap => swap.In).Distinct(StringComparer.Ordinal).ToDictionary(name => name, name =>
        {
            string[] approvedMatches = approvedNames?[ApprovedKey(name)].ToArray() ?? [];
            bool approvedFrontFaceOnly = false;
            if (approvedCardMissing && approvedMatches.Length > 0)
            {
                // A missing approved card could share this front face.
                approvedMatches = approvedMatches.Where(approved => SameName(name, approved)).ToArray();
                approvedFrontFaceOnly = approvedMatches.Length == 0;
            }
            string? approvedName = ApprovedName(name, approvedMatches);
            var deck = DeckMatches(approvedName ?? name, permitAlias: approvedName is null);
            string officialName = approvedName ?? (deck.Length == 1 ? catalog.Names[deck[0].CardId] : name);
            return (ApprovedMatchCount: approvedMatches.Length, ApprovedFrontFaceOnly: approvedFrontFaceOnly,
                ApprovedName: approvedName, Deck: deck, Name: officialName);
        }, StringComparer.Ordinal);

        Refuse(swaps.FirstOrDefault(swap => SameName(
            catalog.Names[outgoing[swap.Out][0].CardId], incoming[swap.In].Name))?.Out, "is swapped for itself");

        foreach (var variant in swapsByVariant)
        {
            var cuts = new Dictionary<Guid, int>();
            foreach (var swap in variant)
            {
                var entry = outgoing[swap.Out][0];
                int previousCuts = cuts.GetValueOrDefault(entry.CardId);
                if (previousCuts >= entry.Quantity || (previousCuts > 0 && IsKnownNonbasic(catalog.Cards[entry.CardId].TypeLine)))
                {
                    string count = previousCuts == 1 ? "twice" : $"{previousCuts + 1} times";
                    Refuse(swap.Out, $"is removed {count} in one variant");
                }

                cuts[entry.CardId] = previousCuts + 1;
            }
        }

        foreach (var swap in swaps)
        {
            var matches = incoming[swap.In].Deck;
            Refuse(matches.Length > 1 ? swap.In : null, "matches multiple cards in the deck. Use the complete card name");
            Refuse(matches.Length == 1 && IsKnownNonbasic(catalog.Cards[matches[0].CardId].TypeLine) ? swap.In : null,
                "is already in the deck");
        }

        Refuse(RepeatedName(swapsByVariant, swap => swap.In, name => incoming[name].Name, name =>
            catalog.Cards.Values.Any(card => SameName(card.Name, name) && IsKnownNonbasic(card.TypeLine))),
            "is added twice in one variant");

        if (approvedNames is not null)
        {
            foreach (var swap in swaps)
            {
                var match = incoming[swap.In];
                Refuse(match.ApprovedFrontFaceOnly ? swap.In : null,
                    "may be an allowed card whose details this run does not have. Use the complete card name");
                Refuse(match.ApprovedMatchCount == 0 ? swap.In : null, "is not in the run's allowed cards");
                Refuse(match.ApprovedName is null && match.ApprovedMatchCount > 1 ? swap.In : null,
                    "matches multiple allowed cards. Use the complete card name");
            }
        }

        CardSwap[] OfficialPairs(CardSwap[] variant) => variant.Select(swap =>
            swap with { Out = catalog.Names[outgoing[swap.Out][0].CardId], In = incoming[swap.In].Name }).ToArray();

        var officialVariants = swapsByVariant.Select(OfficialPairs).ToArray();
        for (int i = 1; i < swapsByVariant.Length; i++)
        {
            int duplicate = Array.FindIndex(officialVariants, 0, i, prior => HasSamePairs(prior, officialVariants[i]));
            if (duplicate >= 0)
                throw Invalid($"The swap '{string.Join(", ", swapsByVariant[duplicate].Select(swap => $"{swap.Out} > {swap.In}"))}' is listed twice.");
        }

        return new AgentSwapTestPlan(officialVariants, keep, spec.ToolSettings.Bracket ?? 4, spec.ToolSettings.Bracket is null);

        string ApprovedKey(string name) => CardNormalizer.Normalize(approvedCardMissing
            ? CardNormalizer.SplitNameFaces(name, CardNormalizer.EqualsIgnoringAccents)[0]
            : name);

        AgentCardQuantity[] DeckMatches(string name, bool permitAlias = true) =>
            NameMatches(revision.Entries, name, entry => catalog.Names[entry.CardId], permitAlias);
    }

    private static T[] NameMatches<T>(IEnumerable<T> candidates, string name, Func<T, string> nameFor, bool permitAlias = true)
    {
        string fullKey = FullKey(name);
        var exact = candidates.Where(candidate => NameComparer.Equals(FullKey(nameFor(candidate)), fullKey)).ToArray();
        if (exact.Length != 0 || !permitAlias || name.Contains("//", StringComparison.Ordinal) ||
            name.Contains(" / ", StringComparison.Ordinal))
        {
            return exact;
        }

        return candidates.Where(candidate => NameComparer.Equals(CardNormalizer.Normalize(nameFor(candidate)), fullKey)).ToArray();
    }

    private static string? ApprovedName(string incoming, string[] names)
    {
        // A complete name is only needed to distinguish cards that share a front face.
        if (names.Length == 1)
        {
            return names[0];
        }

        string fullKey = FullKey(incoming);
        string[] exact = names.Where(name => NameComparer.Equals(FullKey(name), fullKey)).ToArray();
        return exact.Length == 1 ? exact[0] : null;
    }

    private static bool SameName(string first, string second) => NameComparer.Equals(FullKey(first), FullKey(second));

    private static string FullKey(string name) => string.Join(" // ",
        CardNormalizer.SplitNameFaces(name, CardNormalizer.EqualsIgnoringAccents).Select(CardNormalizer.Normalize));

    private static string? RepeatedName(IReadOnlyList<CardSwap[]> variants, Func<CardSwap, string> nameFor, Func<string, string> officialName,
        Func<string, bool> isKnownNonbasic)
    {
        foreach (var variant in variants)
        {
            var seen = new List<string>();
            foreach (var swap in variant)
            {
                string name = nameFor(swap);
                string official = officialName(name);
                if (seen.Any(prior => SameName(prior, official)) && isKnownNonbasic(official))
                    return name;

                seen.Add(official);
            }
        }

        return null;
    }

    private static bool HasSamePairs(IReadOnlyList<CardSwap> source, IReadOnlyList<CardSwap> pairs)
    {
        if (source.Count != pairs.Count)
            return false;

        var unmatched = pairs.ToList();
        foreach (var swap in source)
        {
            int index = unmatched.FindIndex(pair => SameName(swap.Out, pair.Out) && SameName(swap.In, pair.In));
            if (index < 0)
                return false;

            unmatched.RemoveAt(index);
        }

        return true;
    }

    private static bool IsKnownNonbasic(string? typeLine) =>
        !string.IsNullOrWhiteSpace(typeLine) && !CardGroundingRules.IsBasicLandTypeLine(typeLine);

    private static void Refuse(string? name, string reason)
    {
        if (name is not null)
            throw Invalid($"'{name}' {reason}.");
    }

    private static AgentCommandException Invalid(string message) => new(message, AgentErrorCode.InvalidRunInput);
}
