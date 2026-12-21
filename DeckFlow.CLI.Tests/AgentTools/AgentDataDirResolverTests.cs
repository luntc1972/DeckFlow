using DeckFlow.CLI.AgentTools;
using Xunit;

namespace DeckFlow.Core.Tests.AgentTools;

public sealed class AgentDataDirResolverTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));

    public AgentDataDirResolverTests() => Directory.CreateDirectory(_directory);

    [Fact]
    public void Resolve_OptionWinsOverEnv() =>
        Assert.Equal(_directory, AgentDataDirResolver.Resolve(_directory, _ => "missing"));

    [Fact]
    public void Resolve_EnvUsedWhenNoOption() =>
        Assert.Equal(_directory, AgentDataDirResolver.Resolve(null, name => name == "MTG_DATA_DIR" ? _directory : null));

    [Fact]
    public void Resolve_NeitherSet_ThrowsNamingBoth()
    {
        var exception = Assert.Throws<AgentToolInputException>(() => AgentDataDirResolver.Resolve(null, _ => null));
        Assert.Contains("--data-dir", exception.Message);
        Assert.Contains("MTG_DATA_DIR", exception.Message);
    }

    [Fact]
    public void Resolve_MissingFolder_Throws()
    {
        var exception = Assert.Throws<AgentToolInputException>(() => AgentDataDirResolver.Resolve(Path.Combine(_directory, "missing"), _ => null));
        Assert.Contains("--data-dir", exception.Message);
        Assert.Contains("MTG_DATA_DIR", exception.Message);
    }

    [Fact]
    public void Resolve_RelativeFolder_ReturnsFullPath() =>
        Assert.Equal(Path.GetFullPath("."), AgentDataDirResolver.Resolve(".", _ => null));

    public void Dispose() => Directory.Delete(_directory, true);
}
