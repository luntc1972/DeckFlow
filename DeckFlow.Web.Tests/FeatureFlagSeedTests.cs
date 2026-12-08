using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using DeckFlow.Web.Services.FeatureFlags;
using Microsoft.Data.Sqlite;
using Xunit;

namespace DeckFlow.Web.Tests;

public sealed class FeatureFlagSeedTests : IDisposable
{
    [Theory]
    [InlineData("PostgresSeedSql")]
    [InlineData("SqliteSeedSql")]
    public void SeedSql_AllRows_MatchDefaults(string fieldName)
    {
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
        string sql = Assert.IsType<string>(typeof(FeatureFlagStore).GetField(fieldName, flags)?.GetRawConstantValue());
        var rows = Regex.Matches(sql, @"\('([^']+)',\s*(TRUE|FALSE|0|1)\)")
            .Select(match => new KeyValuePair<string, bool>(
                match.Groups[1].Value, match.Groups[2].Value is "TRUE" or "1"))
            .ToArray();
        var defaults = FeatureFlagStore.SeedDefaults;

        Assert.NotEmpty(rows);
        Assert.Equal(defaults.OrderBy(pair => pair.Key, StringComparer.Ordinal),
            rows.OrderBy(pair => pair.Key, StringComparer.Ordinal));
    }

    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"feature-flag-seed-{Guid.NewGuid():N}.db");

    public void Dispose()
    {
        SqliteConnection.ClearPool(new SqliteConnection($"Data Source={Path.GetFullPath(_dbPath)}"));
        if (File.Exists(_dbPath)) File.Delete(_dbPath);
    }

    [Fact]
    public async Task EnsureSchema_FreshDatabase_SeedsDeckModulesOff()
    {
        var flags = await BootstrapAsync();

        Assert.False(flags["tool.deck-modules.enabled"]);
    }

    [Fact]
    public async Task EnsureSchema_PreExistingDeckModulesOn_PreservesOn()
    {
        await BootstrapAsync();
        await SetDeckModulesAsync(true);

        var flags = await BootstrapAsync();

        Assert.True(flags["tool.deck-modules.enabled"]);
    }

    [Fact]
    public async Task EnsureSchema_PreExistingDeckModulesOff_PreservesOff()
    {
        await BootstrapAsync();
        await SetDeckModulesAsync(false);

        var flags = await BootstrapAsync();

        Assert.False(flags["tool.deck-modules.enabled"]);
    }

    [Fact]
    public async Task EnsureSchema_FreshDatabase_LeavesHelpFlagOn()
    {
        var flags = await BootstrapAsync();

        Assert.True(flags["tool.help.enabled"]);
    }

    [Fact]
    public void PostgresSeedSql_SeedsDeckModulesFlagOff()
    {
        var field = typeof(FeatureFlagStore).GetField("PostgresSeedSql", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        var sql = field?.GetValue(null) as string;

        Assert.Contains("('tool.deck-modules.enabled', FALSE)", sql);
    }

    [Fact]
    public async Task EnsureSchema_RetiredRows_AreNotSeededButExistingRowsSurvive()
    {
        var flags = await BootstrapAsync();
        var store = new FeatureFlagStore(_dbPath);
        foreach (var key in FeatureFlagCatalog.RetiredKeys)
        {
            Assert.False(flags.ContainsKey(key));
            await store.SetEnabledAsync(key, true);
        }

        flags = await BootstrapAsync();
        foreach (var key in FeatureFlagCatalog.RetiredKeys)
        {
            Assert.True(flags[key]);
        }
    }

    private async Task<System.Collections.Generic.IReadOnlyDictionary<string, bool>> BootstrapAsync()
    {
        var store = new FeatureFlagStore(_dbPath);
        await store.EnsureSchemaAsync();
        return await store.GetAllAsync();
    }

    private async Task SetDeckModulesAsync(bool enabled)
    {
        await using var connection = new SqliteConnection($"Data Source={Path.GetFullPath(_dbPath)}");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE feature_flags SET enabled = $enabled WHERE key = 'tool.deck-modules.enabled'";
        command.Parameters.AddWithValue("$enabled", enabled ? 1 : 0);
        await command.ExecuteNonQueryAsync();
    }
}
