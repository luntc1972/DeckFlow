using System;
using System.IO;
using System.Threading.Tasks;
using DeckFlow.Web.Services.CutLab;
using DeckFlow.Web.Services.FeatureFlags;
using Microsoft.Data.Sqlite;
using Xunit;

namespace DeckFlow.Web.Tests;

/// <summary>
/// Guards the seed contract for the manabase accuracy feature flags. The bundled
/// <c>analysis.manabase.accuracy</c> toggle ships ON by default for fresh databases, while the
/// other UI/verdict manabase flags keep their own defaults. The seed is ON CONFLICT DO NOTHING, so
/// existing databases keep their stored value — production is flipped by an operator toggle, not here.
/// </summary>
public sealed class FeatureFlagStoreSeedTests : IDisposable
{
    private static void ClearPool(string path) => SqliteConnection.ClearPool(new SqliteConnection($"Data Source={Path.GetFullPath(path)}"));
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"feature-flag-seed-{Guid.NewGuid():N}.db");

    public void Dispose()
    {
        if (File.Exists(_dbPath))
        {
            ClearPool(_dbPath);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            File.Delete(_dbPath);
        }
    }

    [Fact]
    public async Task EnsureSchema_PersistedReconcileFlag_PreservesRow()
    {
        var original = new FeatureFlagStore(_dbPath);
        await original.SetEnabledAsync("sync.reconcile", true);

        var reopened = new FeatureFlagStore(_dbPath);
        await reopened.EnsureSchemaAsync();
        var flags = await reopened.GetAllAsync();

        Assert.True(flags["sync.reconcile"]);
    }

    [Fact]
    public async Task EnsureSchema_FreshDatabase_DoesNotSeedReconcileFlag()
    {
        var store = new FeatureFlagStore(_dbPath);
        await store.EnsureSchemaAsync();
        Assert.DoesNotContain("sync.reconcile", (await store.GetAllAsync()).Keys);
    }

    [Theory]
    [InlineData("analysis.manabase.accuracy", true)]
    [InlineData("analysis.manabase.health-band-castability", true)] // manabase UI flags default ON
    [InlineData("analysis.manabase.plain-language-verdict", true)]
    [InlineData("analysis.manabase.commander-castability", true)]
    [InlineData("analysis.manabase.tap-analyzer", true)]
    [InlineData("analysis.command-zone-awareness", false)]
    [InlineData("tool.bracket.enabled", true)] // BRACKET-05: dark launch over, seeded ON
    [InlineData("analysis.multi-axis-score", false)] // SCORE-01: seeded OFF
    [InlineData("analysis.commander-category-norms", false)] // Phase 5 D-10: seeded OFF
    [InlineData("tool.primer.stale-flag", false)] // PRIMER: seeded OFF
    [InlineData("tool.deck-history.enabled", true)] // dark launch over, seeded ON
    [InlineData("tool.cut-lab.enabled", false)] // seeded OFF
    [InlineData("service.scryfall-collection-cache.enabled", false)] // seeded OFF
    [InlineData("analysis.manabase.mulligan-eval", true)] // renamed + default ON
    [InlineData("analysis.manabase.plan-presence", true)] // default ON (gated also on mulligan-eval)
    [InlineData("analysis.manabase.keep-shapes", false)] // keep-shapes dark launch; flip after UAT
    [InlineData("analysis.manabase.focused-tier", false)] // focused tier dark launch; seed OFF or missing-key defaults ON
    [InlineData("analysis.cut-lab.commander-floors", false)] // Cut Lab commander-aware floors dark launch
    [InlineData("analysis.cut-lab.functional-twins", false)] // Cut Lab functional-twins dark launch
    [InlineData("analysis.cut-lab.sim-final-roles", false)]
    [InlineData("analysis.cut-lab.proven-equivalence", false)] // Cut Lab deterministic disclosure-only dark launch
    [InlineData("analysis.manabase.ritual-burst-mana", false)] // ritual-burst sim dark launch
    [InlineData("analysis.manabase.ritual-land-credit", false)] // ritual land-target dark launch
    [InlineData("analysis.manabase.scry-credit", true)] // cheap scry source credit default ON
    [InlineData("analysis.manabase.colorless-snow", true)] // colorless/snow category requirements default ON
    [InlineData("analysis.manabase.restricted-lands", false)] // restricted-land approximation dark launch
    [InlineData("analysis.manabase.cedh-land-target", false)] // cEDH land-target dark launch
    [InlineData("analysis.manabase.baseline", false)] // community baseline dark launch
    [InlineData(CutLabTagRoleMerger.OracleTagRolesFlagKey, false)]
    public async Task EnsureSchema_SeedsManabaseFlags_AtExpectedDefault(string key, bool expectedOn)
    {
        var store = new FeatureFlagStore(_dbPath);
        await store.EnsureSchemaAsync();

        var flags = await store.GetAllAsync();

        Assert.True(flags.ContainsKey(key), $"seed missing for '{key}'");
        Assert.Equal(expectedOn, flags[key]);
    }

    /// <summary>
    /// The SQLite runtime seed proves the local dialect only. Postgres is not exercised at
    /// runtime in this suite, so read the PRIVATE <c>PostgresSeedSql</c> const via reflection
    /// (mirrors <c>ToolFlagSeedConsistencyTests</c>) and assert the literal seed row is present.
    /// No visibility widening on the const - reflection reads it in place.
    /// </summary>
    [Fact]
    public void PostgresSeedSql_SeedsMulliganEvalFlag_On()
    {
        var field = typeof(FeatureFlagStore).GetField("PostgresSeedSql", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        Assert.NotNull(field);

        var postgresSql = Assert.IsType<string>(field!.GetRawConstantValue());
        Assert.Contains("ON CONFLICT (key) DO NOTHING", postgresSql, StringComparison.Ordinal);
        Assert.DoesNotContain("sync.reconcile", postgresSql, StringComparison.Ordinal);
        Assert.Contains("('analysis.manabase.mulligan-eval', TRUE)", postgresSql, StringComparison.Ordinal);
        Assert.Contains("('service.scryfall-collection-cache.enabled', FALSE)", postgresSql, StringComparison.Ordinal);
        Assert.Contains("('analysis.manabase.keep-shapes', FALSE)", postgresSql, StringComparison.Ordinal);
        Assert.Contains("('analysis.manabase.focused-tier', FALSE)", postgresSql, StringComparison.Ordinal);
        Assert.Contains("('analysis.cut-lab.commander-floors', FALSE)", postgresSql, StringComparison.Ordinal);
        Assert.Contains("('analysis.cut-lab.sim-final-roles', FALSE)", postgresSql, StringComparison.Ordinal);
        Assert.Contains("('analysis.cut-lab.functional-twins', FALSE)", postgresSql, StringComparison.Ordinal);
        Assert.Contains("('analysis.manabase.ritual-burst-mana', FALSE)", postgresSql, StringComparison.Ordinal);
        Assert.Contains("('analysis.manabase.ritual-land-credit', FALSE)", postgresSql, StringComparison.Ordinal);
        Assert.Contains("('analysis.manabase.scry-credit', TRUE)", postgresSql, StringComparison.Ordinal);
        Assert.Contains("('analysis.manabase.colorless-snow', TRUE)", postgresSql, StringComparison.Ordinal);
        Assert.Contains("('analysis.manabase.restricted-lands', FALSE)", postgresSql, StringComparison.Ordinal);
        Assert.Contains("('analysis.manabase.cedh-land-target', FALSE)", postgresSql, StringComparison.Ordinal);
        Assert.Contains("('analysis.manabase.baseline', FALSE)", postgresSql, StringComparison.Ordinal);
    }

    [Fact]
    public void SqliteSeedSql_SeedsScryfallCollectionCacheFlag_Off()
    {
        var field = typeof(FeatureFlagStore).GetField("SqliteSeedSql", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        Assert.NotNull(field);

        var sqliteSql = Assert.IsType<string>(field!.GetRawConstantValue());
        Assert.Contains("ON CONFLICT (key) DO NOTHING", sqliteSql, StringComparison.Ordinal);
        Assert.Contains("('service.scryfall-collection-cache.enabled', 0)", sqliteSql, StringComparison.Ordinal);
    }

    /// <summary>
    /// The Phase-81 opening-hand flag shipped un-namespaced as <c>analysis.mulligan-eval</c>; it is
    /// renamed to <c>analysis.manabase.mulligan-eval</c> via the store's idempotent rename migration,
    /// which carries any operator toggle state forward. Guard that the legacy key is registered for
    /// rename (reflection reads the private table in place).
    /// </summary>
    [Fact]
    public void RenamedFlagKeys_CarriesLegacyMulliganEvalKeyForward()
    {
        var field = typeof(FeatureFlagStore).GetField("RenamedFlagKeys", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        Assert.NotNull(field);

        var renames = Assert.IsType<(string OldKey, string NewKey)[]>(field!.GetValue(null));
        Assert.Contains(("analysis.mulligan-eval", "analysis.manabase.mulligan-eval"), renames);
    }
}
