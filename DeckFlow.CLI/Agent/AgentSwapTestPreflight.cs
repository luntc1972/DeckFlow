using DeckFlow.Core.Agent;
using DeckFlow.Core.Knowledge.CardGrounding;
using DeckFlow.Core.Normalization;
using DeckFlow.Web.Services.Goldfish;

namespace DeckFlow.CLI.Agent;

internal static class AgentSwapTestPreflight
{
    internal static void CheckRun(AgentRunState state)
    {
        var spec = state.RunSpec;
        if (spec.Mode is not (AgentMode.Tune or AgentMode.Analyze))
            throw new AgentCommandException("Swap tests are supported only in Tune and Analyze runs.",
                AgentErrorCode.ObservationUnsupported);

        if (spec.Mode == AgentMode.Tune && spec.Pool.Mode == AgentPoolMode.OriginalOnly)
            throw new AgentCommandException("Swap tests are unsupported for original-pool-only runs.",
                AgentErrorCode.UnsupportedPool);

        if (spec.ToolSettings.Bracket is int bracket && bracket is 1 or 2)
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

        // Resolve the outgoing slot once, then apply each refusal to the entire input in table order.
        var outgoing = swaps.Select(swap => swap.Out).Distinct(StringComparer.Ordinal).ToDictionary(
            name => name, name => FindDeckEntry(name), StringComparer.Ordinal);

        Refuse(swaps.Select(swap => swap.Out).FirstOrDefault(name => outgoing[name] is null), "is not in the deck");
        Refuse(swaps.Select(swap => swap.Out).FirstOrDefault(name => outgoing[name]!.Zone == AgentZone.CommandZone),
            "is a commander");
        Refuse(swaps.Select(swap => swap.Out).FirstOrDefault(name => keptIds.Contains(outgoing[name]!.CardId)),
            "is on the keep list");
        Refuse(swaps.FirstOrDefault(swap => CardNormalizer.EqualsIgnoringAccents(
            catalog.Names[outgoing[swap.Out]!.CardId], swap.In))?.Out,
            "is swapped for itself");

        Refuse(RepeatedName(swapsByVariant, swap => swap.Out,
            name => IsKnownNonbasic(catalog.Cards[outgoing[name]!.CardId].TypeLine)),
            "is removed twice in one variant");

        Refuse(swaps.Select(swap => swap.In).FirstOrDefault(name => FindDeckEntry(name) is { } entry
            && IsKnownNonbasic(catalog.Cards[entry.CardId].TypeLine)), "is already in the deck");

        Refuse(RepeatedName(swapsByVariant, swap => swap.In, name =>
            catalog.Cards.Values.Any(card => CardNormalizer.EqualsIgnoringAccents(card.Name, name) && IsKnownNonbasic(card.TypeLine))),
            "is added twice in one variant");

        if (spec.Mode == AgentMode.Tune && spec.Pool.Mode == AgentPoolMode.ApprovedList)
            Refuse(swaps.Select(swap => swap.In).FirstOrDefault(name =>
                !spec.Pool.Entries.Any(entry => EntryMatches(entry, name))), "is not in the run's allowed cards");

        for (int i = 1; i < swapsByVariant.Length; i++)
        {
            var duplicate = swapsByVariant.Take(i).FirstOrDefault(prior =>
                HasSamePairs(prior, swapsByVariant[i]));
            if (duplicate is not null)
                throw Invalid($"The swap '{string.Join(", ", duplicate.Select(swap => $"{swap.Out} > {swap.In}"))}' is listed twice.");
        }

        var officialVariants = swapsByVariant.Select(variant => (IReadOnlyList<CardSwap>)variant.Select(swap =>
            swap with { Out = catalog.Names[outgoing[swap.Out]!.CardId] }).ToArray()).ToArray();
        return new AgentSwapTestPlan(officialVariants, keep, spec.ToolSettings.Bracket ?? 4, spec.ToolSettings.Bracket is null);

        AgentCardQuantity? FindDeckEntry(string name) => revision.Entries.FirstOrDefault(entry => EntryMatches(entry, name));

        bool EntryMatches(AgentCardQuantity entry, string name) =>
            catalog.Names.TryGetValue(entry.CardId, out string? official) && CardNormalizer.EqualsIgnoringAccents(official, name);
    }

    private static string? RepeatedName(IReadOnlyList<CardSwap[]> variants, Func<CardSwap, string> nameFor,
        Func<string, bool> isKnownNonbasic)
    {
        foreach (var variant in variants)
        {
            var seen = new List<string>();
            foreach (var swap in variant)
            {
                string name = nameFor(swap);
                if (seen.Any(prior => CardNormalizer.EqualsIgnoringAccents(prior, name)) && isKnownNonbasic(name))
                    return name;

                seen.Add(name);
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
            int index = unmatched.FindIndex(pair => CardNormalizer.EqualsIgnoringAccents(swap.Out, pair.Out)
                && CardNormalizer.EqualsIgnoringAccents(swap.In, pair.In));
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
