using DeckFlow.Core.CutLab;
using DeckFlow.Core.Manabase;
using DeckFlow.Core.Research;
using DeckFlow.Web.Models.CutLab;
using DeckFlow.Web.Services.CutLab;
using DeckFlow.Web.Services.Manabase;
using Xunit;

namespace DeckFlow.Web.Tests;

/// <summary>Coverage for Cut Lab role-floor default derivation, fallbacks, and user-override merge.</summary>
public sealed class CutLabFloorDefaultsTests
{
    [Theory]
    [InlineData("ramp")]
    [InlineData("draw")]
    [InlineData("interaction-targeted")]
    [InlineData("engines")]
    [InlineData("payoffs")]
    [InlineData("wincons")]
    public void ResolveDefaults_BuiltInMinimumAcrossDeclaredBrackets_MatchesBaselineMinimum(string role)
    {
        var minimum = Enumerable.Range(1, 4).Min(bracket => CutLabFloorDefaults.ResolveDefaults(
            declaredBracket: bracket,
            playExperience: "Focused",
            commanderManaValue: 2.0,
            commanderNames: [],
            baseline: null,
            cedhBaseline: null,
            roleFloorBaseline: null,
            priorFloors: [],
            planProfile: null).Single(floor => floor.Role == role).Floor);

        Assert.Equal(RoleFloorBaseline.LowestBuiltInMinimums[role], minimum);
    }

    [Theory]
    [InlineData(2.0, 8)]
    [InlineData(3.0, 10)]
    [InlineData(5.0, 13)]
    [InlineData(8.0, 14)]
    public void ResolveDefaults_DrawBracketValueIsBandMinimum_RampFollowsCommanderManaValue(double commanderManaValue, int expectedRamp)
    {
        var resolved = CutLabFloorDefaults.ResolveDefaults(
            declaredBracket: 4,
            playExperience: "Focused",
            commanderManaValue: commanderManaValue,
            commanderNames: ["Atraxa, Praetors' Voice"],
            baseline: new FakeBaselineProvider(new ManabaseBracketBaseline { Bracket = 4, AvgLands = 36.4, DeckCount = 1000 }),
            cedhBaseline: null,
            roleFloorBaseline: null,
            priorFloors: []);

        CutLabResolvedFloor draw = resolved.Single(floor => floor.Role == "draw");
        Assert.Equal(ManabaseRampDrawBudgetCalculator.DrawBandMin, draw.BracketValue);
        Assert.Equal(ManabaseRampDrawBudgetCalculator.DrawBandMin, draw.DefaultValue);
        Assert.Equal(ManabaseRampDrawBudgetCalculator.DrawBandMin, draw.Floor);
        Assert.Equal(expectedRamp, resolved.Single(floor => floor.Role == "ramp").BracketValue);
    }

    [Fact]
    public void ResolveDefaults_BracketFourAndCommanderManaValueThree_UsesBracketRowBudgetAndStaticColumn()
    {
        var resolved = CutLabFloorDefaults.ResolveDefaults(
            declaredBracket: 4,
            playExperience: "Focused",
            commanderManaValue: 3.0,
            commanderNames: ["Atraxa, Praetors' Voice"],
            baseline: new FakeBaselineProvider(new ManabaseBracketBaseline { Bracket = 4, AvgLands = 36.4, DeckCount = 1000 }),
            cedhBaseline: null,
            roleFloorBaseline: null,
            priorFloors: []);

        Assert.Equal(CutLabFloorRules.RoleKeys, resolved.Select(floor => floor.Role).ToArray());
        AssertFloor(resolved[0], "lands", 36, false, 36, 36, null, 4, false);
        AssertFloor(resolved[1], "ramp", 10, false, 10, 10, null, 4, false);
        AssertFloor(resolved[2], "draw", 10, false, 10, 10, null, 4, false);
        AssertFloor(resolved[3], "interaction-targeted", 9, false, 9, 9, null, 4, false);
        AssertFloor(resolved[4], "interaction-mass", 1, false, 1, 1, null, 4, false);
        AssertFloor(resolved[5], "protection", 1, false, 1, 1, null, 4, false);
        AssertFloor(resolved[6], "engines", 5, false, 5, 5, null, 4, false);
        AssertFloor(resolved[7], "payoffs", 3, false, 3, 3, null, 4, false);
        AssertFloor(resolved[8], "wincons", 4, false, 4, 4, null, 4, false);
    }

