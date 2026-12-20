using System.Text;
using System.Text.Json.Nodes;
using DeckFlow.Core.Commander;
using static DeckFlow.Core.Commander.CommanderConstraintCode;

namespace DeckFlow.Core.Tests.Commander;

public sealed class CommanderEvaluationTests
{
    private static readonly CommanderRuleset Ruleset = CommanderRuleset.LoadEmbedded();
    private static readonly string[] ThreeOrdinary = ["Griselbrand", "Entomb", "Mana Drain"];
    private static readonly string[] ThreeFast = ["Ancient Tomb", "Chrome Mox", "Mox Opal"];
    private static readonly string[] TwoExtraTurns = ["Time Warp", "Temporal Manipulation"];
    private const string Lutri = "Lutri, the Spellchaser";

    private static readonly Dictionary<string, Scenario> Scenarios = new()
    {
        ["Griselbrand and Entomb"] = new(["Griselbrand", "Entomb"], 3, 2, FloorCodes: [GameChangerTotal]),
        ["Biorhythm removed"] = new(["Biorhythm"], 2),
        ["Coalition Victory removed"] = new(["Coalition Victory"], 2),
        ["Consecrated Sphinx removed"] = new(["Consecrated Sphinx"], 2),
        ["Panoptic Mirror removed"] = new(["Panoptic Mirror"], 2),
        ["Mana Drain"] = new(["Mana Drain"], 3, 1, FloorCodes: [GameChangerTotal]),
        ["Sol Ring"] = new(["Sol Ring"], 2),
        ["Mox Opal"] = new(["Mox Opal"], 4, 1, 1, [GameChangerCategoryCap]),
        ["Three ordinary Game Changers"] = new(ThreeOrdinary, 3, 3, FloorCodes: [GameChangerTotal]),
        ["Four ordinary Game Changers"] = new([.. ThreeOrdinary, "Demonic Tutor"], 4, 4,
            FloorCodes: [GameChangerTotal]),
        ["Six Game Changers, three fast"] = new([.. ThreeOrdinary, .. ThreeFast], 4, 6, 3,
            [GameChangerTotal, GameChangerCategoryCap]),
        ["Seven Game Changers, three fast"] = new([.. ThreeOrdinary, .. ThreeFast, "Demonic Tutor"], 5, 7, 3,
            [GameChangerTotal]),
        ["Seven Game Changers, four fast"] = new([.. ThreeOrdinary, .. ThreeFast, "Mox Diamond"], 5, 7, 4,
            [GameChangerTotal, GameChangerCategoryCap]),
        ["Six Game Changers, four fast"] = new(["Griselbrand", "Entomb", .. ThreeFast, "Mox Diamond"], 5, 6, 4,
            [GameChangerCategoryCap]),
        ["Mass land denial"] = new(["Armageddon"], 5, FloorCodes: [MassLandDenial]),
        ["Complete two-card combo"] = new(["Exquisite Blood", "Sanguine Bond"], 4, FloorCodes: [TwoCardCombo],
            Combos: CommanderComboEvidence.FromPairs([new("Exquisite Blood", "Sanguine Bond")])),
        ["Time Warp alone"] = new(["Time Warp"], 2),
        ["Two extra-turn cards"] = new(TwoExtraTurns, 2, ReviewCards: TwoExtraTurns),
        ["Declared extra turns"] = new([], 4, FloorCodes: [DeclaredExtraTurns], Declared: true),
        ["Unavailable combos at floor 3"] = new(["Mana Drain"], 3, 1, FloorCodes: [GameChangerTotal],
            Combos: CommanderComboEvidence.Unavailable, Provisional: true),
        ["Unavailable combos at floor 4"] = new(["Mox Opal"], 4, 1, 1, [GameChangerCategoryCap],
            Combos: CommanderComboEvidence.Unavailable),
        ["Unavailable combos at floor 5"] = new(["Armageddon"], 5, FloorCodes: [MassLandDenial],
            Combos: CommanderComboEvidence.Unavailable),
        ["Checked with no combos at floor 3"] = new(["Mana Drain"], 3, 1, FloorCodes: [GameChangerTotal],
            Combos: CommanderComboEvidence.CheckedNone),
        ["Official ban"] = new(["Sol Ring", "Mana Crypt"], 2, BannedCard: "Mana Crypt"),
        ["Official ban at floor 3"] = new(["Mana Drain", "Mana Crypt"], 3, 1, FloorCodes: [GameChangerTotal],
            Combos: CommanderComboEvidence.CheckedNone, BannedCard: "Mana Crypt"),
        ["Official ban at floor 4"] = new(["Mox Opal", "Mana Crypt"], 4, 1, 1, [GameChangerCategoryCap],
            Combos: CommanderComboEvidence.CheckedNone, BannedCard: "Mana Crypt"),
        ["Lutri as companion"] = new(["Sol Ring"], 2, Companion: Lutri, BannedCard: Lutri),
        ["Lutri only in main deck"] = new([Lutri], 2),
        ["Mass land denial and ordinary Game Changer"] = new(["Armageddon", "Mana Drain"], 5, 1,
            FloorCodes: [MassLandDenial]),
    };

