using System.Xml.Linq;
using DeckFlow.Core.CutLab;
using DeckFlow.Core.OracleTags;
using DeckFlow.Web.Services.CutLab;
using DeckFlow.Web.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DeckFlow.Web.Tests.OracleTags;

[Collection("AdminEnvSerial")]
public sealed class OracleTagRoleIndexProviderTests
{
    private static readonly Guid KnownId = Guid.Parse("92eed395-62ca-4293-882b-8565c40daab5");

    private static OracleTagRoleIndexProvider CreateProvider() =>
        new(_ => OracleTagRoleIndexJson.Serialize(new OracleTagRoleIndex(
            1, "2026-01-01", "2026-01-01", 2,
            new Dictionary<Guid, IReadOnlyList<string>> { [KnownId] = new[] { "draw" } })), "index.json");

    [Fact]
    public void GetRoles_KnownOracleId_ReturnsRoles()
    {
        var provider = CreateProvider();
        Assert.Equal(new[] { "draw" }, provider.GetRoles(KnownId));
        Assert.Equal(OracleTagRoleIndexLoadStatus.Loaded, provider.LoadStatus);
        Assert.Equal(2, provider.Index!.MapVersion);
    }

    [Fact]
    public void GetRoles_UnknownOracleId_ReturnsEmpty() =>
        Assert.Empty(CreateProvider().GetRoles(Guid.Empty));

    [Fact]
    public void Load_MissingFile_FailsOpenEmpty_StatusMissing() =>
        AssertFailed(new OracleTagRoleIndexProvider(_ => throw new FileNotFoundException(), "missing.json"),
            OracleTagRoleIndexLoadStatus.Missing);

    [Fact]
    public void Load_CorruptFile_FailsOpenEmpty_StatusCorrupt() =>
        AssertFailed(new OracleTagRoleIndexProvider(_ => "not json", "index.json"),
            OracleTagRoleIndexLoadStatus.Corrupt);

    [Fact]
    public void Load_IncompatibleVersion_FailsOpenEmpty_StatusIncompatibleVersion() =>
        AssertFailed(new OracleTagRoleIndexProvider(_ => "{\"formatVersion\":999}", "index.json"),
            OracleTagRoleIndexLoadStatus.IncompatibleVersion);

    [Fact]
    public void Load_CommittedIndex_Parses()
    {
        var provider = new OracleTagRoleIndexProvider(Path.Combine(RepoPaths.Root(), "DeckFlow.Hosting",
            "Data", "oracle-tag-role-index", "latest.json"));
        Assert.Equal(OracleTagRoleIndexLoadStatus.Loaded, provider.LoadStatus);
        Assert.NotNull(provider.Index);
        Assert.True(provider.Index.Roles.Count >= 10_000);
        Assert.Contains("draw", provider.GetRoles(KnownId));
    }

    [Fact]
    public void Csproj_IndexContent_CopyToPublishDirectoryPreserveNewest()
    {
        var project = XDocument.Load(Path.Combine(RepoPaths.Root(), "DeckFlow.Hosting", "DeckFlow.Hosting.csproj"));
        var content = Assert.Single(project.Descendants("Content"),
            item => ((string?)item.Attribute("Include"))?.Split(';').Contains(@"Data\oracle-tag-role-index\*.json") == true);
        Assert.Equal("PreserveNewest", (string?)content.Element("CopyToOutputDirectory"));
        Assert.Equal("PreserveNewest", (string?)content.Element("CopyToPublishDirectory"));
    }

    [Fact]
    public async Task RegisteredInWebDi_AsSingletonLoadingShippedIndex()
    {
        using var dataDirectory = new RealHostDataDirectory();
        await using var app = Program.BuildApp(new[] { "--contentRoot", Path.Combine(RepoPaths.Root(), "DeckFlow.Web") });
        using var scope = app.Services.CreateScope();
        var provider = Assert.IsType<OracleTagRoleIndexProvider>(
            scope.ServiceProvider.GetRequiredService<IOracleTagRoleIndexProvider>());
        Assert.Same(provider, app.Services.GetRequiredService<IOracleTagRoleIndexProvider>());
        Assert.Equal(OracleTagRoleIndexLoadStatus.Loaded, provider.LoadStatus);
        Assert.Equal(4, provider.Index!.MapVersion);
    }

    private static void AssertFailed(OracleTagRoleIndexProvider provider, OracleTagRoleIndexLoadStatus status)
    {
        Assert.Empty(provider.GetRoles(KnownId));
        Assert.Equal(status, provider.LoadStatus);
        Assert.Null(provider.Index);
    }
}