    [Fact]
    public void ResolveBracket_DeclaredBracketOneAndDerivedCedh_DistinguishFallback()
    {
        Assert.Equal((1, false, false), CutLabFloorPolicy.ResolveBracket(1, "Casual"));
        Assert.Equal((5, true, true), CutLabFloorPolicy.ResolveBracket(null, "cEDH"));
    }

    [Theory]
    [InlineData("Focused", 3)]
    [InlineData("Casual", 2)]
    [InlineData("Anything else", 2)]
    public void ResolveBracket_MissingBracket_MapsPlayExperienceToExpectedBracket(string playExperience, int expectedBracket)
    {
        Assert.Equal((expectedBracket, false, true), CutLabFloorPolicy.ResolveBracket(null, playExperience));
    }

    [Fact]
    public void ResolveDefaults_BracketOne_FallsThroughToBracketTwoDefaults()
    {
        var resolved = CutLabFloorDefaults.ResolveDefaults(
            declaredBracket: 1,
            playExperience: "Casual",
            commanderManaValue: 2.0,
            commanderNames: ["Atraxa, Praetors' Voice"],
            baseline: new FakeBaselineProvider(new ManabaseBracketBaseline { Bracket = 2, AvgLands = 35.6, DeckCount = 1000 }),
            cedhBaseline: null,
            roleFloorBaseline: null,
            priorFloors: []);

        Assert.All(resolved, floor => Assert.Equal(1, floor.ResolvedBracket));
        Assert.All(resolved, floor => Assert.False(floor.BracketWasFallback));
        Assert.All(resolved, floor => Assert.Null(floor.ApproximateOldRow));
        AssertFloor(resolved[0], "lands", 36, false, 36, 36, null, 1, false);
        AssertFloor(resolved[1], "ramp", 8, false, 8, 8, null, 1, false);
        AssertFloor(resolved[2], "draw", 10, false, 10, 10, null, 1, false);
        AssertFloor(resolved[3], "interaction-targeted", 9, false, 9, 9, null, 1, false);
        AssertFloor(resolved[4], "interaction-mass", 1, false, 1, 1, null, 1, false);
        AssertFloor(resolved[5], "protection", 1, false, 1, 1, null, 1, false);
        AssertFloor(resolved[6], "engines", 5, false, 5, 5, null, 1, false);
        AssertFloor(resolved[7], "payoffs", 3, false, 3, 3, null, 1, false);
        AssertFloor(resolved[8], "wincons", 2, false, 2, 2, null, 1, false);
    }

    [Fact]
    public void ResolveDefaults_BracketFive_UsesCedhCommanderBaselineWhenAvailable()
    {
        var resolved = CutLabFloorDefaults.ResolveDefaults(
            declaredBracket: 5,
            playExperience: "cEDH",
            commanderManaValue: 3.0,
            commanderNames: ["Tymna the Weaver", "Kraum, Ludevic's Opus"],
            baseline: new FakeBaselineProvider(new ManabaseBracketBaseline { Bracket = 5, AvgLands = 31.2, DeckCount = 1000 }),
            cedhBaseline: new FakeCedhBaselineProvider(mean: 29.6),
            roleFloorBaseline: null,
            priorFloors: []);

        AssertFloor(resolved[0], "lands", 30, false, 30, 30, null, 5, false);
        AssertFloor(resolved[3], "interaction-targeted", 11, false, 11, 11, null, 5, false);
        Assert.All(resolved, floor => Assert.Null(floor.ApproximateOldRow));
    }

    [Fact]
    public void ResolveDefaults_BracketFiveWithoutCedhCommanderBaseline_FallsBackToBracketRow()
    {
        var resolved = CutLabFloorDefaults.ResolveDefaults(
            declaredBracket: 5,
            playExperience: "cEDH",
            commanderManaValue: 3.0,
            commanderNames: ["Tymna the Weaver", "Kraum, Ludevic's Opus"],
            baseline: new FakeBaselineProvider(new ManabaseBracketBaseline { Bracket = 5, AvgLands = 31.2, DeckCount = 1000 }),
            cedhBaseline: new FakeCedhBaselineProvider(),
            roleFloorBaseline: null,
            priorFloors: []);

        AssertFloor(resolved[0], "lands", 31, false, 31, 31, null, 5, false);
    }

    [Theory]
    [InlineData(4)]
    [InlineData(5)]
    public void ResolveBracket_DeclaredTierAndCedhExperience_ResolvesTierAndIntentIndependently(int tier)
    {
        Assert.Equal((tier, true, false), CutLabFloorPolicy.ResolveBracket(tier, "cEDH"));
    }

