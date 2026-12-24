using DeckFlow.Studio.Models.Agent;

namespace DeckFlow.Studio.Tests;

/// <summary>Checks the shared budget display text.</summary>
public sealed class AgentBudgetTextTests
{
    /// <summary>Checks singular labels for all budget categories.</summary>
    [Theory]
    [InlineData("Observations", "1 observation left")]
    [InlineData("Proposals", "1 proposal left")]
    [InlineData("Accepted revisions", "1 accepted revision left")]
    public void FormatHeader_OneRemaining_UsesSingularLabel(string label, string expected)
    {
        Assert.Equal(expected, AgentBudgetText.FormatHeader([new(label, 2, 3, 1, false)]));
    }

    /// <summary>Checks the text for the threshold and spent and disabled counters.</summary>
    [Theory]
    [InlineData(79, 100, 21, false, "79 / 100 used · 21 remaining")]
    [InlineData(80, 100, 20, false, "80 / 100 used · 20 remaining · Low")]
    [InlineData(10, 10, 0, true, "10 / 10 used · 0 remaining · Exhausted")]
    [InlineData(0, 0, 0, true, "Not allowed in this run")]
    public void FormatCounter_ReportedUsage_ShowsBudgetText(int used, int limit, int remaining, bool exhausted, string expected)
    {
        Assert.Equal(expected, AgentBudgetText.FormatCounter(new("Proposals", used, limit, remaining, exhausted)));
    }
}
