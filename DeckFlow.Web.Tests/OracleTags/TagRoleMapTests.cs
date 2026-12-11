using DeckFlow.Core.OracleTags;
using DeckFlow.Web.Services.CutLab;
using Xunit;

namespace DeckFlow.Web.Tests.OracleTags;

public sealed class TagRoleMapTests
{
    [Fact]
    public void TagRoleMap_AllRoleKeys_AreCutLabRoleKeys()
    {
        DirectoryInfo? directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "DeckFlow.sln")))
            directory = directory.Parent;
        Assert.NotNull(directory);

        var path = Path.Combine(directory.FullName, "DeckFlow.Web", "Data", "oracle-tag-role-index", "tag-role-map.json");
        var map = OracleTagRoleMap.Parse(File.ReadAllText(path));
        Assert.NotEmpty(map.Entries);
        Assert.All(map.Entries, entry =>
        {
            Assert.Contains(entry.RoleKey, CutLabRoleKeys.Display);
            Assert.NotEqual(CutLabRoleKeys.Residual, entry.RoleKey);
        });
        Assert.Equal(map.Entries.Count, map.Entries.Select(entry => entry.TagId).Distinct().Count());
    }
}