    [Fact]
    public void ResolveDefaults_TierFourWithCedhIntent_MatchesPlainTierFour()
    {
        var baseline = new FakeBaselineProvider(new ManabaseBracketBaseline { Bracket = 4, AvgLands = 35 });
        var cedhBaseline = new FakeCedhBaselineProvider(mean: 29.6);
        var plainFloors = CutLabFloorDefaults.ResolveDefaults(4, "Focused", 3, ["Tymna the Weaver"], baseline, cedhBaseline, null, []);
        var cedhFloors = CutLabFloorDefaults.ResolveDefaults(4, "cEDH", 3, ["Tymna the Weaver"], baseline, cedhBaseline, null, []);

        Assert.Equal(plainFloors.ToArray(), cedhFloors.ToArray());
    }

    [Theory]
    [InlineData(ManabaseBaselineScale.Old, 35, 4)]
    [InlineData(ManabaseBaselineScale.December2026, 32, null)]
    public void ResolveDefaults_TierFiveWithoutCedhIntent_UsesOldFourBandAndLandRowByScale(
        ManabaseBaselineScale scale, int expectedLands, int? approximateLandRow)
    {
        var baseline = new FakeBaselineProvider(
            new ManabaseBracketBaseline { Bracket = 4, AvgLands = 35 },
            new ManabaseBracketBaseline { Bracket = 5, AvgLands = 32 })
        {
            BracketScale = scale
        };
        var cedhBaseline = new FakeCedhBaselineProvider(mean: 29.6);

        var floors = CutLabFloorDefaults.ResolveDefaults(5, "Focused", 3, ["Tymna the Weaver"], baseline, cedhBaseline, null, []);

        var lands = Assert.Single(floors, floor => floor.Role == "lands");
        Assert.Equal(expectedLands, lands.DefaultValue);
        Assert.Equal(approximateLandRow, lands.ApproximateOldRow);
        var targeted = Assert.Single(floors, floor => floor.Role == "interaction-targeted");
        Assert.Equal(9, targeted.DefaultValue);
        Assert.Equal(4, targeted.ApproximateOldRow);
    }

    [Fact]
    public void ResolveDefaults_MissingBaselineRows_UsesFallbackLands()
    {
        var resolved = CutLabFloorDefaults.ResolveDefaults(
            declaredBracket: 4,
            playExperience: "Focused",
            commanderManaValue: 4.0,
            commanderNames: ["Atraxa, Praetors' Voice"],
            baseline: new FakeBaselineProvider(),
            cedhBaseline: null,
            roleFloorBaseline: null,
            priorFloors: []);

        AssertFloor(resolved[0], "lands", 36, false, 36, 36, null, 4, false);
    }

    [Fact]
    public void ResolveDefaults_UserSetPriorFloor_WinsOverFreshDefault()
    {
        var resolved = CutLabFloorDefaults.ResolveDefaults(
            declaredBracket: 4,
            playExperience: "Focused",
            commanderManaValue: 3.0,
            commanderNames: ["Atraxa, Praetors' Voice"],
            baseline: new FakeBaselineProvider(new ManabaseBracketBaseline { Bracket = 4, AvgLands = 36.4, DeckCount = 1000 }),
            cedhBaseline: null,
            roleFloorBaseline: null,
            priorFloors:
            [
                new CutLabRoleFloor
                {
                    Role = "interaction-targeted",
                    Floor = 15,
                    IsUserSet = true,
                },
                new CutLabRoleFloor
                {
                    Role = "draw",
                    Floor = 99,
                    IsUserSet = false,
                },
            ]);

        AssertFloor(resolved[3], "interaction-targeted", 15, true, 9, 9, null, 4, false);
        AssertFloor(resolved[2], "draw", 10, false, 10, 10, null, 4, false);
    }

