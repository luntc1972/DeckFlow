using DeckFlow.Core.CutLab;
using DeckFlow.Core.OracleTags;
using DeckFlow.Web.Services.CutLab;
using Xunit;

namespace DeckFlow.Web.Tests.OracleTags;

public sealed class TagRoleMapTests
{
    [Fact]
    public void TagRoleMap_AllRoleKeys_AreCutLabRoleKeys()
    {
        var map = LoadShippedMap();
        Assert.NotEmpty(map.Entries);
        Assert.All(map.Entries, entry =>
        {
            Assert.Contains(entry.RoleKey, CutLabRoleKeys.Scorable);
        });
        Assert.Equal(map.Entries.Count, map.Entries.Select(entry => entry.TagId).Distinct().Count());
    }

    [Fact]
    public void TagRoleMap_ShippedFile_IsRevisionFour()
    {
        var map = LoadShippedMap();

        Assert.Equal(4, map.Version);
        Assert.Equal(10, map.Entries.Count);
    }

    [Fact]
    public void TagRoleMap_ShippedEntries_OmitAlternateWinConditionAndWincons()
    {
        var map = LoadShippedMap();
        var alternateWinConditionTagId = Guid.Parse("67db1fb0-26bd-49a0-9766-84ed4069dbdd");

        Assert.DoesNotContain(map.Entries, entry => entry.Slug == "alternate-win-condition"
            || entry.TagId == alternateWinConditionTagId
            || entry.RoleKey == "wincons");
    }

    [Fact]
    public void TagRoleMap_ShippedRoleOverrides_RemoveMassInteractionFromAmalia()
    {
        var map = LoadShippedMap();
        var roleOverride = Assert.Single(map.RoleOverrides);

        Assert.Equal(Guid.Parse("85eefda9-4aab-467d-a08c-be026cb8ff42"), roleOverride.OracleId);
        Assert.Empty(roleOverride.Add);
        Assert.Equal("interaction-mass", Assert.Single(roleOverride.Remove));
    }

    [Fact]
    public void TagRoleMap_AllOverrideRoles_AreCutLabRoleKeys()
    {
        var map = LoadShippedMap();

        Assert.All(map.RoleOverrides.SelectMany(item => item.Add.Concat(item.Remove)),
            role => Assert.Contains(role, CutLabRoleKeys.Scorable));
    }

    [Fact]
    public void TagRoleMap_ShippedFilters_MatchTheApprovedRules()
    {
        var map = LoadShippedMap();

        Assert.Collection(map.RoleFilters,
            partner =>
            {
                Assert.Equal(("tutor", "partner-with-fetch"), (partner.RoleKey, partner.Filter));
                Assert.Equal(Guid.Parse("a159b9d1-a24e-495f-bc26-4ae5fdf3f1ee"),
                    Assert.Single(partner.OnlyWhenSourcesWithin));
            },
            opponent => AssertUnconditional(opponent, "tutor", "opponent-library-search"),
            landcycling => AssertUnconditional(landcycling, "tutor", "landcycling-only-search"),
            cycling => AssertUnconditional(cycling, "draw", "cycling-only-draw"));

        static void AssertUnconditional(OracleTagRoleFilter item, string role, string filter)
        {
            Assert.Equal((role, filter), (item.RoleKey, item.Filter));
            Assert.Empty(item.OnlyWhenSourcesWithin);
        }
    }

