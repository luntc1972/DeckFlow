using System.Text.Json;
using DeckFlow.Core.CutLab;
using DeckFlow.Core.Manabase;
using DeckFlow.Web.Models.CutLab;
using Xunit;
using static DeckFlow.Web.Tests.CutLabSimFinalRolesReport.CutLabSimRolesCapture;

namespace DeckFlow.Web.Tests.CutLabSimFinalRolesReport;

public sealed class CutLabSimRolesChecksTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);
    private static readonly string Fingerprint = new('a', 64);

    [Fact]
    public void Parse_MissWithOverridesAndSpells_PreservesRenderedFields()
    {
        CutLabSimRolesTrace trace = Assert.IsType<CutLabSimRolesTrace>(CutLabSimRolesTrace.Parse(
            $"2026-12-13T12:00:00.100Z       Cut Lab sim plan roles BuildSnapshot single request final miss 012345abcdef {Fingerprint}"
            + """ Niv-Mizzet, Parun [{"Name":"Boseiju, Who Endures","Roles":["engines"]}] Urza's Saga:Engine, TutorCombo:False|Name [Part]: Subtitle:Interaction:True"""));

        Assert.Equal(Start.AddMilliseconds(100), trace.LoggedUtc);
        Assert.Equal("BuildSnapshot", trace.Operation);
        Assert.Equal("single", trace.ListRole);
        Assert.Equal("request", trace.RequestId);
        Assert.Equal("final", trace.Mode);
        Assert.Equal("miss", trace.CacheHit);
        Assert.Equal("012345abcdef", trace.CacheKey);
        Assert.Equal(Fingerprint, trace.ListFingerprint);
        Assert.Equal("Niv-Mizzet, Parun", trace.Commanders);
        Assert.Equal("Boseiju, Who Endures", trace.Overrides!.Value[0].GetProperty("Name").GetString());
        Assert.Equal((PlanRole.Engine | PlanRole.TutorCombo, false), trace.Spells["Urza's Saga"]);
        Assert.Equal((PlanRole.Interaction, true), trace.Spells["Name [Part]: Subtitle"]);
    }

    [Fact]
    public void Parse_HitWithoutCommandersOverridesOrSpells_KeepsFieldsEmpty()
    {
        CutLabSimRolesTrace trace = Assert.IsType<CutLabSimRolesTrace>(CutLabSimRolesTrace.Parse(
            $"2026-12-13T12:00:00.100Z   Cut Lab sim plan roles BuildSnapshot single request legacy hit 012345abcdef {Fingerprint}   "));

        Assert.Equal(string.Empty, trace.Commanders);
        Assert.Null(trace.Overrides);
        Assert.Empty(trace.Spells);
        Assert.Null(CutLabSimRolesTrace.Parse("2026-12-13T12:00:00.100Z   Unrelated debug message"));
    }

    [Fact]
    public void Parse_MalformedTrace_Throws()
    {
        Assert.Throws<FormatException>(() => CutLabSimRolesTrace.Parse(
            $"2026-12-13T12:00:00.100Z Cut Lab sim plan roles BuildSnapshot single request final miss 012345abcdef {Fingerprint}  [] Card:Engine:bad"));
    }

    [Fact]
    public void GroupRequests_SerialCapture_IgnoresPreparationAndLaterTraffic()
    {
        Request[] windows = Windows();
        List<string> failures = [];
        CutLabSimRolesTrace[] traces =
        [
            Trace(41, "what-if"),
            Trace(-1, "preparation"),
            Trace(46, "later-capture"),
            Trace(47, "later-capture"),
            Trace(3, "edit"),
            Trace(2, "edit"),
            Trace(21, "cut"),
            Trace(31, "page"),
        ];

        Request[] unordered = windows.Reverse().ToArray();
        CutLabSimRolesTrace[] selected = CutLabSimRolesChecks.SelectCaptureTraces(traces, unordered, out int ignoredGroups);
        var grouped = CutLabSimRolesChecks.GroupRequests(selected, unordered, failures.Add);

        Assert.Empty(failures);
        Assert.Equal(2, ignoredGroups);
        Assert.Equal(new[] { 2d, 3d }, grouped[1].Select(trace => (trace.LoggedUtc - Start).TotalSeconds));
        Assert.Empty(grouped[2]);
        Assert.Equal("cut", Assert.Single(grouped[3]).RequestId);
        Assert.Equal("page", Assert.Single(grouped[4]).RequestId);
        Assert.Equal("what-if", Assert.Single(grouped[5]).RequestId);
    }

    [Fact]
    public void GroupRequests_InsideSpanOutsideWindows_ReportsEachGroupIncludingBoundaryOverlap()
    {
        List<string> failures = [];
        Request[] windows = Windows();
        CutLabSimRolesTrace[] traces =
        [
            Trace(7, "request-gap"),
            Trace(-1, "crossing-start"),
            Trace(1, "crossing-start"),
            Trace(45, "tolerance") with { LoggedUtc = Start.AddSeconds(45).AddMilliseconds(250) },
            Trace(46, "outside") with { LoggedUtc = Start.AddSeconds(45).AddMilliseconds(251) },
        ];

        CutLabSimRolesTrace[] selected = CutLabSimRolesChecks.SelectCaptureTraces(traces, windows, out int ignoredGroups);
        var grouped = CutLabSimRolesChecks.GroupRequests(selected, windows, failures.Add);

        Assert.Equal(1, ignoredGroups);
        Assert.Equal(3, failures.Count);
        Assert.All(failures, failure => Assert.Contains("does not belong to a single request window", failure, StringComparison.Ordinal));
        Assert.All(grouped.Values, step => Assert.Empty(step));
    }

    [Fact]
    public void IndexSpellSources_PrecedingCompatibleMissOutsideSpan_SuppliesSpells()
    {
        List<string> failures = [];
        CutLabSimRolesTrace prior = Producer(-3);
        CutLabSimRolesTrace differentOverrides = Producer(-2) with
        {
            Overrides = JsonSerializer.SerializeToElement(new[] { new CutLabRoleOverride { Name = "Card", Added = ["draw"] } }),
        };
        CutLabSimRolesTrace hit = Trace(1, "edit") with { Overrides = JsonSerializer.SerializeToElement(Array.Empty<CutLabRoleOverride>()) };
        CutLabSimRolesTrace delta = Trace(21, "cut") with { CacheHit = "delta" };
        CutLabSimRolesTrace[] process = [prior, differentOverrides, Producer(-1, "bypass"), hit, delta, Producer(60)];
        CutLabSimRolesTrace[] selected = CutLabSimRolesChecks.SelectCaptureTraces(process, Windows(), out _);

        var sources = CutLabSimRolesChecks.IndexSpellSources(selected, process, failures.Add);

        Assert.Empty(failures);
        Assert.Same(prior, sources[hit]);
        Assert.Same(prior, sources[delta]);
    }

    [Fact]
    public void IndexSpellSources_TwoInSpanProducers_FailsEvenWithPriorMiss()
    {
        List<string> failures = [];
        CutLabSimRolesTrace[] selected = [Producer(1), Producer(21, "bypass")];

        CutLabSimRolesChecks.IndexSpellSources(selected, [Producer(-1), .. selected], failures.Add);

        Assert.Contains("found 2 producers", Assert.Single(failures), StringComparison.Ordinal);
    }

    [Fact]
    public void IndexSpellSources_BypassOrFutureMiss_CannotSupplySpells()
    {
        List<string> failures = [];
        CutLabSimRolesTrace hit = Trace(1, "edit");
        CutLabSimRolesTrace[] process = [Producer(-1, "bypass"), hit, Producer(1), Producer(60)];

        var sources = CutLabSimRolesChecks.IndexSpellSources([hit, process[2]], process, failures.Add);

        Assert.Empty(sources);
        Assert.Contains("without a preceding cacheable spell source", Assert.Single(failures), StringComparison.Ordinal);
    }

    [Fact]
    public void GroupRequests_TraceIdCrossesWindows_RecordsFailure()
    {
        List<string> failures = [];

        Dictionary<int, List<CutLabSimRolesTrace>> grouped = CutLabSimRolesChecks.GroupRequests(
            [Trace(2, "crossing"), Trace(11, "crossing")], Windows(), failures.Add);

        Assert.Contains("does not belong to a single request window", Assert.Single(failures), StringComparison.Ordinal);
        Assert.All(grouped.Values, traces => Assert.Empty(traces));
    }

    [Fact]
    public void SelectRoleSource_OwnAndMixedFingerprints_UsesCaptureAndWorkingMembership()
    {
        RoleSource a = Source("pool", "Kept", "Cut");
        RoleSource b = Source("post-cut", "Kept");

        Assert.Equal((a, true), CutLabSimRolesChecks.SelectRoleSource("pool", "Kept", a, b));
        Assert.Equal((b, true), CutLabSimRolesChecks.SelectRoleSource("post-cut", "Kept", a, b));
        Assert.Equal((b, false), CutLabSimRolesChecks.SelectRoleSource("after", "kept", a, b));
        Assert.Equal((a, false), CutLabSimRolesChecks.SelectRoleSource("after", "Cut", a, b));
    }

    [Fact]
    public void ClassifyParity_OnlyMixedListDifferenceCoveredByNearComboFlags_IsListContextDrift()
    {
        var expected = (PlanRole.Engine, false);
        var actual = (PlanRole.Engine | PlanRole.TutorCombo, false);
        var nearComboFlags = (PlanRole.TutorCombo, false);

        Assert.Equal("match", CutLabSimRolesChecks.ClassifyParity(true, expected, expected, default));
        Assert.Equal("list-context drift", CutLabSimRolesChecks.ClassifyParity(false, expected, actual, nearComboFlags));
        Assert.Equal("FAIL", CutLabSimRolesChecks.ClassifyParity(true, expected, actual, nearComboFlags));
        Assert.Equal("FAIL", CutLabSimRolesChecks.ClassifyParity(false, expected, actual, default));
        Assert.Equal("FAIL", CutLabSimRolesChecks.ClassifyParity(false, expected, (actual.Item1, true), nearComboFlags));
    }

    private static Request[] Windows()
    {
        string[] kinds = ["role-edit", "captureA", "decide", "pageB", "whatif"];
        return kinds.Select((kind, index) => new Request(index + 1, kind,
            Start.AddSeconds(10 * index), Start.AddSeconds(10 * index + 5), 200, 5000)).ToArray();
    }

    private static CutLabSimRolesTrace Trace(int seconds, string requestId)
        => new(Start.AddSeconds(seconds), "BuildSnapshot", "single", requestId, "final", "hit",
            "012345abcdef", Fingerprint, string.Empty, null, []);

    private static CutLabSimRolesTrace Producer(int seconds, string status = "miss")
        => Trace(seconds, $"producer-{seconds}") with
        {
            CacheHit = status,
            Spells = new() { ["Card"] = (PlanRole.Engine, false) },
        };

    private static RoleSource Source(string fingerprint, params string[] names)
        => new(new CutLabState(), [], fingerprint, names.ToHashSet(StringComparer.OrdinalIgnoreCase), []);
}