    [Theory]
    [InlineData(2, "Focused", 9, 1, 1, 5, 3, 2)]
    [InlineData(3, "Focused", 9, 1, 1, 5, 3, 2)]
    [InlineData(4, "Focused", 9, 1, 1, 5, 3, 4)]
    [InlineData(5, "cEDH", 11, 0, 1, 4, 1, 7)]
    [InlineData(5, "Focused", 9, 1, 1, 5, 3, 4)]
    public void ResolveDefaults_UsesBuiltInTargetsForMappedBracket(
        int bracket, string playExperience, int targeted, int mass, int protection, int engines, int payoffs, int wincons)
    {
        var resolved = CutLabFloorDefaults.ResolveDefaults(
            declaredBracket: bracket,
            playExperience: playExperience,
            commanderManaValue: 3.0,
            commanderNames: ["Atraxa, Praetors' Voice"],
            baseline: new FakeBaselineProvider(new ManabaseBracketBaseline { Bracket = bracket, AvgLands = 36.4, DeckCount = 1000 }),
            cedhBaseline: null,
            roleFloorBaseline: null,
            priorFloors: []);

        Assert.Equal(targeted, resolved.Single(floor => floor.Role == "interaction-targeted").DefaultValue);
        Assert.Equal(mass, resolved.Single(floor => floor.Role == "interaction-mass").DefaultValue);
        Assert.Equal(protection, resolved.Single(floor => floor.Role == "protection").DefaultValue);
        Assert.Equal(engines, resolved.Single(floor => floor.Role == "engines").DefaultValue);
        Assert.Equal(payoffs, resolved.Single(floor => floor.Role == "payoffs").DefaultValue);
        Assert.Equal(wincons, resolved.Single(floor => floor.Role == "wincons").DefaultValue);
    }

    [Fact]
    public void ResolveDefaults_TutorHasZeroDefaultFloor()
    {
        var resolved = CutLabFloorDefaults.ResolveDefaults(
            declaredBracket: 4,
            playExperience: "Focused",
            commanderManaValue: 3.0,
            commanderNames: ["Atraxa, Praetors' Voice"],
            baseline: new FakeBaselineProvider(new ManabaseBracketBaseline { Bracket = 4, AvgLands = 36.4, DeckCount = 1000 }),
            cedhBaseline: null,
            roleFloorBaseline: null,
            priorFloors: []);

        Assert.Equal(0, resolved.Single(floor => floor.Role == "tutor").DefaultValue);
    }

    [Fact]
    public void ResolveDefaults_CommanderFloorAboveBracket_RaisesTheDefault()
    {
        var resolved = CutLabFloorDefaults.ResolveDefaults(
            declaredBracket: 4,
            playExperience: "Focused",
            commanderManaValue: 3.0,
            commanderNames: ["Atraxa, Praetors' Voice"],
            baseline: new FakeBaselineProvider(new ManabaseBracketBaseline { Bracket = 4, AvgLands = 36.4, DeckCount = 1000 }),
            cedhBaseline: null,
            roleFloorBaseline: new FakeRoleFloorBaselineProvider(new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            {
                ["engines"] = 9,
            }),
            priorFloors: []);

        var engines = Assert.Single(resolved, floor => floor.Role == "engines");
        Assert.Null(engines.ApproximateOldRow);
        AssertFloor(
            engines,
            "engines",
            9,
            false,
            9,
            5,
            9,
            4,
            false);
    }

    [Fact]
    public void ResolveDefaults_CommanderFloorBelowBracket_KeepsBracketButStillReportsCommander()
    {
        var resolved = CutLabFloorDefaults.ResolveDefaults(
            declaredBracket: 4,
            playExperience: "Focused",
            commanderManaValue: 3.0,
            commanderNames: ["Atraxa, Praetors' Voice"],
            baseline: new FakeBaselineProvider(new ManabaseBracketBaseline { Bracket = 4, AvgLands = 36.4, DeckCount = 1000 }),
            cedhBaseline: null,
            roleFloorBaseline: new FakeRoleFloorBaselineProvider(new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            {
                ["payoffs"] = 1,
            }),
            priorFloors: []);

        // Why: RFLR-08 requires the commander number on screen at every bracket even when it loses the max.
        var payoffs = Assert.Single(resolved, floor => floor.Role == "payoffs");
        Assert.Equal(4, payoffs.ApproximateOldRow);
        AssertFloor(
            payoffs,
            "payoffs",
            3,
            false,
            3,
            3,
            1,
            4,
            false);
    }

    [Fact]
    public void ResolveDefaults_CommanderFloorEqualsBracket_IsStable()
    {
        var resolved = CutLabFloorDefaults.ResolveDefaults(
            declaredBracket: 4,
            playExperience: "Focused",
            commanderManaValue: 3.0,
            commanderNames: ["Atraxa, Praetors' Voice"],
            baseline: new FakeBaselineProvider(new ManabaseBracketBaseline { Bracket = 4, AvgLands = 36.4, DeckCount = 1000 }),
            cedhBaseline: null,
            roleFloorBaseline: new FakeRoleFloorBaselineProvider(new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            {
                ["engines"] = 5,
            }),
            priorFloors: []);

        AssertFloor(
            resolved.Single(floor => floor.Role == "engines"),
            "engines",
            5,
            false,
            5,
            5,
            5,
            4,
            false);
    }

