using Bunit;
using DeckFlow.Studio.Shared.Agent;

namespace DeckFlow.Studio.Tests;

/// <summary>Checks the visible descriptions attached to limited proposal actions.</summary>
public sealed class AgentLimitReasonTests : BunitContext
{
    /// <summary>Checks that equal limit text is rendered once and describes both disabled buttons.</summary>
    [Fact]
    public void Render_CompareAndObserveShareLimit_LinksBothToOneVisibleHint()
    {
        const string reason = "No accepted revisions left in this run.";
        var actions = Render<ProposalActions>(parameters => parameters
            .Add(component => component.Compare, (true, false))
            .Add(component => component.Observe, (true, false))
            .Add(component => component.CompareLimitReason, reason)
            .Add(component => component.ObserveLimitReason, reason)
            .Add(component => component.PrimaryHintOnly, true));

        var compare = AssertVisibleReason(actions, "Compare", reason);
        Assert.Equal(compare, AssertVisibleReason(actions, "Request more observations", reason));
        Assert.Single(actions.FindAll("[id]"), element => element.TextContent.Trim() == reason);
        Assert.DoesNotContain("Action unavailable for this proposal.", actions.Markup);
    }

    /// <summary>Checks that the catalog reason replaces ineligibility for Accept and stays distinct from Compare.</summary>
    [Fact]
    public void Render_AcceptAndCompareHaveDifferentLimits_LinksEachToItsOwnVisibleHint()
    {
        const string acceptReason = "No accepted revisions left in this run.";
        const string compareReason = "Observations are not allowed in this run.";
        var actions = Render<ProposalActions>(parameters => parameters
            .Add(component => component.Accept, (true, false))
            .Add(component => component.Compare, (true, false))
            .Add(component => component.AcceptLimitReason, acceptReason)
            .Add(component => component.CompareLimitReason, compareReason)
            .Add(component => component.NoEligibleProposal, true)
            .Add(component => component.PrimaryHintOnly, true));

        var accept = AssertVisibleReason(actions, "Accept", acceptReason);
        Assert.NotEqual(accept, AssertVisibleReason(actions, "Compare", compareReason));
        Assert.DoesNotContain("No proposal is eligible to accept.", actions.Markup);
    }

    private static string AssertVisibleReason(IRenderedComponent<ProposalActions> actions, string label, string reason)
    {
        var button = actions.FindAll("button").Single(element => element.TextContent.Trim() == label);
        Assert.True(button.HasAttribute("disabled"));
        var description = button.GetAttribute("aria-describedby");
        Assert.False(string.IsNullOrWhiteSpace(description));
        var hint = actions.Find($"#{description}");
        Assert.Equal(reason, hint.TextContent.Trim());
        Assert.False(hint.HasAttribute("hidden"));
        Assert.DoesNotContain("visually-hidden", hint.ClassList);
        return Assert.IsType<string>(hint.Id);
    }
}
