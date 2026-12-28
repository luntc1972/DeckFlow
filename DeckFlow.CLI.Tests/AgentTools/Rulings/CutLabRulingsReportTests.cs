using DeckFlow.CLI.AgentTools.Rulings;
using DeckFlow.Core.CutLab;
using Xunit;

namespace DeckFlow.CLI.Tests.AgentTools.Rulings;

public sealed class CutLabRulingsReportTests
{
    [Theory]
    [InlineData(true, true, "", "commander", new string[] { "ramp" }, new string[] { "ramp" }, new string[] { }, new string[] { })]
    [InlineData(false, false, "CARD", "commander", new string[] { "ramp" }, new string[] { }, new string[] { "ramp" }, new string[] { })]
    [InlineData(false, false, "", "not-in-deck", new string[] { "ramp" }, new string[] { }, new string[] { "ramp" }, new string[] { })]
    [InlineData(true, false, "", "no-roles", new string[] { "enablers" }, new string[] { }, new string[] { "enablers" }, new string[] { })]
    [InlineData(true, false, "", null, new string[] { "enablers" }, new string[] { "enablers" }, new string[] { }, new string[] { })]
    [InlineData(true, false, "", "no-trigger-family", new string[] { "enablers", "interaction-targeted", "interaction-mass" }, new string[] { "draw", "interaction-targeted" }, new string[] { "enablers", "interaction-mass" }, new string[] { "draw" })]
    [InlineData(true, false, "", "interaction-conflict", new string[] { "interaction-targeted", "interaction-mass" }, new string[] { "draw", "interaction-targeted" }, new string[] { "interaction-mass" }, new string[] { "draw" })]
    [InlineData(true, false, "", "changed-by-cut-lab", new string[] { "ramp" }, new string[] { "draw", "lands" }, new string[] { "ramp" }, new string[] { "draw" })]
    public void Build_ReportedFacts_ClassifiesRulingInTableOrder(bool inPool, bool isCommander, string commander,
        string? reason, string[] add, string[] roles, string[] missingAdds, string[] remainingRemoves)
    {
        var ruling = Ruling("Card", add, ["draw"]);
        var facts = new CutLabAnalysisFacts
        {
            State = new CutLabState
            {
                Commander = commander,
                Pool = inPool ? [new CutLabPoolCard { Name = "CARD", IsCommander = isCommander }] : [],
            },
            RoleAssignmentsByCardName = new Dictionary<string, IReadOnlyList<string>> { ["card"] = roles },
        };

        var report = CutLabRulingsReport.Build("deck", "folder", [ruling], facts);

        if (reason is null)
        {
            Assert.Empty(report.NotApplied);
            var item = Assert.Single(report.Applied);
            Assert.Equal(ruling.Name, item.Card);
            Assert.Equal(ruling.Add, item.Add);
            Assert.Equal(ruling.Remove, item.Remove);
            Assert.Equal(roles, item.ReportedRoles);
            Assert.False(item.NameChecked);
            return;
        }

        Assert.Empty(report.Applied);
        var skipped = Assert.Single(report.NotApplied);
        Assert.Equal(ruling.Name, skipped.Card);
        Assert.Equal(ruling.Add, skipped.Add);
        Assert.Equal(ruling.Remove, skipped.Remove);
        Assert.Equal(roles, skipped.ReportedRoles);
        Assert.False(skipped.NameChecked);
        Assert.Equal(reason, skipped.Reason);
        Assert.False(string.IsNullOrWhiteSpace(skipped.Explanation));
        Assert.Equal(missingAdds, skipped.MissingAdds);
        Assert.Equal(remainingRemoves, skipped.RemainingRemoves);
    }

    [Fact]
    public void Build_ActiveTriggerFamilyWithMissingEnablers_ReportsChangedByCutLab()
    {
        var ruling = Ruling("Card", ["enablers"], []);
        var facts = new CutLabAnalysisFacts
        {
            State = new CutLabState { Pool = [new CutLabPoolCard { Name = "Card" }] },
            RoleAssignmentsByCardName = new Dictionary<string, IReadOnlyList<string>> { ["card"] = ["draw"] },
            ActiveTriggerFamilies = ["landfall"],
        };

        var report = CutLabRulingsReport.Build("deck", "folder", [ruling], facts);

        Assert.Empty(report.Applied);
        var skipped = Assert.Single(report.NotApplied);
        Assert.Equal("changed-by-cut-lab", skipped.Reason);
        Assert.Equal(new[] { "enablers" }, skipped.MissingAdds);
    }

    [Fact]
    public void Build_RemovesRoleAlreadyAbsent_AppliesRuling()
    {
        var report = CutLabRulingsReport.Build("deck", "folder", [Ruling("Card", [], ["draw"])],
            FactsWithRamp("Card"));

        Assert.Equal("Card", Assert.Single(report.Applied).Card);
        Assert.Empty(report.NotApplied);
    }

    [Fact]
    public void Build_TwoFacedRuling_MatchesFrontFacePoolAndRoles()
    {
        var report = CutLabRulingsReport.Build("deck", "folder", [Ruling("Front // Back", ["ramp"], [])],
            FactsWithRamp("Front"));

        Assert.Equal("Front // Back", Assert.Single(report.Applied).Card);
        Assert.Empty(report.NotApplied);
    }

    [Fact]
    public void Build_InterleavedOutcomes_PreservesSavedOrderWithinEachList()
    {
        DeckRuling[] rulings =
        [
            Ruling("Zulu", ["ramp"], []),
            Ruling("Yankee", ["ramp"], []),
            Ruling("Beta", ["ramp"], []),
            Ruling("Alpha", ["ramp"], []),
        ];

        var report = CutLabRulingsReport.Build("deck", "folder", rulings, FactsWithRamp("Zulu", "Beta"));

        Assert.Equal(new[] { "Zulu", "Beta" }, report.Applied.Select(item => item.Card));
        Assert.Equal(new[] { "Yankee", "Alpha" }, report.NotApplied.Select(item => item.Card));
    }

    private static DeckRuling Ruling(string name, IReadOnlyList<string> add, IReadOnlyList<string> remove) => new()
    {
        Name = name,
        Add = add,
        Remove = remove,
        Reason = "Test ruling.",
        SavedAtUtc = DateTimeOffset.UnixEpoch,
        NameChecked = false,
        FromEveryDeckRuling = false,
    };

    private static CutLabAnalysisFacts FactsWithRamp(params string[] pool) => new()
    {
        State = new CutLabState { Pool = pool.Select(name => new CutLabPoolCard { Name = name }).ToArray() },
        RoleAssignmentsByCardName = pool.ToDictionary(name => name, _ => (IReadOnlyList<string>)["ramp"]),
    };
}