    [Fact]
    public void ResolveDefaults_NoCommanderMatch_IsIdenticalToBracketOnly()
    {
        var baseline = new FakeBaselineProvider(new ManabaseBracketBaseline { Bracket = 4, AvgLands = 36.4, DeckCount = 1000 });
        var bracketOnly = CutLabFloorDefaults.ResolveDefaults(
            declaredBracket: 4,
            playExperience: "Focused",
            commanderManaValue: 3.0,
            commanderNames: ["Atraxa, Praetors' Voice"],
            baseline: baseline,
            cedhBaseline: null,
            roleFloorBaseline: null,
            priorFloors: []);
        var emptyProvider = CutLabFloorDefaults.ResolveDefaults(
            declaredBracket: 4,
            playExperience: "Focused",
            commanderManaValue: 3.0,
            commanderNames: ["Atraxa, Praetors' Voice"],
            baseline: baseline,
            cedhBaseline: null,
            roleFloorBaseline: new FakeRoleFloorBaselineProvider(),
            priorFloors: []);

        Assert.Equal(bracketOnly.Count, emptyProvider.Count);
        for (int i = 0; i < bracketOnly.Count; i++)
        {
            Assert.Equal(bracketOnly[i].Role, emptyProvider[i].Role);
            Assert.Equal(bracketOnly[i].Floor, emptyProvider[i].Floor);
            Assert.Equal(bracketOnly[i].DefaultValue, emptyProvider[i].DefaultValue);
            Assert.Equal(bracketOnly[i].BracketValue, emptyProvider[i].BracketValue);
            Assert.Null(bracketOnly[i].CommanderValue);
            Assert.Null(emptyProvider[i].CommanderValue);
        }
    }

    [Fact]
    public void ResolveDefaults_OutOfScopeRoles_AreNeverQueried()
    {
        var roleFloorBaseline = new FakeRoleFloorBaselineProvider(new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["lands"] = 40,
            ["interaction-mass"] = 9,
            ["protection"] = 8,
        });
        var resolved = CutLabFloorDefaults.ResolveDefaults(
            declaredBracket: 4,
            playExperience: "Focused",
            commanderManaValue: 3.0,
            commanderNames: ["Atraxa, Praetors' Voice"],
            baseline: new FakeBaselineProvider(new ManabaseBracketBaseline { Bracket = 4, AvgLands = 36.4, DeckCount = 1000 }),
            cedhBaseline: null,
            roleFloorBaseline: roleFloorBaseline,
            priorFloors: []);

