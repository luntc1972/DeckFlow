using DeckFlow.Core.Agent;
using DeckFlow.Studio.Services.Agent;

namespace DeckFlow.Studio.Tests.Services.Agent;

public sealed class AgentRunDisplayNameTests
{
    private static readonly Guid RunId = Guid.Parse("01234567-89ab-cdef-0123-456789abcdef");
    private static readonly DateTimeOffset Start = new(2026, 12, 25, 8, 9, 57, TimeSpan.Zero);

    [Fact]
    public void Format_TwoCommandersWithStart_JoinsCommandersAndIncludesModeAndMinute()
    {
        Assert.Equal("Alpha + Beta · Tune · 2026-12-25 08:09",
            AgentRunDisplayName.Format(RunId, ["Alpha", "Beta"], AgentMode.Tune, Start, TimeZoneInfo.Utc));
    }

    [Fact]
    public void Format_OneCommanderWithStart_IncludesCommanderModeAndStart()
    {
        Assert.Equal("Alpha · Tune · 2026-12-25 08:09",
            AgentRunDisplayName.Format(RunId, ["Alpha"], AgentMode.Tune, Start, TimeZoneInfo.Utc));
    }

    [Fact]
    public void Format_NoCommandersWithStart_IncludesModeAndStart()
    {
        Assert.Equal("Tune · 2026-12-25 08:09",
            AgentRunDisplayName.Format(RunId, null, AgentMode.Tune, Start, TimeZoneInfo.Utc));
    }

    [Fact]
    public void Format_CommanderWithoutStart_IncludesCommanderAndMode()
    {
        Assert.Equal("Alpha · Tune",
            AgentRunDisplayName.Format(RunId, ["Alpha"], AgentMode.Tune, null, TimeZoneInfo.Utc));
    }

    [Fact]
    public void Format_NoCommandersOrStart_UsesShortId()
    {
        Assert.Equal("Run 01234567",
            AgentRunDisplayName.Format(RunId, [], AgentMode.Tune, null, TimeZoneInfo.Utc));
    }

    [Fact]
    public void Format_StoredDisplayName_UsesStoredName()
    {
        Assert.Equal("Stored name",
            AgentRunDisplayName.Format(RunId, ["Alpha"], AgentMode.Tune, Start, TimeZoneInfo.Utc, "Stored name"));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" \t")]
    public void Format_BlankStoredDisplayName_UsesDerivedName(string displayName)
    {
        Assert.Equal("Alpha · Tune · 2026-12-25 08:09",
            AgentRunDisplayName.Format(RunId, ["Alpha"], AgentMode.Tune, Start, TimeZoneInfo.Utc, displayName));
    }

    [Fact]
    public void Format_ExplicitTimeZone_UsesSuppliedOffset()
    {
        var zone = TimeZoneInfo.CreateCustomTimeZone("UTC−10", TimeSpan.FromHours(-10), "UTC−10", "UTC−10");
        Assert.Equal("Tune · 2026-12-24 22:09",
            AgentRunDisplayName.Format(RunId, null, AgentMode.Tune, Start, zone));
    }
}