    public static TheoryData<string> PhaseOneCases
    {
        get
        {
            var cases = new TheoryData<string>();
            foreach (var name in Scenarios.Keys)
            {
                cases.Add(name);
            }

            return cases;
        }
    }

    [Theory]
    [MemberData(nameof(SharedBracketFixture.Cases), MemberType = typeof(SharedBracketFixture))]
    public void Evaluate_SharedBracketFixture_MatchesExpectedAssessment(string name)
    {
        var fixture = SharedBracketFixture.Decks[name];
        var assessment = new CommanderEvaluator(Ruleset).Evaluate(
            fixture.Cards,
            CommanderComboEvidence.CheckedNone,
            declaredExtraTurnPlan: fixture.DeclaredExtraTurnPlan,
            companionName: fixture.Companion);

        Assert.Equal(SharedBracketFixture.RulesetId, assessment.RulesetId);
        Assert.Equal(fixture.Floor, assessment.Floor);
        Assert.Equal<CommanderConstraintCode>(fixture.FloorReasonCodes, assessment.FloorReasons.Select(reason => reason.Code));
        Assert.Equal<CommanderBanFinding>(fixture.BanFindings, assessment.BanFindings);
    }

    [Theory]
    [MemberData(nameof(PhaseOneCases))]
    public void Evaluate_PhaseOneFixture_ReturnsExpectedFloorAndFindings(string name)
    {
        var scenario = Scenarios[name];
        var facts = CommanderDeckFacts.Create(
            scenario.Cards, Ruleset, scenario.Combos ?? CommanderComboEvidence.CheckedNone, scenario.Declared);
        var assessment = Evaluate(scenario);

        Assert.Equal(scenario.GameChangers, facts.GameChangers.Count);
        Assert.Equal(scenario.FastMana, facts.GameChangers.Count(card =>
            card.Category == CommanderGameChangerCategory.PermanentFastMana));
        Assert.Equal(Ruleset.RulesetId, assessment.RulesetId);
        Assert.Equal(Ruleset.EffectiveDate, assessment.EffectiveDate);
        Assert.Equal(scenario.Floor, assessment.Floor);
        Assert.Equal(scenario.Provisional, assessment.IsProvisional);
        Assert.Equal<CommanderConstraintCode>(scenario.FloorCodes ?? [], assessment.FloorReasons.Select(reason => reason.Code));
        Assert.Null(assessment.TargetTier);
        Assert.Empty(assessment.TargetReasons);
        Assert.Null(assessment.CompetitiveIntent);
        Assert.Equal<string>(scenario.ReviewCards ?? [], assessment.ReviewExtraTurnCards);

        if (scenario.BannedCard is null)
        {
            Assert.Empty(assessment.BanFindings);
        }
        else
        {
            var placement = scenario.Companion is null ? CommanderCardPlacement.MainDeck : CommanderCardPlacement.Companion;
            Assert.Equal(new CommanderBanFinding(scenario.BannedCard, CommanderBanSource.Official, placement),
                Assert.Single(assessment.BanFindings));
        }
    }