        Assert.DoesNotContain("lands", roleFloorBaseline.QueriedRoles, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("interaction-mass", roleFloorBaseline.QueriedRoles, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("protection", roleFloorBaseline.QueriedRoles, StringComparer.OrdinalIgnoreCase);

        foreach (string role in new[] { "lands", "interaction-mass", "protection" })
        {
            CutLabResolvedFloor row = resolved.Single(floor => floor.Role == role);
            Assert.Null(row.CommanderValue);
            Assert.Equal(row.BracketValue, row.Floor);
        }
    }

    [Fact]
    public void ResolveDefaults_RampAndDrawResolveIndependently_MaySumPastTwentyFour()
    {
        var resolved = CutLabFloorDefaults.ResolveDefaults(
            declaredBracket: 4,
            playExperience: "Focused",
            commanderManaValue: 3.0,
            commanderNames: ["Atraxa, Praetors' Voice"],
            baseline: new FakeBaselineProvider(new ManabaseBracketBaseline { Bracket = 4, AvgLands = 36.4, DeckCount = 1000 }),
            cedhBaseline: null,
            roleFloorBaseline: new FakeRoleFloorBaselineProvider(new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            {
                ["ramp"] = 15,
            }),
            priorFloors: []);

        CutLabResolvedFloor ramp = resolved.Single(floor => floor.Role == "ramp");
        CutLabResolvedFloor draw = resolved.Single(floor => floor.Role == "draw");

        Assert.Equal(15, ramp.Floor);
        Assert.Equal(10, draw.Floor);
        Assert.True(ramp.Floor + draw.Floor > 24);
    }

    [Fact]
    public void ResolveDefaults_UserOverride_StillWinsOverTheMax()
    {
        var resolved = CutLabFloorDefaults.ResolveDefaults(
            declaredBracket: 4,
            playExperience: "Focused",
            commanderManaValue: 3.0,
            commanderNames: ["Atraxa, Praetors' Voice"],
            baseline: new FakeBaselineProvider(new ManabaseBracketBaseline { Bracket = 4, AvgLands = 36.4, DeckCount = 1000 }),
            cedhBaseline: null,
            roleFloorBaseline: new FakeRoleFloorBaselineProvider(new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            {
                ["engines"] = 9,
            }),
            priorFloors:
            [
                new CutLabRoleFloor
                {
                    Role = "engines",
                    Floor = 8,
                    IsUserSet = true,
                },
            ]);

        AssertFloor(
            resolved.Single(floor => floor.Role == "engines"),
            "engines",
            8,
            true,
            9,
            5,
            9,
            4,
            false);
    }

    [Fact]
    public void ResolveDefaults_AllSixGoRoles_AreQueried()
    {
        var roleFloorBaseline = new FakeRoleFloorBaselineProvider();
        _ = CutLabFloorDefaults.ResolveDefaults(
            declaredBracket: 4,
            playExperience: "Focused",
            commanderManaValue: 3.0,
            commanderNames: ["Atraxa, Praetors' Voice"],
            baseline: new FakeBaselineProvider(new ManabaseBracketBaseline { Bracket = 4, AvgLands = 36.4, DeckCount = 1000 }),
            cedhBaseline: null,
            roleFloorBaseline: roleFloorBaseline,
            priorFloors: []);

        Assert.Equal(
            ["ramp", "draw", "interaction-targeted", "engines", "payoffs", "wincons"],
            roleFloorBaseline.QueriedRoles);
    }

    private static void AssertFloor(
        CutLabResolvedFloor actual,
        string role,
        int floor,
        bool isUserSet,
        int defaultValue,
        int bracketValue,
        int? commanderValue,
        int resolvedBracket,
        bool bracketWasFallback)
    {
        Assert.Equal(role, actual.Role);
        Assert.Equal(floor, actual.Floor);
        Assert.Equal(isUserSet, actual.IsUserSet);
        Assert.Equal(defaultValue, actual.DefaultValue);
        Assert.Equal(bracketValue, actual.BracketValue);
        Assert.Equal(commanderValue, actual.CommanderValue);
        Assert.Equal(resolvedBracket, actual.ResolvedBracket);
        Assert.Equal(bracketWasFallback, actual.BracketWasFallback);
    }

    private sealed class FakeBaselineProvider(params ManabaseBracketBaseline[] rows) : IManabaseBaselineProvider
    {
        public ManabaseBaselineScale BracketScale { get; init; } = ManabaseBaselineScale.Old;

        private readonly IReadOnlyDictionary<int, ManabaseBracketBaseline> _rows = rows.ToDictionary(row => row.Bracket);

        public void EnsureLoaded()
        {
        }

        public ManabaseBracketBaseline? TryGetBracketBaseline(int bracket)
            => _rows.TryGetValue(bracket, out var row) ? row : null;

        public ManabaseCommanderBaseline? TryGetCommanderBaseline(IReadOnlyList<string> commanderNames)
            => null;
    }

    private sealed class FakeCedhBaselineProvider(double? mean = null) : ICedhLandBaselineProvider
    {
        public void EnsureLoaded()
        {
        }

        public bool TryGetBaseline(IReadOnlyList<string> commanderNames, out double resolvedMean, out int n, out double sd, out string? generated)
        {
            if (mean is double baselineMean)
            {
                resolvedMean = baselineMean;
                n = 500;
                sd = 1.2;
                generated = "2026-07-19";
                return true;
            }

            resolvedMean = 0;
            n = 0;
            sd = 0;
            generated = null;
            return false;
        }
    }

    private sealed class FakeRoleFloorBaselineProvider(IReadOnlyDictionary<string, int>? floorsByRole = null) : IRoleFloorBaselineProvider
    {
        private readonly IReadOnlyDictionary<string, int> _floorsByRole =
            floorsByRole ?? new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> _queriedRoles = [];

        internal IReadOnlyList<string> QueriedRoles => _queriedRoles;

        public void EnsureLoaded()
        {
        }

        public bool TryGetRoleFloor(IReadOnlyList<string> commanderNames, string role, out int floor)
        {
            _queriedRoles.Add(role);
            return _floorsByRole.TryGetValue(role, out floor);
        }
    }
}
