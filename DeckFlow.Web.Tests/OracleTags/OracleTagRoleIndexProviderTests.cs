using System.Xml.Linq;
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
        var provider = new OracleTagRoleIndexProvider(Path.Combine(RepoRoot(), "DeckFlow.Web",
            "Data", "oracle-tag-role-index", "latest.json"));
        Assert.Equal(OracleTagRoleIndexLoadStatus.Loaded, provider.LoadStatus);
        Assert.NotNull(provider.Index);
        Assert.True(provider.Index.Roles.Count >= 10_000);
        Assert.Contains("draw", provider.GetRoles(KnownId));
    }

    [Fact]
    public void Csproj_IndexContent_CopyToPublishDirectoryNever()
    {
        var project = XDocument.Load(Path.Combine(RepoRoot(), "DeckFlow.Web", "DeckFlow.Web.csproj"));
        var content = Assert.Single(project.Descendants("Content"),
            item => (string?)item.Attribute("Update") == @"Data\oracle-tag-role-index\*.json");
        Assert.Equal("PreserveNewest", (string?)content.Element("CopyToOutputDirectory"));
        Assert.Equal("Never", (string?)content.Element("CopyToPublishDirectory"));
    }

    [Fact]
    public async Task NotRegisteredInWebDi()
    {
        using var dataDirectory = new RealHostDataDirectory();
        await using var app = Program.BuildApp(Array.Empty<string>());
        using var scope = app.Services.CreateScope();
        Assert.Null(scope.ServiceProvider.GetService<IOracleTagRoleIndexProvider>());
    }

    private static void AssertFailed(OracleTagRoleIndexProvider provider, OracleTagRoleIndexLoadStatus status)
    {
        Assert.Empty(provider.GetRoles(KnownId));
        Assert.Equal(status, provider.LoadStatus);
        Assert.Null(provider.Index);
    }

    private static string RepoRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "DeckFlow.sln")))
            directory = directory.Parent;
        Assert.NotNull(directory);
        return directory.FullName;
    }
}