    [Theory]
    [MemberData(nameof(PhaseOneCases))]
    public void Evaluate_EveryTargetTier_FloorReasonsEqualTierBelowFloor(string name)
    {
        var scenario = Scenarios[name];
        var assessment = Evaluate(scenario);

        for (var tier = 1; tier <= 5; tier++)
        {
            var targeted = Evaluate(scenario, tier);
            Assert.Equal(assessment.Floor, targeted.Floor);
            Assert.Equal(assessment.FloorReasons.Select(ReasonValues), targeted.FloorReasons.Select(ReasonValues));
            Assert.Equal<int?>(tier, targeted.TargetTier);

            if (tier >= assessment.Floor || assessment.Floor == 2)
            {
                Assert.Empty(targeted.TargetReasons);
            }
            else
            {
                Assert.NotEmpty(targeted.TargetReasons);
            }

            if (assessment.Floor > 2 && tier == assessment.Floor - 1)
            {
                Assert.Equal(assessment.FloorReasons.Select(ReasonValues), targeted.TargetReasons.Select(ReasonValues));
            }
        }
    }

    [Fact]
    public void Evaluate_ConstraintsExceeded_ReturnsReasonCodesCardsCountsAndLimits()
    {
        var assessment = new CommanderEvaluator(Ruleset).Evaluate(
            ["Mox Opal", "Armageddon", "Time Warp", "Exquisite Blood", "Sanguine Bond"],
            CommanderComboEvidence.FromPairs([new("Exquisite Blood", "Sanguine Bond")]),
            declaredExtraTurnPlan: true,
            targetTier: 1);

        var expected = new CommanderConstraintReason[]
        {
            new(GameChangerTotal, ["Mox Opal"], 1, 0),
            new(GameChangerCategoryCap, ["Mox Opal"], 1, 0, CommanderGameChangerCategory.PermanentFastMana),
            new(TwoCardCombo, ["Exquisite Blood", "Sanguine Bond"], 1, 0),
            new(MassLandDenial, ["Armageddon"], 1, 0),
            new(DeclaredExtraTurns, ["Time Warp"], 1, 0),
        };
        Assert.Equal(expected.Select(ReasonValues), assessment.TargetReasons.Select(ReasonValues));
    }

    [Fact]
    public void Create_NormalizedAndAliasedCardNames_ReturnsDistinctCardFacts()
    {
        var facts = CommanderDeckFacts.Create(
            ["tergrid, god of fright // tergrid's lantern", "Tergrid, God of Fright", "armageddon",
                "TIME WARP", "Time Warp", "temporal manipulation"],
            Ruleset, CommanderComboEvidence.CheckedNone);

        Assert.Equal("Tergrid, God of Fright", Assert.Single(facts.GameChangers).Name);
        Assert.Equal("armageddon", Assert.Single(facts.MassLandDenialCards));
        Assert.Equal<string>(["TIME WARP", "temporal manipulation"], facts.ExtraTurnCards);
        Assert.Equal(CommanderExtraTurnIntent.Inferred, facts.ExtraTurnIntent);
    }

    [Fact]
    public void FromPairs_NullEmptyOrNonemptyResult_MapsToExpectedEvidence()
    {
        Assert.Equal(CommanderComboEvidenceStatus.Unavailable, CommanderComboEvidence.FromPairs(null).Status);
        Assert.Equal(CommanderComboEvidenceStatus.CheckedNone, CommanderComboEvidence.FromPairs([]).Status);
        var pair = new CommanderTwoCardCombo("Exquisite Blood", "Sanguine Bond");
        var evidence = CommanderComboEvidence.FromPairs([pair]);
        Assert.Equal(CommanderComboEvidenceStatus.Found, evidence.Status);
        Assert.Equal(pair, Assert.Single(evidence.Pairs));
    }

