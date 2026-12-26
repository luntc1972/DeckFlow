using Bunit;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Studio.Models.Agent;
using DeckFlow.Studio.Shared.Agent;
using Microsoft.Extensions.DependencyInjection;

namespace DeckFlow.Studio.Tests;

/// <summary>Checks the mounted Workbench run header against a manual clock.</summary>
public sealed class AgentRunHeaderTests : BunitContext
{
    private static readonly AgentWorkbenchSnapshot Snapshot = new(false,
        new("run", "<b>Fixture run</b>", ["Commander"], AgentMode.Tune, "Revision 01", 1, 100, "<em>Active</em>",
            "Local", "Supervised (not enforced)", AgentPoolMode.OriginalOnly),
        [], [], [], [], [], [], []);

    private readonly ManualAgentTimeProvider _clock = new() { Zone = TimeZoneInfo.Utc };

    /// <summary>Registers the clock before mounting the header.</summary>
    public AgentRunHeaderTests()
    {
        Services.AddSingleton<TimeProvider>(_clock);
    }

    /// <summary>Checks whole-minute transitions and expiration on the same mounted header.</summary>
    [Fact]
    public async Task RunHeader_ClockAdvances_UpdatesAtCountdownBoundaries()
    {
        var snapshot = Snapshot with
        {
            Run = Snapshot.Run with { Deadline = _clock.GetUtcNow().AddMinutes(61), RunState = AgentWorkbenchRunState.Active }
        };
        var header = Render<RunHeader>(p => p.Add(x => x.Snapshot, snapshot));

        Assert.Equal("1 h 1 m left · ends 01:01", ClockText(header));
        await header.InvokeAsync(() => _clock.Advance(TimeSpan.FromMinutes(1)));
        Assert.Equal("1 h 0 m left · ends 01:01", ClockText(header));
        await header.InvokeAsync(() => _clock.Advance(TimeSpan.FromTicks(1)));
        Assert.Equal("59 m left · ends 01:01", ClockText(header));

        await header.InvokeAsync(() => _clock.Advance(TimeSpan.FromMinutes(59) - TimeSpan.FromTicks(1)));
        Assert.Equal("1 m left · ends 01:01", ClockText(header));
        await header.InvokeAsync(() => _clock.Advance(TimeSpan.FromTicks(1)));
        Assert.Equal("Less than 1 m left · ends 01:01", ClockText(header));
        await header.InvokeAsync(() => _clock.Advance(TimeSpan.FromMinutes(1) - TimeSpan.FromTicks(1)));
        Assert.Equal("Ended 01:01", ClockText(header));
    }

    /// <summary>Checks that changing snapshots replans or stops the countdown.</summary>
    [Fact]
    public async Task RunHeader_SnapshotGainsDeadlineThenFinalizes_StartsAndStopsCountdown()
    {
        var header = Render<RunHeader>(p => p.Add(x => x.Snapshot, Snapshot));
        Assert.DoesNotContain(header.FindAll(".run-meta dt"), term => term.TextContent == "Time left");

        var active = Snapshot with
        {
            Run = Snapshot.Run with { Deadline = _clock.GetUtcNow().AddMinutes(2), RunState = AgentWorkbenchRunState.Active }
        };
        header.Render(p => p.Add(x => x.Snapshot, active));
        Assert.Equal("2 m left · ends 00:02", ClockText(header));
        await header.InvokeAsync(() => _clock.Advance(TimeSpan.FromMinutes(1)));
        Assert.Equal("1 m left · ends 00:02", ClockText(header));

        var finalized = active with { Run = active.Run with { RunState = AgentWorkbenchRunState.Finalized } };
        header.Render(p => p.Add(x => x.Snapshot, finalized));
        Assert.Equal("Deadline 00:02", ClockText(header));
        var renderCount = header.RenderCount;
        await header.InvokeAsync(() => _clock.Advance(TimeSpan.FromMinutes(2)));
        Assert.Equal(renderCount, header.RenderCount);
        Assert.Equal("Deadline 00:02", ClockText(header));
    }

