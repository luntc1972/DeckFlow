using Bunit;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Studio.Models.Agent;
using DeckFlow.Studio.Services.Agent;
using DeckFlow.Studio.Shared.Agent;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DeckFlow.Studio.Tests;

/// <summary>Checks run limit banner copy and visibility.</summary>
public sealed class AgentRunLimitBannerTests : BunitContext
{
    private readonly ManualAgentTimeProvider _clock = new()
    {
        Zone = TimeZoneInfo.CreateCustomTimeZone("UTC-07", TimeSpan.FromHours(-7), "UTC-07", "UTC-07")
    };

    /// <summary>Registers the clock used for local banner times.</summary>
    public AgentRunLimitBannerTests() => Services.AddSingleton<TimeProvider>(_clock);

    /// <summary>Checks that the deadline takes precedence and uses the configured local date.</summary>
    [Theory]
    [InlineData(-1, "This run reached its deadline at 16:00.")]
    [InlineData(-25, "This run reached its deadline at 30 Dec 16:00.")]
    public void Render_ReportedDeadlineAndSpentBudget_ShowsDeadlineInLocalTime(int hours, string expected)
    {
        var banner = RenderBanner(AgentWorkbenchRunState.DeadlineExpired, false, true, true,
            deadline: _clock.GetUtcNow().AddHours(hours));

        Assert.Equal("Deadline passed", banner.Find("h2").TextContent);
        Assert.Equal(expected, banner.Find(".run-limit-banner p").TextContent.Trim());
        Assert.Equal("Start a new run", Assert.Single(banner.FindAll("button")).TextContent.Trim());
        Assert.Contains("You can still read the deck and revisions.", banner.Markup);
        Assert.False(banner.Find("[role='status']").HasAttribute("aria-live"));
    }

    [Fact]
    public void StudioSource_DeadlineFormatting_DoesNotSliceEndedPrefix()
    {
        var studio = GetStudioDirectory();
        var sources = Directory.EnumerateFiles(studio, "*", SearchOption.AllDirectories)
            .Where(path => Path.GetExtension(path) is ".razor" or ".cs");

        foreach (var source in sources)
        {
            Assert.False(File.ReadAllText(source).Contains("\"Ended \".Length", StringComparison.Ordinal),
                $"{source} slices the formatted deadline prefix. Use AgentRunClockText.FormatLocalTime.");
        }
    }

    private static string GetStudioDirectory()
    {
        DirectoryInfo? root = new(AppContext.BaseDirectory);
        while (root is not null && !Directory.Exists(Path.Combine(root.FullName, "DeckFlow.Studio")))
        {
            root = root.Parent;
        }

        var source = Assert.IsType<DirectoryInfo>(root);
        return Path.Combine(source.FullName, "DeckFlow.Studio");
    }

    /// <summary>Checks known, unknown, and zero-limit budget copy.</summary>
    [Theory]
    [InlineData(1, true, 1, true, "Proposals ran out at 16:00. Accepted revisions ran out at 30 Dec 16:00.")]
    [InlineData(1, false, 1, true, "Proposals are used up. Accepted revisions ran out at 30 Dec 16:00.")]
    [InlineData(1, false, 1, false, "Proposals are used up. Accepted revisions are used up.")]
    [InlineData(0, false, 1, true, "Proposals are not allowed in this run. Accepted revisions ran out at 30 Dec 16:00.")]
    [InlineData(0, false, 0, false, "Proposals are not allowed in this run. Accepted revisions are not allowed in this run.")]
    public void Render_BothCountersSpent_ShowsEachBudgetSentence(int proposals, bool proposalsTime,
        int revisions, bool revisionsTime, string expected)
    {
        var now = _clock.GetUtcNow();
        var banner = RenderBanner(AgentWorkbenchRunState.BudgetExhausted, false, true, true,
            proposals, revisions, proposalsTime ? now.AddHours(-1) : null, revisionsTime ? now.AddHours(-25) : null);

        Assert.Equal("Budget exhausted", banner.Find("h2").TextContent);
        Assert.Equal(expected, banner.Find(".run-limit-banner p").TextContent.Trim());
        Assert.Equal("Start a new run", Assert.Single(banner.FindAll("button")).TextContent.Trim());
    }

    /// <summary>Checks that the live status container exists before any banner appears.</summary>
    [Theory]
    [InlineData(AgentWorkbenchRunState.Active, false, false, false)]
    [InlineData(AgentWorkbenchRunState.Active, false, true, false)]
    [InlineData(AgentWorkbenchRunState.Finalized, false, true, true)]
    [InlineData(AgentWorkbenchRunState.BudgetExhausted, true, true, true)]
    public void Render_NoApplicableLimit_LeavesStatusContainerEmpty(AgentWorkbenchRunState state, bool preview,
        bool proposalsSpent, bool revisionsSpent)
    {
        var banner = RenderBanner(state, preview, proposalsSpent, revisionsSpent);

        Assert.Empty(banner.Find("[role='status']").TextContent.Trim());
        Assert.Empty(banner.FindAll("button"));
    }

    private IRenderedComponent<RunLimitBanner> RenderBanner(AgentWorkbenchRunState state, bool preview,
        bool proposalsSpent, bool revisionsSpent, int proposals = 1, int revisions = 1,
        DateTimeOffset? proposalsTime = null, DateTimeOffset? revisionsTime = null, DateTimeOffset? deadline = null)
    {
        var now = _clock.GetUtcNow();
        var status = new AgentRunStatusSummary
        {
            State = state,
            CurrentRevisionId = Guid.Empty,
            Deadline = deadline ?? now.AddHours(1),
            Budget = new()
            {
                Observations = new(),
                Proposals = new() { Limit = proposals, Exhausted = proposalsSpent },
                AcceptedRevisions = new() { Limit = revisions, Exhausted = revisionsSpent }
            }
        };
        var limit = new AgentRunLimitState(status, now, _clock.LocalTimeZone, preview,
            proposalsRanOutAt: proposalsTime, acceptedRevisionsRanOutAt: revisionsTime);
        var header = new AgentRunHeader("run", "Run", [], AgentMode.Tune, "Revision", 0, null,
            "", "", "", AgentPoolMode.OriginalOnly)
        {
            Deadline = status.Deadline
        };
        var snapshot = new AgentWorkbenchSnapshot(preview, header, [], [], [], [],
            [new("Proposals", proposals, proposals, 0, proposalsSpent),
                new("Accepted revisions", revisions, revisions, 0, revisionsSpent)], [], []);

        return Render<RunLimitBanner>(parameters => parameters
            .Add(component => component.Snapshot, snapshot)
            .Add(component => component.Limit, limit.Kind == AgentRunLimitState.LimitKind.None ? null : limit.RunState)
            .Add(component => component.ProposalsRanOutAt, limit.ProposalsRanOutAt)
            .Add(component => component.AcceptedRevisionsRanOutAt, limit.AcceptedRevisionsRanOutAt));
    }
}
