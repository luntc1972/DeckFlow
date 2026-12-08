using System.Collections.Concurrent;
using System.Collections.Frozen;
using DeckFlow.Web.Services.FeatureFlags;

namespace DeckFlow.Studio.Services;

/// <summary>Provides the fresh Web seed defaults without a database or background service.</summary>
public sealed class StudioFeatureFlagCache(ILogger<StudioFeatureFlagCache> logger) : IFeatureFlagCache
{
    // FeatureFlagCatalog describes the flags; FeatureFlagStore supplies their fresh database defaults.
    // StudioFeatureFlagCacheTests checks this snapshot against the actual SQLite seed.
    private static readonly FrozenDictionary<string, bool> Defaults = new Dictionary<string, bool>(StringComparer.Ordinal)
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

    private readonly ConcurrentDictionary<string, byte> _warnedKeys = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public bool IsEnabled(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        if (Defaults.TryGetValue(key, out bool enabled))
        {
            return enabled;
        }

        if (_warnedKeys.TryAdd(key, 0))
        {
            logger.LogWarning("Unknown feature flag {Key}; defaulting to enabled", key);
        }

        return true;
    }

    /// <inheritdoc />
    public IReadOnlyDictionary<string, bool> Snapshot() => Defaults;

    /// <inheritdoc />
    public Task ReloadAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
}