    [Fact]
    public void FromCombos_NullResult_ReturnsUnavailable()
    {
        Assert.Same(CommanderComboEvidence.Unavailable, CommanderComboEvidence.FromCombos(null));
    }

    [Fact]
    public void FromCombos_EmptyResult_ReturnsCheckedNone()
    {
        Assert.Same(CommanderComboEvidence.CheckedNone, CommanderComboEvidence.FromCombos([]));
    }

    [Fact]
    public void FromCombos_OneResult_ReturnsFoundWithCardPair()
    {
        var evidence = CommanderComboEvidence.FromCombos([new(["Exquisite Blood", "Sanguine Bond"], ["Win the game"])]);

        Assert.Equal(CommanderComboEvidenceStatus.Found, evidence.Status);
        Assert.Equal(new CommanderTwoCardCombo("Exquisite Blood", "Sanguine Bond"), Assert.Single(evidence.Pairs));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void FromCombos_WrongCardCount_ThrowsNamingEntry(int cardCount)
    {
        var invalidNames = Enumerable.Repeat("Sol Ring", cardCount).ToArray();

        var exception = Assert.Throws<ArgumentException>(() => CommanderComboEvidence.FromCombos(
            [new(["Exquisite Blood", "Sanguine Bond"], []), new(invalidNames, [])]));

        Assert.Equal("combos", exception.ParamName);
        Assert.Contains($"Combo at index 1 has {cardCount} card names.", exception.Message);
    }

    [Fact]
    public void Evaluate_UnavailableCombosAtTierFourThatDisallowsCombos_ReturnsProvisionalFloor()
    {
        using var resource = typeof(CommanderRuleset).Assembly
            .GetManifestResourceStream("DeckFlow.Core.Commander.Ruleset.json")!;
        var snapshot = JsonNode.Parse(resource)!.AsObject();
        var tier = snapshot["tiers"]!.AsArray().Single(entry => entry!["number"]!.GetValue<int>() == 4)!;
        tier["twoCardCombosAllowed"] = false;
        using var modified = new MemoryStream(Encoding.UTF8.GetBytes(snapshot.ToJsonString()));

        var assessment = Evaluate(Scenarios["Unavailable combos at floor 4"], ruleset: CommanderRuleset.Load(modified));

        Assert.Equal(4, assessment.Floor);
        Assert.True(assessment.IsProvisional);
    }

    [Fact]
    public void Evaluate_DeckWithGameChangerMassLandDenialAndCombo_ReturnsFactsUsedForFloor()
    {
        var evidence = CommanderComboEvidence.FromPairs([new("Exquisite Blood", "Sanguine Bond")]);
        var assessment = new CommanderEvaluator(Ruleset).Evaluate(
            ["Mana Drain", "Armageddon", "Exquisite Blood", "Sanguine Bond"], evidence);

        Assert.Equal(5, assessment.Floor);
        Assert.Equal(MassLandDenial, Assert.Single(assessment.FloorReasons).Code);
        Assert.Equal("Mana Drain", Assert.Single(assessment.Facts.GameChangers).Name);
        Assert.Equal("Armageddon", Assert.Single(assessment.Facts.MassLandDenialCards));
        Assert.Same(evidence, assessment.Facts.ComboEvidence);
    }

    [Fact]
    public void Evaluate_RepeatedBannedCard_ReturnsOneFindingForNormalizedName()
    {
        var assessment = new CommanderEvaluator(Ruleset).Evaluate(
            ["Mana Crypt", "Mana Crypt", "mana crypt"], CommanderComboEvidence.CheckedNone);

        Assert.Equal(new CommanderBanFinding("Mana Crypt", CommanderBanSource.Official, CommanderCardPlacement.MainDeck),
            Assert.Single(assessment.BanFindings));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Evaluate_CompetitiveIntent_PassesThroughUnchanged(bool intent)
    {
        var assessment = new CommanderEvaluator(Ruleset)
            .Evaluate(["Sol Ring"], CommanderComboEvidence.CheckedNone, competitiveIntent: intent);

        Assert.Equal<bool?>(intent, assessment.CompetitiveIntent);
        Assert.Equal(2, assessment.Floor);
    }

    public static TheoryData<string, int, CommanderConstraintCode, int, int> CapMutationCases => new()
    {
        { "Mana Drain", 1, GameChangerTotal, 0, 3 },
        { "Mox Opal", 1, GameChangerCategoryCap, 0, 4 },
        { "Mana Drain", 2, GameChangerTotal, 0, 2 },
        { "Mox Opal", 2, GameChangerCategoryCap, 0, 4 },
        { "Four ordinary Game Changers", 3, GameChangerTotal, 3, 3 },
        { "Mox Opal", 3, GameChangerCategoryCap, 0, 3 },
        { "Seven Game Changers, three fast", 4, GameChangerTotal, 6, 4 },
        { "Six Game Changers, four fast", 4, GameChangerCategoryCap, 3, 4 },
    };

    [Theory]
    [MemberData(nameof(CapMutationCases))]
    public void Evaluate_CapRaisedByOne_RemovesBoundaryReasonAndReturnsExpectedFloor(
        string name, int tier, CommanderConstraintCode code, int originalLimit, int mutatedFloor)
    {
        var scenario = Scenarios[name];
        var original = Evaluate(scenario, tier);
        var boundaryReason = Assert.Single(original.TargetReasons, reason => reason.Code == code);
        Assert.Equal(originalLimit, boundaryReason.Limit);
        Assert.Equal(originalLimit + 1, boundaryReason.Count);

        using var resource = typeof(CommanderRuleset).Assembly
            .GetManifestResourceStream("DeckFlow.Core.Commander.Ruleset.json")!;
        var snapshot = JsonNode.Parse(resource)!.AsObject();
        var target = snapshot["tiers"]!.AsArray().Single(entry => entry!["number"]!.GetValue<int>() == tier)!;
        var cap = code == GameChangerTotal ? "maxGameChangers" : "maxPermanentFastManaGameChangers";
        target[cap] = originalLimit + 1;
        using var modified = new MemoryStream(Encoding.UTF8.GetBytes(snapshot.ToJsonString()));

        var mutated = Evaluate(scenario, tier, CommanderRuleset.Load(modified));
        Assert.DoesNotContain(mutated.TargetReasons, reason => reason.Code == code);
        Assert.Equal(mutatedFloor, mutated.Floor);
    }

    private static CommanderAssessment Evaluate(Scenario scenario, int? targetTier = null, CommanderRuleset? ruleset = null)
    {
        return new CommanderEvaluator(ruleset ?? Ruleset).Evaluate(
            scenario.Cards,
            scenario.Combos ?? CommanderComboEvidence.CheckedNone,
            declaredExtraTurnPlan: scenario.Declared,
            targetTier: targetTier,
            companionName: scenario.Companion);
    }

    private static (CommanderConstraintCode Code, string Cards, int Count, int Limit, CommanderGameChangerCategory? Category)
        ReasonValues(CommanderConstraintReason reason) =>
        (reason.Code, string.Join("\n", reason.AffectedCards), reason.Count, reason.Limit, reason.Category);

    private sealed record Scenario(
        string[] Cards,
        int Floor,
        int GameChangers = 0,
        int FastMana = 0,
        CommanderConstraintCode[]? FloorCodes = null,
        CommanderComboEvidence? Combos = null,
        bool Declared = false,
        string[]? ReviewCards = null,
        bool Provisional = false,
        string? Companion = null,
        string? BannedCard = null);
}