    [Fact]
    public void TagRoleMap_ShippedIndexMapVersion_MatchesShippedMap()
    {
        var path = Path.Combine(RepoPaths.Root(), "DeckFlow.Hosting", "Data", "oracle-tag-role-index", "latest.json");
        using var index = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));

        Assert.Equal(LoadShippedMap().Version, index.RootElement.GetProperty("mapVersion").GetInt32());
    }

    [Fact]
    public void TagRoleMap_ShippedEntries_MapSilenceToProtection()
    {
        var entry = Assert.Single(LoadShippedMap().Entries, entry => entry.Slug == "silence");

        Assert.Equal(Guid.Parse("a84ab2de-07aa-493c-935d-3e4eafd45ed1"), entry.TagId);
        Assert.Equal("protection", entry.RoleKey);
        Assert.False(entry.IncludeDescendants);
        Assert.Empty(entry.ExcludeTagIds);
    }

    [Theory]
    [InlineData("8aed54cb-d1bb-45ad-adbe-38e55d84ff31")] // Silence
    [InlineData("26d3a818-7faf-443a-a6bd-9773edaedf17")] // Orim's Chant
    [InlineData("c749f23c-40c0-4159-b84c-a70cbb062c14")] // Grand Abolisher
    public void TagRoleMap_ShippedIndex_GrantsProtectionToSilenceCards(string oracleId)
    {
        var path = Path.Combine(RepoPaths.Root(), "DeckFlow.Hosting", "Data", "oracle-tag-role-index", "latest.json");
        using var index = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
        var roles = index.RootElement.GetProperty("roles").GetProperty(oracleId);

        Assert.Contains(roles.EnumerateArray(), role => role.GetString() == "protection");
    }

    [Fact]
    public void TagRoleMap_ShippedIndex_ReflectsShippedRoleOverrides()
    {
        var map = LoadShippedMap();
        var path = Path.Combine(RepoPaths.Root(), "DeckFlow.Hosting", "Data", "oracle-tag-role-index", "latest.json");
        using var index = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
        var rolesByOracleId = index.RootElement.GetProperty("roles");

        foreach (var roleOverride in map.RoleOverrides)
        {
            var roles = rolesByOracleId.TryGetProperty(roleOverride.OracleId.ToString(), out var indexedRoles)
                ? indexedRoles.EnumerateArray().Select(role => role.GetString()).ToArray()
                : Array.Empty<string?>();

            foreach (var role in roleOverride.Remove)
                Assert.DoesNotContain(role, roles);

            foreach (var role in roleOverride.Add)
                Assert.Contains(role, roles);
        }
    }

    [Fact]
    public void TagRoleMap_ShippedEntries_HaveExactlyTheApprovedExclusions()
    {
        var map = LoadShippedMap();
        var expectedExclusions = new Dictionary<Guid, Guid[]>
        {
            [Guid.Parse("c768d2ec-3264-4a90-a98f-bea8467857d3")] =
            [
                Guid.Parse("cc2644e4-57c6-46f7-a69c-0cd82dbf2e9d"),
                Guid.Parse("f092d281-91b4-4349-bd5a-9274f20f2c20"),
                Guid.Parse("882a62e0-06f9-4487-9e4d-e107605b6caa"),
                Guid.Parse("195e38b3-9ec0-42eb-8dbd-0e89c4dec2e0"),
            ],
            [Guid.Parse("6e2cdc7c-b02c-4b59-a171-f93723721b79")] =
            [
                Guid.Parse("4d202360-ddd6-4a59-a0b5-29c506e8d14b"),
                Guid.Parse("a8d1455c-431c-473d-ac75-507f048da34c"),
            ],
            [Guid.Parse("82b824ad-648f-467f-a190-2e0fa9a795d2")] =
            [
                Guid.Parse("bc974524-4a64-4826-85fc-1770e1b06baa"),
                Guid.Parse("771fe94d-7241-4ad4-8397-3f216280801a"),
                Guid.Parse("296e1941-a9ba-4c6e-9548-c1efe2d67a8f"),
                Guid.Parse("4389dbae-ebcc-471e-a84a-637e3267bec5"),
            ],
        };

        foreach (var (tagId, exclusions) in expectedExclusions)
        {
            var entry = Assert.Single(map.Entries, entry => entry.TagId == tagId);
            Assert.Equal<Guid>(exclusions, entry.ExcludeTagIds);
        }

        Assert.All(map.Entries.Where(entry => !expectedExclusions.ContainsKey(entry.TagId)),
            entry => Assert.Empty(entry.ExcludeTagIds));
    }

    private static OracleTagRoleMap LoadShippedMap()
    {
        var path = Path.Combine(RepoPaths.Root(), "DeckFlow.Hosting", "Data", "oracle-tag-role-index", "tag-role-map.json");
        return OracleTagRoleMap.Parse(File.ReadAllText(path));
    }
}