    [Fact]
    public async Task RunHeader_ParametersRearmWithUnchangedCountdown_FiresAtDeadline()
    {
        var now = _clock.GetUtcNow();
        var active = Snapshot with
        {
            Run = Snapshot.Run with { Deadline = now.AddSeconds(30), RunState = AgentWorkbenchRunState.Active }
        };
        var header = Render<RunHeader>(p => p.Add(x => x.Snapshot, active));
        Assert.Equal("Less than 1 m left · ends 00:00", ClockText(header));

        var updated = active with { Run = active.Run with { Deadline = now.AddTicks(1) } };
        header.Render(p => p.Add(x => x.Snapshot, updated));
        await header.InvokeAsync(() => _clock.Advance(TimeSpan.FromTicks(1)));

        Assert.Equal("Ended 00:00", ClockText(header));
    }

    /// <summary>Checks that the timer stops when the renderer disposes the header.</summary>
    [Fact]
    public async Task RunHeader_DisposedWithActiveTimer_StopsReadingClock()
    {
        var active = Snapshot with { Run = Snapshot.Run with { Deadline = _clock.GetUtcNow().AddMinutes(2) } };
        Render<RunHeader>(p => p.Add(x => x.Snapshot, active));
        await this.DisposeComponentsOnDispatcherAsync();

        var reads = 0;
        _clock.OnReadUtcNow = () => reads++;
        _clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(0, reads);
    }

    /// <summary>Checks that all counters share one metadata group and leave the run state intact.</summary>
    [Theory]
    [InlineData(10, 5, "30 observations left · 10 proposals left · 5 accepted revisions left")]
    [InlineData(1, 5, "30 observations left · 1 proposal left · 5 accepted revisions left")]
    [InlineData(0, 0, "30 observations left · 0 proposals left · accepted revisions not allowed")]
    public void RunHeader_ReportedBudget_ShowsAllCountersInOneEntry(
        int proposalsLeft, int revisionsLimit, string expected)
    {
        var snapshot = Snapshot with
        {
            Budget = [new("Observations", 0, 30, 30, false),
                new("Proposals", 10 - proposalsLeft, 10, proposalsLeft, proposalsLeft == 0),
                new("Accepted revisions", 0, revisionsLimit, revisionsLimit, revisionsLimit == 0)]
        };
        var header = Render<RunHeader>(parameters => parameters.Add(x => x.Snapshot, snapshot));

        var group = Assert.Single(header.FindAll(".run-meta > div"), entry =>
            entry.QuerySelector("dt")?.TextContent == "Budget left");
        Assert.Equal(expected, group.QuerySelector("dd")!.TextContent);
        Assert.Equal(snapshot.Run.State, header.Find(".run-state-pill").TextContent);
    }

    /// <summary>Checks that budget counters render as separate spans with unchanged combined text.</summary>
    [Fact]
    public void RunHeader_ReportedBudget_RendersOneSpanPerCounter()
    {
        var snapshot = Snapshot with
        {
            Budget = [new("Observations", 0, 30, 30, false),
                new("Proposals", 9, 10, 1, false),
                new("Accepted revisions", 0, 0, 0, false)]
        };
        var header = Render<RunHeader>(parameters => parameters.Add(x => x.Snapshot, snapshot));

        var group = Assert.Single(header.FindAll(".run-meta > div"), entry =>
            entry.QuerySelector("dt")?.TextContent == "Budget left");
        var budget = group.QuerySelector("dd")!;
        Assert.Equal(new[] { "30 observations left", "1 proposal left", "accepted revisions not allowed" },
            budget.QuerySelectorAll("span.budget-entry").Select(entry => entry.TextContent));
        Assert.Equal(AgentBudgetText.FormatHeader(snapshot.Budget), budget.TextContent);
    }

    /// <summary>Checks the existing metadata and Razor's encoding of untrusted fields.</summary>
    [Fact]
    public void RunHeader_RunMetadataIncludesMarkup_DisplaysLiteralText()
    {
        var header = Render<RunHeader>(p => p.Add(x => x.Snapshot, Snapshot));

        Assert.Equal("<b>Fixture run</b>", header.Find(".run-heading h1").TextContent);
        Assert.Equal("<em>Active</em>", header.Find(".run-state-pill").TextContent);
        Assert.Equal(new[] { "Tune", "Revision 01", "1 / 100 cards", "<em>Active</em>", "Supervised (not enforced)" },
            header.FindAll(".run-meta dd").Select(value => value.TextContent.Trim()));
    }

    private static string ClockText(IRenderedComponent<RunHeader> header)
    {
        var term = Assert.Single(header.FindAll(".run-meta dt"), term => term.TextContent == "Time left");
        return Assert.IsAssignableFrom<AngleSharp.Dom.IElement>(term.NextElementSibling).TextContent;
    }
}
