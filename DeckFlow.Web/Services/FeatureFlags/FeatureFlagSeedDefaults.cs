using System.Collections.Frozen;

namespace DeckFlow.Web.Services.FeatureFlags;

/// <summary>Fresh database feature flag defaults used by Studio and seed verification.</summary>
internal static class FeatureFlagSeedDefaults
{
    /// <summary>Fresh database defaults shared with Studio and checked against both SQL seeds.</summary>
    internal static readonly FrozenDictionary<string, bool> SeedDefaults = new Dictionary<string, bool>(StringComparer.Ordinal)
    {
        ["service.scryfall-tagger.enabled"] = true,
        ["tool.help.enabled"] = true,
        ["service.harvest-cron.enabled"] = true,
        ["tool.categories.enabled"] = true,
        ["tool.manabase.enabled"] = true,
        ["tool.deck-analysis.enabled"] = true,
        ["tool.deck-comparison.enabled"] = true,
        ["tool.cedh-meta-gap.enabled"] = true,
        ["tool.deck-sync.enabled"] = true,
        ["tool.convert.enabled"] = true,
        ["tool.deck-primer.enabled"] = true,
        ["tool.card-lookup.enabled"] = true,
        ["tool.mechanic-lookup.enabled"] = true,
        ["tool.judge-questions.enabled"] = true,
        ["tool.commander-categories.enabled"] = true,
        ["analysis.reference.full-oracle-text"] = true,
        ["analysis.reference.deck-stats"] = false,
        ["analysis.manabase.accuracy"] = true,
        ["analysis.manabase.health-band-castability"] = true,
        ["analysis.manabase.plain-language-verdict"] = true,
        ["analysis.manabase.commander-castability"] = true,
        ["analysis.manabase.tap-analyzer"] = true,
        ["analysis.command-zone-awareness"] = false,
        ["tool.bracket.enabled"] = true,
        ["analysis.multi-axis-score"] = false,
        ["analysis.interaction-audit"] = false,
        ["analysis.wincon-map"] = false,
        ["analysis.commander-category-norms"] = false,
        ["analysis.manabase.mulligan-eval"] = true,
        ["analysis.manabase.plan-presence"] = true,
        ["analysis.manabase.keep-shapes"] = false,
        ["analysis.manabase.focused-tier"] = false,
        ["analysis.cut-lab.commander-floors"] = false,
        ["analysis.cut-lab.sim-final-roles"] = false,
        ["analysis.cut-lab.oracle-tag-roles"] = false,
        ["analysis.cut-lab.functional-twins"] = false,
        ["analysis.cut-lab.proven-equivalence"] = false,
        ["analysis.manabase.source-list"] = false,
        ["analysis.manabase.cedh-interaction-lens"] = true,
        ["analysis.manabase.ritual-burst-mana"] = false,
        ["analysis.manabase.ritual-land-credit"] = false,
        ["analysis.manabase.scry-credit"] = true,
        ["analysis.manabase.colorless-snow"] = true,
        ["analysis.manabase.restricted-lands"] = false,
        ["analysis.manabase.cedh-land-target"] = false,
        ["analysis.manabase.baseline"] = false,
        ["tool.primer.stale-flag"] = false,
        ["tool.deck-history.enabled"] = true,
        ["tool.cut-lab.enabled"] = false,
        ["service.scryfall-collection-cache.enabled"] = false,
        ["tool.deck-modules.enabled"] = false,
    }.ToFrozenDictionary(StringComparer.Ordinal);
}
