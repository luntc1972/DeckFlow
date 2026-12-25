using DeckFlow.Core.Agent;
using DeckFlow.Core.Modular;
using Xunit;

namespace DeckFlow.Core.Tests.Agent;

/// <summary>Verifies sealed policy decisions with synthetic revision evidence.</summary>
public sealed partial class AgentEvaluationPolicyTests
{
    private static readonly Guid Commander = new("00000000-0000-0000-0000-000000000001");
    private static readonly Guid Land = new("00000000-0000-0000-0000-000000000002");
    private static readonly Guid IntentCard = new("00000000-0000-0000-0000-000000000003");
    private static readonly Guid PackageCard = new("00000000-0000-0000-0000-000000000004");
    private static readonly Guid LockedCard = new("00000000-0000-0000-0000-000000000005");
    private static readonly Guid BaselineId = new("00000000-0000-0000-0000-000000000006");
    private static readonly Guid CandidateId = new("00000000-0000-0000-0000-000000000007");
    private static readonly Guid IntentId = new("00000000-0000-0000-0000-000000000008");
    private static readonly DateTimeOffset ObservedAt = new(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);

    /// <summary>Accepts a higher-priority benefit within the castability tolerance.</summary>
    [Fact]
    public void Evaluate_StrategicBenefitWithCastabilityRegression_AllowedByPolicy()
    {
        var castability = Castability() with { Priority = 1, RegressionTolerance = 0.5m };
        var request = Observe(Tune(Strategy(), castability), 0, NeutralStrategy(), FavorableStrategy());
        request = Observe(request, 1, Measured(80), Measured(79.5m));

        var allowed = Decide(request, AgentEvaluationDecision.Accepted, "higher-priority benefit");
        var regression = Assert.Single(allowed.Goals, goal => goal.Goal.Kind == AgentGoalKind.Castability);
        Assert.Equal(AgentGoalEvaluationStatus.ToleratedRegression, regression.Status);
        Assert.Equal(-0.5m, regression.Delta);
        Assert.Contains(regression, allowed.TradeOffs);

        Decide(Observe(request, 1, Measured(80), Measured(79.49m)), AgentEvaluationDecision.Rejected, "exceeds sealed tolerance");
        Decide(request with { Spec = request.Spec with { Goals = [Strategy() with { Priority = 1 }, castability] } },
            AgentEvaluationDecision.Accepted, "sealed tolerance permits the documented regression at the same priority");
        Decide(request with { Spec = request.Spec with { Goals = [Strategy() with { Priority = 2 }, castability] } },
            AgentEvaluationDecision.ExplorationOnly, "priorities do not put a benefit ahead");
    }

    /// <summary>Rejects known hard floor and ceiling violations even when the measurement improves.</summary>
    [Fact]
    public void Evaluate_UserFloorViolation_Rejects()
    {
        var floor = Castability() with { IsHard = true, Floor = 80 };
        var request = Observe(Tune(floor), 0, Measured(79), Measured(79.5m));
        var rejected = Decide(request, AgentEvaluationDecision.Rejected, "violates the sealed floor 80");
        Assert.Equal(AgentEvaluationStoppingReason.Blocked, rejected.StoppingReason);
        Assert.Equal(AgentEvaluationGateStatus.Failed, Assert.Single(rejected.Gates, gate => gate.GoalIndex == 0).Status);
        Assert.False(Assert.Single(rejected.Goals).MeetsBounds);

        Decide(Observe(request, 0, Measured(79), Measured(80)), AgentEvaluationDecision.Accepted, "meets sealed minimum improvement");
        var ceiling = floor with { Floor = null, Ceiling = 79 };
        Decide(request with { Spec = request.Spec with { Goals = [ceiling] } },
            AgentEvaluationDecision.Rejected, "violates the sealed ceiling 79");
    }

    /// <summary>Blocks unknown required evidence and keeps optional incomplete evidence exploratory.</summary>
    [Fact]
    public void Evaluate_IncompatibleSourceOrSeed_Unknown()
    {
        var goal = Castability() with { IsHard = true };
        var request = Observe(Tune(goal), 0, Measured(70), Measured(72));
        var candidate = request.Candidate!;
        var evidence = candidate.GoalEvidence[0];
        var cases = new (AgentEvidence<AgentGoalObservation> Evidence, string Reason)[]
        {
            (evidence with { Fingerprint = evidence.Fingerprint with { LocalContentHash = "changed" } }, "incompatible source fingerprints"),
            (evidence with { Settings = evidence.Settings with { Seed = 18 } }, "differs from the sealed seed"),
            (evidence with { ObservedAt = ObservedAt.AddMinutes(2) }, "outside the common evidence window"),
            (evidence with { Settings = evidence.Settings with { FeatureFlags = new Dictionary<string, bool> { ["changed"] = true } } },
                "different tools, providers, parameters, solver versions or settings"),
            (evidence with { Truncated = true }, "stale or incomplete"),
            (evidence with { Tool = "goldfish" }, "unsupported tool")
        };
        foreach (var (incompatible, reason) in cases)
        {
            var changed = request with { Candidate = WithEvidence(candidate, 0, incompatible) };
            var blocked = Decide(changed, AgentEvaluationDecision.ExplorationOnly, reason);
            Assert.Equal(AgentEvaluationStoppingReason.Blocked, blocked.StoppingReason);
            Assert.Equal(AgentEvaluationGateStatus.Unknown, Assert.Single(blocked.Gates, gate => gate.GoalIndex == 0).Status);
            var outcome = Assert.Single(blocked.Goals);
            Assert.Equal(AgentGoalEvaluationStatus.Unknown, outcome.Status);
            Assert.Null(outcome.Delta);
        }

        var optional = request with
        {
            Spec = request.Spec with { Goals = [goal with { IsHard = false }] },
            Candidate = WithEvidence(candidate, 0, evidence with { Completeness = AgentEvidenceCompleteness.Partial })
        };
        var exploratory = Decide(optional, AgentEvaluationDecision.ExplorationOnly, "Goal evidence is incomplete");
        Assert.Equal(AgentEvaluationStoppingReason.NoImprovementAmongEvaluated, exploratory.StoppingReason);
        Decide(request, AgentEvaluationDecision.Accepted, "meets sealed minimum improvement");
    }

    /// <summary>Records supporting evidence for an unchanged proxy without counting it as progress.</summary>
    [Fact]
    public void Evaluate_NeutralProxyWithEvidence_Tradeoff()
    {
        var goal = Castability() with { MinimumImprovement = 1 };
        var request = Observe(Tune(goal), 0, Measured(72), Measured(72, "The replacement still leaves the same opening mana choices."));
        var neutral = Decide(request, AgentEvaluationDecision.ExplorationOnly, "No measured improvement");
        var tradeOff = Assert.Single(neutral.TradeOffs);
        Assert.Equal(AgentGoalEvaluationStatus.Neutral, tradeOff.Status);
        Assert.Equal(0m, tradeOff.Delta);
        Assert.NotEmpty(tradeOff.EvidenceIds);
        Assert.Contains("same opening mana choices", tradeOff.Reason);

        Decide(Observe(request, 0, Measured(72), Measured(72.9m)), AgentEvaluationDecision.ExplorationOnly, "No measured improvement");
        Decide(Observe(request, 0, Measured(72), Measured(73)), AgentEvaluationDecision.Accepted, "meets sealed minimum improvement");
    }

    /// <summary>Credits movement toward the trim target only when hard requirements survive.</summary>
    [Fact]
    public void Evaluate_TrimCountProgress_PreservesRequirements()
    {
        var before = Deck(100, LockedCard, PackageCard, IntentCard);
        var after = Deck(98, LockedCard, PackageCard, IntentCard);
        var spec = Spec(AgentMode.Trim, before, new AgentGoal
        {
            Kind = AgentGoalKind.DeckCount,
            Unit = AgentGoalUnit.Count,
            Direction = AgentGoalDirection.Decrease
        }, RoleCount() with { IsHard = true, Floor = 2 }) with
        {
            CardIntents = [RequiredIntent()],
            Constraints = new AgentConstraints
            {
                LockedCards = [Entry(LockedCard)],
                RequiredPackages = [new AgentRequiredPackage { Id = "engine", Cards = [Entry(PackageCard)] }]
            }
        };

        AgentEvaluationRequest Compare(AgentRunSpec runSpec, AgentCardQuantity[] proposed, decimal afterRoles) =>
            Observe(CompareDecks(runSpec, before, proposed), 1, Measured(2), Measured(afterRoles));

        var progress = Decide(Compare(spec, after, 2), AgentEvaluationDecision.Accepted, "meets sealed minimum improvement");
        Assert.True(progress.TrimCountProgress);
        Assert.Null(progress.StoppingReason);

        var higherMinimum = spec with { Goals = [spec.Goals[0] with { MinimumImprovement = 3 }, spec.Goals[1]] };
        var belowMinimum = Decide(Compare(higherMinimum, after, 2), AgentEvaluationDecision.ExplorationOnly, "No measured improvement");
        Assert.False(belowMinimum.TrimCountProgress);
        Assert.Contains("falls below sealed minimum improvement 3",
            Assert.Single(belowMinimum.Goals, goal => goal.Goal.Kind == AgentGoalKind.DeckCount).Reason);

        foreach (var (proposed, reason) in new[]
        {
            (Deck(99, PackageCard, IntentCard), "LockedQuantity"),
            (Deck(99, LockedCard, IntentCard), "RequiredPackage"),
            (Deck(99, LockedCard, PackageCard), "RequiredIntent")
        })
        {
            var rejected = Decide(Compare(spec, proposed, 2), AgentEvaluationDecision.Rejected, reason);
            Assert.False(rejected.TrimCountProgress);
            Assert.Equal(AgentGoalEvaluationStatus.Neutral,
                Assert.Single(rejected.Goals, outcome => outcome.Goal.Kind == AgentGoalKind.DeckCount).Status);
        }

        Assert.False(Decide(Compare(spec, after, 1), AgentEvaluationDecision.Rejected, "violates the sealed floor").TrimCountProgress);
        var exhausted = Compare(spec, after, 2) with { ChargedCost = new AgentCost { AcceptedRevisions = 1 } };
        var unaffordable = Decide(exhausted, AgentEvaluationDecision.Rejected, "sealed budget has no capacity");
        Assert.Equal(AgentEvaluationStoppingReason.Exhausted, unaffordable.StoppingReason);
        Assert.False(unaffordable.TrimCountProgress);

        var spellbookPackage = spec.Constraints.RequiredPackages[0] with { RequiresSpellbookEvidence = true };
        var unknownPackage = spec with { Constraints = spec.Constraints with { RequiredPackages = [spellbookPackage] } };
        var unverified = Decide(Compare(unknownPackage, after, 2), AgentEvaluationDecision.ExplorationOnly, "Required package 'engine' lacks verification");
        Assert.Equal(AgentEvaluationStoppingReason.Blocked, unverified.StoppingReason);
        Assert.False(unverified.TrimCountProgress);

        var unknownCap = spec with { Constraints = spec.Constraints with { GameChangerCap = 0 } };
        var blocked = Decide(Compare(unknownCap, after, 2), AgentEvaluationDecision.ExplorationOnly, "Game Changer");
        Assert.Equal(AgentEvaluationStoppingReason.Blocked, blocked.StoppingReason);
        Assert.False(blocked.TrimCountProgress);
    }

    [Theory]
    [InlineData(AgentQualitativeAssessment.Favorable, AgentEvaluationDecision.Accepted, AgentEvaluationStoppingReason.Satisfied)]
    [InlineData(AgentQualitativeAssessment.Neutral, AgentEvaluationDecision.Accepted, AgentEvaluationStoppingReason.Satisfied)]
    [InlineData(AgentQualitativeAssessment.Unfavorable, AgentEvaluationDecision.Accepted, AgentEvaluationStoppingReason.Satisfied)]
    [InlineData(null, AgentEvaluationDecision.ExplorationOnly, AgentEvaluationStoppingReason.NoImprovementAmongEvaluated)]
    public void Evaluate_MeasuredGoalsMetWithStrategicGoal_UsesMeasuredSatisfaction(
        AgentQualitativeAssessment? assessment, AgentEvaluationDecision expectedDecision,
        AgentEvaluationStoppingReason expectedStoppingReason)
    {
        var request = Tune(Castability() with { Direction = AgentGoalDirection.Increase, Floor = 30 }, Strategy());
        var strategy = new AgentGoalObservation { Assessment = assessment, Reason = "Test judgment for the deck." };
        request = Observe(Observe(request, 0, Measured(40), Measured(60)), 1, strategy, strategy);

        var comparison = AgentEvaluationPolicy.Evaluate(request);
        Assert.Equal(expectedDecision, comparison.Decision);
        Assert.Equal(expectedStoppingReason, comparison.StoppingReason);

        var baseline = AgentEvaluationPolicy.Evaluate(request with { Candidate = null });
        Assert.Equal(AgentEvaluationStoppingReason.AlreadySatisfied, baseline.StoppingReason);
    }

    [Theory]
    [InlineData(AgentQualitativeAssessment.Unfavorable, AgentEvaluationStoppingReason.NoImprovementAmongEvaluated)]
    [InlineData(AgentQualitativeAssessment.Neutral, AgentEvaluationStoppingReason.NoImprovementAmongEvaluated)]
    [InlineData(AgentQualitativeAssessment.Favorable, AgentEvaluationStoppingReason.AlreadySatisfied)]
    [InlineData(null, AgentEvaluationStoppingReason.Blocked)]
    public void Evaluate_BuildFinalDeck_RequiresEveryStrategicGoalFavorable(
        AgentQualitativeAssessment? assessment, AgentEvaluationStoppingReason expectedStoppingReason)
    {
        var deck = Deck(98, IntentCard);
        var floor = Castability() with { Direction = AgentGoalDirection.Increase, Floor = 30 };
        var request = CompareDecks(Spec(AgentMode.Build, deck, floor, Strategy(), Strategy()), deck, deck);
        var favorable = new AgentGoalObservation
        {
            Assessment = AgentQualitativeAssessment.Favorable,
            Reason = "The first strategic goal is supported."
        };
        var other = new AgentGoalObservation { Assessment = assessment, Reason = "The second strategic goal was reviewed." };
        request = Observe(Observe(Observe(request, 0, Measured(40), Measured(40)), 1, favorable, favorable), 2, other, other);

        var result = AgentEvaluationPolicy.Evaluate(request with { Candidate = null });

        Assert.Equal(expectedStoppingReason, result.StoppingReason);
        var goal = result.Goals.Single(goal => goal.GoalIndex == 2);
        Assert.Equal(assessment, goal.BaselineAssessment);
        if (assessment is null)
        {
            Assert.Equal(AgentGoalEvaluationStatus.Unknown, goal.Status);
            Assert.Equal(goal.Reason, result.Reason);
        }
    }

    [Theory]
    [InlineData(AgentQualitativeAssessment.Unfavorable, AgentEvaluationDecision.Rejected, AgentEvaluationStoppingReason.Blocked)]
    [InlineData(AgentQualitativeAssessment.Neutral, AgentEvaluationDecision.Rejected, AgentEvaluationStoppingReason.Blocked)]
    [InlineData(AgentQualitativeAssessment.Favorable, AgentEvaluationDecision.Accepted, AgentEvaluationStoppingReason.Satisfied)]
    public void Evaluate_BuildFinalCandidate_RequiresFavorableStrategy(
        AgentQualitativeAssessment assessment, AgentEvaluationDecision expectedDecision,
        AgentEvaluationStoppingReason expectedStoppingReason)
    {
        var before = Deck(97, IntentCard);
        var after = Deck(98, IntentCard);
        var floor = Castability() with { Direction = AgentGoalDirection.Increase, Floor = 30 };
        var request = CompareDecks(Spec(AgentMode.Build, before, floor, Strategy()), before, after);
        var strategy = new AgentGoalObservation { Assessment = assessment, Reason = "The completed deck was reviewed." };
        var baseline = strategy with { Assessment = AgentQualitativeAssessment.Neutral };
        request = Observe(Observe(request, 0, Measured(20), Measured(40)), 1, baseline, strategy);

        var result = AgentEvaluationPolicy.Evaluate(request);

        Assert.Equal(expectedDecision, result.Decision);
        Assert.Equal(expectedStoppingReason, result.StoppingReason);
        var goal = Assert.Single(result.Goals, goal => goal.GoalIndex == 1);
        Assert.Equal(assessment, goal.BaselineAssessment);
        Assert.Equal(assessment, goal.CandidateAssessment);
        if (expectedDecision == AgentEvaluationDecision.Rejected)
        {
            Assert.Contains("Strategic goal 1 requires a Favorable assessment.", result.Reason);
        }
    }

    [Fact]
    public void Evaluate_BuildDraftCandidate_AdvancesWithUnfavorableStrategy()
    {
        var before = Deck(96, IntentCard);
        var after = Deck(97, IntentCard);
        var request = CompareDecks(Spec(AgentMode.Build, before, Strategy()), before, after);
        var strategy = new AgentGoalObservation
        {
            Assessment = AgentQualitativeAssessment.Unfavorable,
            Reason = "The draft still needs support for its commander."
        };
        request = Observe(request, 0, strategy, strategy);

        var result = AgentEvaluationPolicy.Evaluate(request);

        Assert.Equal(AgentEvaluationDecision.Accepted, result.Decision);
        Assert.Null(result.StoppingReason);
        Assert.Equal("The draft advances toward 100 cards.", result.Reason);
    }

    [Theory]
    [InlineData(AgentQualitativeAssessment.Unfavorable)]
    [InlineData(AgentQualitativeAssessment.Neutral)]
    [InlineData(AgentQualitativeAssessment.Favorable)]
    public void Evaluate_TrimFinalDeck_UsesMeasuredSatisfaction(AgentQualitativeAssessment assessment)
    {
        var deck = Deck(98, IntentCard);
        var floor = Castability() with { Direction = AgentGoalDirection.Increase, Floor = 30 };
        var request = CompareDecks(Spec(AgentMode.Trim, deck, floor, Strategy()), deck, deck);
        var strategy = new AgentGoalObservation { Assessment = assessment, Reason = "Test judgment for the deck." };
        request = Observe(Observe(request, 0, Measured(40), Measured(40)), 1, strategy, strategy);

        var result = AgentEvaluationPolicy.Evaluate(request with { Candidate = null });

        Assert.Equal(AgentEvaluationStoppingReason.AlreadySatisfied, result.StoppingReason);
    }

    /// <summary>Permits zero edits when the baseline already meets an absolute goal.</summary>
    [Fact]
    public void Evaluate_AlreadySatisfied_NoEdit()
    {
        var floor = RoleCount() with { IsHard = true, Floor = 3 };
        var request = Observe(Tune(floor), 0, Measured(3), Measured(3)) with { Candidate = null };
        var result = Decide(request, AgentEvaluationDecision.NoEdit, "already satisfies the sealed goals without an edit");
        Assert.Equal(AgentEvaluationStoppingReason.AlreadySatisfied, result.StoppingReason);
        Assert.Null(Assert.Single(result.Goals).Delta);

        var relative = request with { Spec = request.Spec with { Goals = [floor with { Floor = null }] }, SearchExhausted = true };
        var exhausted = Decide(relative, AgentEvaluationDecision.NoEdit, "baseline objective remains unmet");
        Assert.Equal(AgentEvaluationStoppingReason.Exhausted, exhausted.StoppingReason);
    }

    /// <summary>Supports a qualitative improvement without reporting a measured success.</summary>
    [Fact]
    public void Evaluate_QualitativeGoal_NotMeasuredSuccess()
    {
        var request = Observe(Tune(Strategy()), 0, NeutralStrategy() with { Value = 42 }, FavorableStrategy() with { Value = 84 });
        var result = Decide(request, AgentEvaluationDecision.Accepted, "Qualitative assessment changed from Neutral to Favorable");
        Assert.Null(result.StoppingReason);
        var goal = Assert.Single(result.Goals);
        Assert.Equal(AgentGoalEvaluationStatus.Assessed, goal.Status);
        Assert.Equal(AgentQualitativeAssessment.Favorable, goal.CandidateAssessment);
        Assert.Null(goal.Measurement);
        Assert.Null(goal.Delta);

        var unsupported = Observe(request, 0, NeutralStrategy(), Measured(84));
        Decide(unsupported, AgentEvaluationDecision.ExplorationOnly, "Qualitative assessment lacks a supported judgment");
    }

    /// <summary>Rejects removing a sealed required-intent card despite a supported benefit.</summary>
    [Fact]
    public void Evaluate_RequiredIntentRemoval_RejectsDespiteTradeoff()
    {
        var before = Deck(98, IntentCard);
        var after = Deck(99);
        var spec = Spec(AgentMode.Tune, before, Strategy()) with { CardIntents = [RequiredIntent()] };
        var request = Observe(CompareDecks(spec, before, after), 0, NeutralStrategy(), FavorableStrategy());

        var rejected = Decide(request, AgentEvaluationDecision.Rejected, "RequiredIntent");
        Assert.Equal(AgentEvaluationGateStatus.Failed, Assert.Single(rejected.Gates,
            gate => gate.ValidationReason == AgentDeckValidationReason.RequiredIntent).Status);
        Assert.Equal(AgentQualitativeAssessment.Favorable, Assert.Single(rejected.Goals).CandidateAssessment);
        Decide(Observe(CompareDecks(spec, before, Deck(98, IntentCard)), 0, NeutralStrategy(), FavorableStrategy()),
            AgentEvaluationDecision.Accepted, "Qualitative assessment");
    }

    /// <summary>Allows a supported proposal when the seal expressly permits the intent-card removal.</summary>
    [Fact]
    public void Evaluate_SealAuthorizedIntentRemoval_Allows()
    {
        var before = Deck(98, IntentCard);
        var spec = Spec(AgentMode.Tune, before, Strategy()) with
        {
            CardIntents = [RequiredIntent()],
            Constraints = new AgentConstraints { RemovableRequiredIntentCards = [IntentCard] }
        };
        var request = Observe(CompareDecks(spec, before, Deck(99)), 0, NeutralStrategy(), FavorableStrategy());

        var accepted = Decide(request, AgentEvaluationDecision.Accepted, "Qualitative assessment");
        Assert.Null(accepted.StoppingReason);
        Assert.DoesNotContain(accepted.Gates, gate => gate.ValidationReason == AgentDeckValidationReason.RequiredIntent);
        Decide(Observe(request, 0, NeutralStrategy(), NeutralStrategy()),
            AgentEvaluationDecision.ExplorationOnly, "No measured improvement");
    }

    /// <summary>Reports a verified inherited violation diagnostically only on a non-final revision.</summary>
    [Fact]
    public void Evaluate_InheritedViolationNonFinal_DiagnosticOnly()
    {
        var before = Deck(97, IntentCard, PackageCard);
        var after = Deck(98, IntentCard);
        var spec = Spec(AgentMode.Tune, before, RoleCount()) with
        {
            Constraints = new AgentConstraints { ProhibitedCards = [IntentCard, PackageCard, LockedCard] }
        };
        var request = Observe(CompareDecks(spec, before, after), 0, Measured(1), Measured(2));
        var candidate = request.Candidate!;
        var inherited = Assert.Single(candidate.Validation.Failures);
        var conform = request with { Candidate = candidate with { InheritedViolations = [inherited] } };

        var accepted = Decide(conform, AgentEvaluationDecision.Accepted, "meets sealed minimum improvement");
        var diagnostic = Assert.Single(accepted.Gates, gate => gate.ValidationReason == AgentDeckValidationReason.ProhibitedCard);
        Assert.Equal(AgentEvaluationGateStatus.Diagnostic, diagnostic.Status);
        Assert.Contains("Inherited violation on a non-final conform revision", diagnostic.Reason);
        Assert.Null(accepted.StoppingReason);

        Decide(conform with { IsFinal = true }, AgentEvaluationDecision.Rejected, "ProhibitedCard");
        Decide(request, AgentEvaluationDecision.Rejected, "ProhibitedCard");
        var newOffender = Observe(CompareDecks(spec, before, Deck(97, IntentCard, LockedCard)), 0, Measured(1), Measured(2));
        var newCandidate = newOffender.Candidate!;
        Decide(newOffender with { Candidate = newCandidate with { InheritedViolations = newCandidate.Validation.Failures } },
            AgentEvaluationDecision.Rejected, LockedCard.ToString());
    }

    /// <summary>Rejects a known Game Changer cap failure even when a measured goal improves.</summary>
    [Fact]
    public void Evaluate_KnownGameChangerCapExceeded_Rejects()
    {
        var request = Observe(GameChangerCapRequest(0, 1), 0, Measured(1), Measured(2));

        var result = Decide(request, AgentEvaluationDecision.Rejected, "GameChangerCap");
        var gate = Assert.Single(result.Gates, gate => gate.ValidationReason == AgentDeckValidationReason.GameChangerCap);
        Assert.Equal(AgentEvaluationGateStatus.Failed, gate.Status);
    }

    /// <summary>Keeps inherited lock, intent, and package violations blocking on non-final revisions.</summary>
    [Theory]
    [InlineData(AgentDeckValidationReason.LockedQuantity)]
    [InlineData(AgentDeckValidationReason.RequiredIntent)]
    [InlineData(AgentDeckValidationReason.RequiredPackage)]
    public void Evaluate_InheritedHardRequirementViolationNonFinal_Rejects(AgentDeckValidationReason reason)
    {
        var request = Observe(Tune(RoleCount()), 0, Measured(1), Measured(2));
        var candidate = request.Candidate!;
        var violation = new AgentDeckValidationIssue { Reason = reason, Detail = "Required card is missing." };
        var conform = request with
        {
            IsFinal = false,
            Baseline = request.Baseline with { Validation = request.Baseline.Validation with { Failures = [violation] } },
            Candidate = candidate with
            {
                Validation = candidate.Validation with { Failures = [violation] },
                InheritedViolations = [violation]
            }
        };

        var result = Decide(conform, AgentEvaluationDecision.Rejected, reason.ToString());
        var gate = Assert.Single(result.Gates, gate => gate.ValidationReason == reason);
        Assert.Equal(AgentEvaluationGateStatus.Failed, gate.Status);
    }

    /// <summary>Allows an over-cap conform diagnostic only when the parent also exceeded the cap.</summary>
    [Theory]
    [InlineData(1, AgentEvaluationDecision.Accepted, AgentEvaluationGateStatus.Diagnostic)]
    [InlineData(0, AgentEvaluationDecision.Rejected, AgentEvaluationGateStatus.Failed)]
    public void Evaluate_GameChangerCapExceededNonFinal_RespectsParentCapStatus(
        int baselineQuantity, AgentEvaluationDecision decision, AgentEvaluationGateStatus status)
    {
        var request = Observe(GameChangerCapRequest(baselineQuantity, 1), 0, Measured(1), Measured(2));
        var candidate = request.Candidate!;
        var violation = Assert.Single(candidate.Validation.Failures, issue => issue.Reason == AgentDeckValidationReason.GameChangerCap);
        var conform = request with
        {
            IsFinal = false,
            Candidate = candidate with { InheritedViolations = [violation] }
        };

        var result = AgentEvaluationPolicy.Evaluate(conform);
        Assert.Equal(decision, result.Decision);
        var gate = Assert.Single(result.Gates, gate => gate.ValidationReason == AgentDeckValidationReason.GameChangerCap);
        Assert.Equal(status, gate.Status);
    }

    /// <summary>Blocks acceptance when required deck validation is unknown.</summary>
    [Theory]
    [InlineData(AgentDeckValidationReason.LegalityUnknown)]
    [InlineData(AgentDeckValidationReason.CanonicalIdentityUnknown)]
    [InlineData(AgentDeckValidationReason.ColorIdentityUnknown)]
    [InlineData(AgentDeckValidationReason.RequiredPackageConditions)]
    public void Evaluate_ValidationUnknown_BlocksAcceptance(AgentDeckValidationReason reason)
    {
        var request = Observe(Tune(RoleCount()), 0, Measured(1), Measured(2));
        var candidate = request.Candidate!;
        var issue = new AgentDeckValidationIssue { Reason = reason, Detail = "Required verification is unavailable." };
        var unverified = request with
        {
            Candidate = candidate with { Validation = candidate.Validation with { Unknowns = [issue] } }
        };

        var result = Decide(unverified, AgentEvaluationDecision.ExplorationOnly, reason.ToString());
        Assert.Equal(AgentEvaluationStoppingReason.Blocked, result.StoppingReason);
        var gate = Assert.Single(result.Gates, gate => gate.ValidationReason == reason);
        Assert.Equal(AgentEvaluationGateStatus.Unknown, gate.Status);
    }

    /// <summary>Rejects candidate evidence bound to a different deck revision for comparison.</summary>
    [Fact]
    public void Evaluate_EvidenceBoundToDifferentDeckRevision_IsUnknown()
    {
        var request = Observe(Tune(Castability() with { IsHard = true }), 0, Measured(70), Measured(72));
        var candidate = request.Candidate!;
        var evidence = candidate.GoalEvidence[0] with { DeckRevisionId = request.Baseline.Revision.RevisionId };
        var mismatched = request with { Candidate = WithEvidence(candidate, 0, evidence) };

        AssertUnknownComparison(mismatched, "Observation belongs to a different deck or intent revision.");
    }

    /// <summary>Requires matching response hashes when comparing remote evidence.</summary>
    [Fact]
    public void Evaluate_RemoteResponseHashMismatch_IsUnknown()
    {
        var request = Observe(Tune(Castability() with { IsHard = true }), 0, Measured(70), Measured(72));
        var candidate = request.Candidate!;
        var fingerprint = new AgentSourceFingerprint
        {
            Source = "fixture-remote",
            RemoteEndpoint = "https://fixture.invalid/categories",
            ResponseHash = "fixture-response",
            ResponseObservedAt = ObservedAt
        };
        var baselineEvidence = request.Baseline.GoalEvidence[0] with
        {
            Provider = AgentProvider.ProductionCategories,
            Fingerprint = fingerprint
        };
        var candidateEvidence = candidate.GoalEvidence[0] with
        {
            Provider = AgentProvider.ProductionCategories,
            Fingerprint = fingerprint
        };
        var compatible = request with
        {
            Baseline = WithEvidence(request.Baseline, 0, baselineEvidence),
            Candidate = WithEvidence(candidate, 0, candidateEvidence)
        };
        Decide(compatible, AgentEvaluationDecision.Accepted, "meets sealed minimum improvement");

        var changedResponse = candidateEvidence with { Fingerprint = fingerprint with { ResponseHash = "changed-response" } };
        var mismatched = compatible with { Candidate = WithEvidence(candidate, 0, changedResponse) };
        AssertUnknownComparison(mismatched, "Baseline and candidate have incompatible source fingerprints.");
    }

    /// <summary>Requires baseline evidence to match the sealed seed before measuring improvement.</summary>
    [Fact]
    public void Evaluate_BaselineEvidenceWithWrongSeed_IsUnknown()
    {
        var request = Observe(Tune(Castability() with { IsHard = true }), 0, Measured(70), Measured(72));
        var evidence = request.Baseline.GoalEvidence[0];
        var wrongSeed = evidence with { Settings = evidence.Settings with { Seed = 18 } };
        var mismatched = request with { Baseline = WithEvidence(request.Baseline, 0, wrongSeed) };

        AssertUnknownComparison(mismatched, "Baseline revision evidence could not be used. Observation seed differs from the sealed seed.");
    }

    /// <summary>Applies zero regression tolerance when the lower-priority goal has no sealed tolerance.</summary>
    [Fact]
    public void Evaluate_LowerPriorityRegressionWithoutSealedTolerance_Rejects()
    {
        var higherPriority = RoleCount() with { Priority = 0 };
        var lowerPriority = Castability() with { Priority = 1 };
        var request = Observe(Tune(higherPriority, lowerPriority), 0, Measured(1), Measured(2));
        request = Observe(request, 1, Measured(80), Measured(79.99m));

        var result = Decide(request, AgentEvaluationDecision.Rejected, "Regression 0.01 exceeds sealed tolerance 0.");
        Assert.Equal(AgentGoalEvaluationStatus.Improved, result.Goals[0].Status);
        Assert.Equal(AgentGoalEvaluationStatus.RegressionBeyondTolerance, result.Goals[1].Status);
        Assert.Equal(AgentEvaluationStoppingReason.Blocked, result.StoppingReason);
    }

    /// <summary>Caps the number of documented trade-offs when more outcomes qualify.</summary>
    [Fact]
    public void Evaluate_ManyTradeOffs_LimitsDocumentedCount()
    {
        var goals = Enumerable.Repeat(RoleCount(), 10).ToArray();
        var request = Observe(Tune(goals), 0, Measured(1), Measured(2));
        for (var index = 1; index < goals.Length; index++)
        {
            request = Observe(request, index, Measured(1), Measured(1));
        }

        var result = Decide(request, AgentEvaluationDecision.Accepted, "meets sealed minimum improvement");
        Assert.Equal(9, result.Goals.Count(goal => goal.Status == AgentGoalEvaluationStatus.Neutral));
        Assert.Equal(8, result.TradeOffs.Count);
    }

    /// <summary>Truncates the observation reason included in a trade-off explanation.</summary>
    [Fact]
    public void Evaluate_LongTradeOffExplanation_TruncatesObservationReason()
    {
        var prefix = new string('x', 240);
        var request = Observe(Tune(RoleCount(), Castability()), 0, Measured(1), Measured(2));
        request = Observe(request, 1, Measured(70), Measured(70, prefix + "omitted tail"));

        var result = Decide(request, AgentEvaluationDecision.Accepted, "meets sealed minimum improvement");
        var tradeOff = Assert.Single(result.TradeOffs);
        Assert.EndsWith(prefix + "…", tradeOff.Reason);
        Assert.DoesNotContain("omitted tail", tradeOff.Reason);
    }

    /// <summary>Suppresses trim count progress when a hard gate fails, even without a count goal.</summary>
    [Fact]
    public void Evaluate_TrimWithoutCountGoalAndFailedGate_ReportsNoCountProgress()
    {
        var before = Deck(100, LockedCard);
        var spec = Spec(AgentMode.Trim, before, RoleCount()) with
        {
            Constraints = new AgentConstraints { LockedCards = [Entry(LockedCard)] }
        };
        var request = Observe(CompareDecks(spec, before, Deck(99)), 0, Measured(1), Measured(2));

        var result = Decide(request, AgentEvaluationDecision.Rejected, "LockedQuantity");
        Assert.False(result.TrimCountProgress);
    }

    /// <summary>Requires Commander deck size for trim count progress, even without a count goal.</summary>
    [Fact]
    public void Evaluate_TrimWithoutCountGoalAndBelowCommanderSize_ReportsNoCountProgress()
    {
        var before = Deck(101);
        var spec = Spec(AgentMode.Trim, before, RoleCount());
        var request = Observe(CompareDecks(spec, before, Deck(98)), 0, Measured(1), Measured(2));
        var candidate = request.Candidate!;
        // Suppress the validator's count failure to isolate the evaluator's own progress threshold.
        var validation = candidate.Validation with
        {
            Failures = candidate.Validation.Failures.Where(issue => issue.Reason != AgentDeckValidationReason.CardCount).ToArray()
        };

        var result = Decide(request with { Candidate = candidate with { Validation = validation } },
            AgentEvaluationDecision.Accepted, "meets sealed minimum improvement");
        Assert.False(result.TrimCountProgress);
    }

    /// <summary>Reports exhaustion when search ends after accepting a revision that leaves a goal unmet.</summary>
    [Fact]
    public void Evaluate_ImprovedUnsatisfiedCandidateAfterSearchExhaustion_AcceptsWithExhaustedStop()
    {
        var unmetGoal = Castability() with { Direction = AgentGoalDirection.Increase };
        var request = Observe(Tune(RoleCount(), unmetGoal), 0, Measured(1), Measured(2));
        request = Observe(request, 1, Measured(70), Measured(70));
        Assert.Null(Decide(request, AgentEvaluationDecision.Accepted, "meets sealed minimum improvement").StoppingReason);

        var result = Decide(request with { SearchExhausted = true }, AgentEvaluationDecision.Accepted,
            "meets sealed minimum improvement");
        Assert.Equal(AgentEvaluationStoppingReason.Exhausted, result.StoppingReason);
    }

    /// <summary>Rejects a proposal evaluated at the sealed deadline and reports exhaustion.</summary>
    [Fact]
    public void Evaluate_DeadlineReached_RejectsWithExhaustedStop()
    {
        var request = Observe(Tune(RoleCount()), 0, Measured(1), Measured(2));
        var expired = request with { EvaluatedAt = request.Spec.Authorization.Budget.Deadline };

        var result = Decide(expired, AgentEvaluationDecision.Rejected, "sealed deadline has expired");
        Assert.Equal(AgentEvaluationStoppingReason.Exhausted, result.StoppingReason);
        var gate = Assert.Single(result.Gates, gate => gate.ErrorCode == AgentErrorCode.DeadlineExpired);
        Assert.Equal(AgentEvaluationGateStatus.Failed, gate.Status);
    }

    [Fact]
    public void Policy_FavorableJudgmentAlone_NotSatisfied()
    {
        var request = Observe(Tune(Strategy()), 0, NeutralStrategy(), FavorableStrategy());

        var result = AgentEvaluationPolicy.Evaluate(request);

        Assert.Equal(AgentEvaluationDecision.Accepted, result.Decision);
        Assert.Equal(AgentQualitativeAssessment.Favorable, Assert.Single(result.Goals).CandidateAssessment);
        Assert.NotEqual(AgentEvaluationStoppingReason.Satisfied, result.StoppingReason);
    }

    [Fact]
    public void Policy_NoGoals_CompleteDeck_StillAlreadySatisfied()
    {
        var request = Tune() with { Candidate = null };

        var result = AgentEvaluationPolicy.Evaluate(request);

        Assert.Equal(AgentEvaluationStoppingReason.AlreadySatisfied, result.StoppingReason);
    }

    [Fact]
    public void Policy_StrategicOnlyBaseline_NotAlreadySatisfied()
    {
        var request = Observe(Tune(Strategy()), 0, FavorableStrategy(), FavorableStrategy()) with { Candidate = null };

        var result = AgentEvaluationPolicy.Evaluate(request);

        Assert.Equal(AgentEvaluationDecision.NoEdit, result.Decision);
        Assert.Equal(AgentQualitativeAssessment.Favorable, Assert.Single(result.Goals).CandidateAssessment);
        Assert.Equal(AgentEvaluationStoppingReason.NoImprovementAmongEvaluated, result.StoppingReason);
    }

    [Theory]
    [InlineData(AgentGoalKind.DeckCount, AgentGoalDirection.Increase, AgentGoalEvaluationStatus.Neutral, false, null)]
    [InlineData(AgentGoalKind.RequiredPackage, AgentGoalDirection.Increase, AgentGoalEvaluationStatus.Assessed, false, null)]
    [InlineData(AgentGoalKind.RoleCount, AgentGoalDirection.Maintain, AgentGoalEvaluationStatus.Neutral, false, null)]
    [InlineData(AgentGoalKind.RoleCount, AgentGoalDirection.Increase, AgentGoalEvaluationStatus.Neutral, true, true)]
    [InlineData(AgentGoalKind.RoleCount, AgentGoalDirection.Increase, AgentGoalEvaluationStatus.Improved, false, null)]
    [InlineData(AgentGoalKind.RoleCount, AgentGoalDirection.Increase, AgentGoalEvaluationStatus.Neutral, false, null)]
    [InlineData(AgentGoalKind.DeckCount, AgentGoalDirection.Increase, AgentGoalEvaluationStatus.Unknown, false, null)]
    [InlineData(AgentGoalKind.RoleCount, AgentGoalDirection.Maintain, AgentGoalEvaluationStatus.RegressionBeyondTolerance, false, null)]
    [InlineData(AgentGoalKind.RoleCount, AgentGoalDirection.Increase, AgentGoalEvaluationStatus.Neutral, true, false)]
    public void IsReportedMet_NonStrategicGoal_MatchesIsSatisfied(
        AgentGoalKind kind, AgentGoalDirection direction, AgentGoalEvaluationStatus status, bool hasFloor, bool? meetsBounds)
    {
        var goal = new AgentGoalEvaluation
        {
            GoalIndex = 0,
            Goal = new AgentGoal { Kind = kind, Direction = direction, Floor = hasFloor ? 1 : null },
            Status = status,
            Reason = string.Empty,
            MeetsBounds = meetsBounds,
        };

        Assert.Equal(AgentEvaluationPolicy.IsSatisfied(goal, hasCandidate: true), AgentEvaluationPolicy.IsReportedMet(goal));
    }

    [Theory]
    [InlineData(AgentQualitativeAssessment.Favorable, AgentGoalEvaluationStatus.Assessed, null, true)]
    [InlineData(AgentQualitativeAssessment.Neutral, AgentGoalEvaluationStatus.Assessed, null, false)]
    [InlineData(AgentQualitativeAssessment.Unfavorable, AgentGoalEvaluationStatus.Assessed, null, false)]
    [InlineData(null, AgentGoalEvaluationStatus.Assessed, null, false)]
    [InlineData(AgentQualitativeAssessment.Favorable, AgentGoalEvaluationStatus.Unknown, null, false)]
    [InlineData(AgentQualitativeAssessment.Favorable, AgentGoalEvaluationStatus.RegressionBeyondTolerance, null, false)]
    [InlineData(AgentQualitativeAssessment.Favorable, AgentGoalEvaluationStatus.Assessed, false, false)]
    public void IsReportedMet_StrategicGoal_RequiresFavorableCandidateAndPassingGuards(
        AgentQualitativeAssessment? candidate, AgentGoalEvaluationStatus status, bool? meetsBounds, bool expected)
    {
        var goal = new AgentGoalEvaluation
        {
            GoalIndex = 0,
            Goal = Strategy(),
            Status = status,
            Reason = string.Empty,
            MeetsBounds = meetsBounds,
            CandidateAssessment = candidate,
        };

        Assert.Equal(expected, AgentEvaluationPolicy.IsReportedMet(goal));
        Assert.False(AgentEvaluationPolicy.IsSatisfied(goal, hasCandidate: true));
    }

    private const string NoPackageBenefit = "No measured improvement or supported qualitative benefit was found.";
    private const string EngineCompletion = "Required package 'engine' had incomplete cards in the baseline and is verified on the candidate.";

    [Fact]
    public void Evaluate_TuneCompletesConstraintOnlyPackage_Accepts()
    {
        var result = Decide(PackageSwap(), AgentEvaluationDecision.Accepted, EngineCompletion);
        Assert.Empty(result.Goals);
    }

    [Theory]
    [InlineData(AgentGoalDirection.Increase)]
    [InlineData(AgentGoalDirection.Decrease)]
    [InlineData(AgentGoalDirection.Maintain)]
    public void Evaluate_TuneCompletesPackageGoal_AssessesAndAccepts(AgentGoalDirection direction)
    {
        var result = Decide(PackageSwap(PackageGoal() with { Direction = direction }),
            AgentEvaluationDecision.Accepted, EngineCompletion);
        var goal = Assert.Single(result.Goals);
        Assert.Equal(AgentGoalEvaluationStatus.Assessed, goal.Status);
        Assert.Equal(EngineCompletion, goal.Reason);
        Assert.Equal(goal.Reason, result.Reason);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Evaluate_TunePackageAlreadyHeld_NoBenefit(bool hasGoal, bool surplus)
    {
        var request = PackageSwap(hasGoal ? [PackageGoal()] : []);
        var spec = request.Spec;
        var before = Deck(97, PackageCard, LockedCard);
        if (surplus)
        {
            var package = spec.Constraints.RequiredPackages[0] with { Cards = [Entry(Land) with { Quantity = 97 }] };
            spec = spec with { Constraints = new() { RequiredPackages = [package] } };
            before = Deck(98, PackageCard, IntentCard);
        }

        var result = Decide(CompareDecks(spec, before, Deck(97, PackageCard, IntentCard)),
            AgentEvaluationDecision.ExplorationOnly, NoPackageBenefit);
        if (hasGoal)
        {
            Assert.Equal(AgentGoalEvaluationStatus.Assessed, Assert.Single(result.Goals).Status);
        }
    }

    [Fact]
    public void Evaluate_TuneWitnessesPackageAlreadyHeld_NoBenefit()
    {
        var request = PackageSwap(PackageGoal());
        var package = request.Spec.Constraints.RequiredPackages[0] with { RequiresSpellbookEvidence = true };
        var spec = request.Spec with { Constraints = new() { RequiredPackages = [package] } };
        request = CompareDecks(spec, Deck(97, PackageCard, LockedCard), Deck(97, PackageCard, IntentCard));
        var candidate = Assert.IsType<AgentEvaluationRevision>(request.Candidate);
        var evidence = new AgentEvidence<System.Text.Json.JsonElement>
        {
            EvidenceId = Guid.NewGuid(),
            Tool = "spellbook",
            Provider = AgentProvider.Spellbook,
            DeckRevisionId = candidate.Revision.RevisionId,
            IntentRevisionId = candidate.Revision.IntentRevisionId,
            ParameterHash = "fixture-parameters",
            Settings = spec.ToolSettings,
            ObservedAt = ObservedAt,
            Fingerprint = new AgentSourceFingerprint { Source = "fixture", LocalContentHash = "fixture-snapshot" },
            Status = AgentEvidenceStatus.Available,
            Freshness = AgentEvidenceFreshness.Fresh,
            Completeness = AgentEvidenceCompleteness.Complete
        };
        var inventory = AgentComboInventory.Build(evidence, spec, candidate.Revision.Entries, [], [],
            proof: new AgentSpellbookProofInput
            {
                RequestHash = "request",
                Scan = AgentSpellbookScan.Complete,
                Candidates =
                [
                    new()
                    {
                        PackageId = package.Id,
                        Path = new()
                        {
                            Id = "witness",
                            Pieces = [new() { CardId = PackageCard, DeckZone = AgentZone.MainDeck, Quantity = 1 }]
                        }
                    }
                ]
            });
        Assert.Equal(AgentSpellbookPackageStatus.Witnessed, Assert.Single(inventory.Proof!.PackageResults).Status);
        Assert.Null(request.Baseline.PackageEvidence);
        var result = Decide(request with { Candidate = candidate with { PackageEvidence = AgentPackageEvidence.FromObservation(evidence, inventory) } },
            AgentEvaluationDecision.ExplorationOnly, NoPackageBenefit);
        Assert.All(result.Gates, gate => Assert.Equal(AgentEvaluationGateStatus.Passed, gate.Status));
        Assert.Equal(AgentGoalEvaluationStatus.Assessed, Assert.Single(result.Goals).Status);
    }

    [Fact]
    public void Evaluate_TuneAddsPackageCardsWithoutWitness_Blocks()
    {
        var request = PackageSwap();
        var package = request.Spec.Constraints.RequiredPackages[0] with { RequiresSpellbookEvidence = true };
        var spec = request.Spec with { Constraints = new() { RequiredPackages = [package] } };
        var result = Decide(request with { Spec = spec }, AgentEvaluationDecision.ExplorationOnly,
            "Required package 'engine' lacks verification.");
        var gate = Assert.Single(result.Gates, gate => gate.ValidationReason == AgentDeckValidationReason.RequiredPackage);
        Assert.Equal(AgentEvaluationGateStatus.Unknown, gate.Status);
    }

    [Fact]
    public void Evaluate_TuneCompletesPackageWithExcessRegression_Rejects()
    {
        var request = Observe(PackageSwap(Castability()), 0, Measured(80), Measured(79));
        var result = Decide(request, AgentEvaluationDecision.Rejected, "exceeds sealed tolerance");
        Assert.Equal(AgentGoalEvaluationStatus.RegressionBeyondTolerance, Assert.Single(result.Goals).Status);
    }

    [Theory]
    [InlineData(true, 2, AgentEvaluationDecision.Accepted, EngineCompletion)]
    [InlineData(true, 0, AgentEvaluationDecision.ExplorationOnly, "priorities do not put a benefit ahead")]
    [InlineData(false, 2, AgentEvaluationDecision.ExplorationOnly, "priorities do not put a benefit ahead")]
    public void Evaluate_TunePackageAndToleratedRegression_UsesSealedPriority(
        bool hasGoal, int regressionPriority, AgentEvaluationDecision decision, string reason)
    {
        var regression = Castability() with { Priority = regressionPriority, RegressionTolerance = 1 };
        var request = Observe(PackageSwap(hasGoal ? [regression, PackageGoal() with { Priority = 1 }] : [regression]),
            0, Measured(80), Measured(79));
        var result = Decide(request, decision, reason);
        Assert.Equal(AgentGoalEvaluationStatus.ToleratedRegression, Assert.Single(result.Goals, goal => goal.Goal == regression).Status);
    }

    [Fact]
    public void Evaluate_TuneCompletesPackageWithUnknownGoal_Explores()
    {
        var result = Decide(PackageSwap(Castability()), AgentEvaluationDecision.ExplorationOnly, "Goal evidence is incomplete.");
        Assert.Equal(AgentGoalEvaluationStatus.Unknown, Assert.Single(result.Goals).Status);
    }

    [Fact]
    public void Evaluate_TuneCompletesOnlyOneOfTwoRequiredPackages_Rejects()
    {
        var request = PackageSwap();
        var spec = request.Spec with
        {
            Constraints = new()
            {
                RequiredPackages = [request.Spec.Constraints.RequiredPackages[0], new() { Id = "other", Cards = [Entry(IntentCard)] }]
            }
        };
        var result = Decide(CompareDecks(spec, request.Baseline.Revision.Entries.ToArray(), Deck(98, PackageCard)),
            AgentEvaluationDecision.Rejected, "RequiredPackage. other:");
        Assert.Contains(result.Gates, gate => gate is
        { ValidationReason: AgentDeckValidationReason.RequiredPackage, Status: AgentEvaluationGateStatus.Failed });
    }

    [Theory]
    [InlineData(AgentMode.Analyze, false)]
    [InlineData(AgentMode.Tune, true)]
    public void Evaluate_PackageCompletionOutsideTuneProgress_Explores(AgentMode mode, bool modelRollback)
    {
        var request = PackageSwap(PackageGoal());
        var result = Decide(request with { Spec = request.Spec with { Mode = mode }, IsModelRollback = modelRollback },
            AgentEvaluationDecision.ExplorationOnly, NoPackageBenefit);
        Assert.Equal(NoPackageBenefit, result.Reason);
        var goal = Assert.Single(result.Goals);
        Assert.Equal(AgentGoalEvaluationStatus.Assessed, goal.Status);
        Assert.Equal("Required package 'engine' is verified on the evaluated revision.", goal.Reason);
    }

    [Theory]
    [InlineData(false, null, AgentEvaluationDecision.Accepted)]
    [InlineData(false, 3, AgentEvaluationDecision.Accepted)]
    [InlineData(false, 0, AgentEvaluationDecision.ExplorationOnly)]
    [InlineData(true, 2, AgentEvaluationDecision.Accepted)]
    [InlineData(true, 0, AgentEvaluationDecision.ExplorationOnly)]
    public void Evaluate_TunePackageAndMeasuredBenefit_UsesMeasuredGoalFirst(
        bool hasPackageGoal, int? regressionPriority, AgentEvaluationDecision decision)
    {
        var goals = new List<AgentGoal> { RoleCount() with { Priority = 1 } };
        if (regressionPriority is { } priority)
        {
            goals.Add(Castability() with { Priority = priority, RegressionTolerance = 1 });
        }

        if (hasPackageGoal)
        {
            goals.Add(PackageGoal() with { Priority = 3 });
        }

        var request = Observe(PackageSwap(goals.ToArray()), 0, Measured(1), Measured(2));
        if (regressionPriority is not null)
        {
            request = Observe(request, 1, Measured(80), Measured(79));
        }

        var result = Decide(request, decision, decision == AgentEvaluationDecision.Accepted
            ? "Progress 1 meets sealed minimum improvement"
            : "priorities do not put a benefit ahead");
        var improved = Assert.Single(result.Goals, goal => goal.Status == AgentGoalEvaluationStatus.Improved);
        if (decision == AgentEvaluationDecision.Accepted)
        {
            Assert.StartsWith(improved.Reason, result.Reason);
            Assert.DoesNotContain(EngineCompletion, result.Reason);
        }
    }

    [Fact]
    public void Evaluate_TuneConstraintOnlyPackageWithConformProgress_NamesBothInOrder()
    {
        var result = Decide(PackageSwap() with { ConformProgress = true }, AgentEvaluationDecision.Accepted,
            EngineCompletion + " The proposal strictly reduces inherited violating quantities while preserving the hard requirements.");
        Assert.Empty(result.Goals);
    }

    [Fact]
    public void Evaluate_TunePackageGoalAndConstraintOnlyPackage_UsesGoalReason()
    {
        var request = PackageSwap(PackageGoal());
        var spec = request.Spec with
        {
            Constraints = new()
            {
                RequiredPackages = [request.Spec.Constraints.RequiredPackages[0], new() { Id = "other", Cards = [Entry(IntentCard)] }]
            }
        };
        var result = Decide(CompareDecks(spec, Deck(98, LockedCard), Deck(97, PackageCard, IntentCard)),
            AgentEvaluationDecision.Accepted, EngineCompletion);
        Assert.Equal(Assert.Single(result.Goals).Reason, result.Reason);
    }

    private static AgentGoal PackageGoal() => new() { Kind = AgentGoalKind.RequiredPackage, Subject = "engine" };

    private static AgentEvaluationRequest PackageSwap(params AgentGoal[] goals)
    {
        var before = Deck(98, LockedCard);
        var spec = Spec(AgentMode.Tune, before, goals) with
        {
            Constraints = new() { RequiredPackages = [new() { Id = "engine", Cards = [Entry(PackageCard)] }] }
        };
        return CompareDecks(spec, before, Deck(98, PackageCard));
    }

    private static void AssertUnknownComparison(AgentEvaluationRequest request, string reason)
    {
        var result = Decide(request, AgentEvaluationDecision.ExplorationOnly, reason);
        Assert.Equal(AgentEvaluationStoppingReason.Blocked, result.StoppingReason);
        var outcome = Assert.Single(result.Goals);
        Assert.Equal(AgentGoalEvaluationStatus.Unknown, outcome.Status);
        Assert.Null(outcome.Delta);
    }

    private static AgentEvaluationResult Decide(AgentEvaluationRequest request, AgentEvaluationDecision decision, string reason)
    {
        var result = AgentEvaluationPolicy.Evaluate(request);
        Assert.Equal(decision, result.Decision);
        Assert.Contains(reason, result.Reason);
        return result;
    }

    private static AgentGoal Strategy() => new() { Kind = AgentGoalKind.StrategicAssessment };
    private static AgentGoal Castability() => new() { Kind = AgentGoalKind.Castability, Unit = AgentGoalUnit.PercentagePoints };
    private static AgentGoal RoleCount() => new() { Kind = AgentGoalKind.RoleCount, Unit = AgentGoalUnit.Count };
    private static AgentCardIntent RequiredIntent() => new() { CardId = IntentCard, Required = true, Authority = AgentAuthority.User };
    private static AgentGoalObservation Measured(decimal value, string? reason = null) => new() { Value = value, Reason = reason };
    private static AgentGoalObservation NeutralStrategy() =>
        new() { Assessment = AgentQualitativeAssessment.Neutral, Reason = "The revision has a single outlet for its engine." };
    private static AgentGoalObservation FavorableStrategy() =>
        new() { Assessment = AgentQualitativeAssessment.Favorable, Reason = "The revision adds a redundant outlet for its engine." };

    private static AgentEvaluationRequest Tune(params AgentGoal[] goals)
    {
        var before = Deck(98, IntentCard);
        return CompareDecks(Spec(AgentMode.Tune, before, goals), before, Deck(98, PackageCard));
    }

    private static AgentRunSpec Spec(AgentMode mode, AgentCardQuantity[] before, params AgentGoal[] goals) => new()
    {
        Mode = mode,
        Goals = goals,
        ToolSettings = new AgentToolSettings { Seed = 17 },
        Authorization = new AgentRunAuthorization
        {
            Budget = new AgentBudgetSeal
            {
                StartedAt = ObservedAt.AddMinutes(-5),
                Deadline = ObservedAt.AddMinutes(5),
                Limits = new AgentBudget { Observations = 10, Proposals = 5, AcceptedRevisions = 1, Duration = TimeSpan.FromMinutes(10) }
            }
        },
        Commanders = [new AgentCommanderSlot { CardId = AgentEvaluationPolicyTests.Commander, Slot = 1 }],
        Pool = new AgentPoolSeal
        {
            Mode = mode == AgentMode.Trim ? AgentPoolMode.OriginalOnly : AgentPoolMode.AllLegal,
            OriginalEntries = before,
            Entries = before,
            RemovalsOnly = mode == AgentMode.Trim,
            ExplicitUserApproval = mode != AgentMode.Trim
        }
    };

    private static AgentEvaluationRequest CompareDecks(AgentRunSpec spec, AgentCardQuantity[] before, AgentCardQuantity[] after) => new()
    {
        Spec = spec,
        Baseline = Validated(spec, BaselineId, null, before),
        Candidate = Validated(spec, CandidateId, BaselineId, after),
        EvaluatedAt = ObservedAt,
        ChargedCost = new AgentCost(),
        EvidenceWindowStart = ObservedAt.AddMinutes(-1),
        EvidenceWindowEnd = ObservedAt.AddMinutes(1)
    };

    private static AgentEvaluationRevision Validated(AgentRunSpec spec, Guid id, Guid? parent, AgentCardQuantity[] entries)
    {
        var names = entries.ToDictionary(entry => entry.CardId, entry => entry.CardId == Land ? "Island" : entry.CardId.ToString());
        var validator = new AgentDeckValidator(new FixtureFacts(), new FixtureFacts());
        return new AgentEvaluationRevision
        {
            Revision = new AgentDeckRevision { RevisionId = id, BaseRevisionId = parent, IntentRevisionId = IntentId, Entries = entries },
            Validation = validator.Validate(spec, entries, names, requireComplete: false)
        };
    }

    private static AgentEvaluationRequest GameChangerCapRequest(int baselineQuantity, int candidateQuantity)
    {
        const int cap = 0;
        const string exceeded = "The sealed Game Changer cap is exceeded.";
        var request = Tune(RoleCount());
        return request with
        {
            Spec = request.Spec with { Constraints = request.Spec.Constraints with { GameChangerCap = cap } },
            Baseline = WithCapResult(request.Baseline, baselineQuantity),
            Candidate = WithCapResult(request.Candidate!, candidateQuantity)
        };

        static AgentEvaluationRevision WithCapResult(AgentEvaluationRevision revision, int quantity)
        {
            var capResult = new AgentGameChangerCapResult
            {
                Cap = cap,
                Status = quantity > cap ? AgentGameChangerCapStatus.Fail : AgentGameChangerCapStatus.Pass,
                GameChangerQuantity = quantity
            };
            var failures = revision.Validation.Failures;
            if (capResult.Status == AgentGameChangerCapStatus.Fail)
            {
                failures = [.. failures, new AgentDeckValidationIssue
                {
                    Reason = AgentDeckValidationReason.GameChangerCap,
                    Detail = exceeded
                }];
            }

            return revision with { Validation = revision.Validation with { GameChangerCap = capResult, Failures = failures } };
        }
    }

    private static AgentEvaluationRequest Observe(
        AgentEvaluationRequest request, int index, AgentGoalObservation before, AgentGoalObservation after)
    {
        var candidate = request.Candidate!;
        return request with
        {
            Baseline = WithEvidence(request.Baseline, index, Evidence(request.Baseline, index, before)),
            Candidate = WithEvidence(candidate, index, Evidence(candidate, index, after))
        };
    }

    private static AgentEvaluationRevision WithEvidence(
        AgentEvaluationRevision revision, int index, AgentEvidence<AgentGoalObservation> evidence)
    {
        var observations = revision.GoalEvidence.ToDictionary(item => item.Key, item => item.Value);
        observations[index] = evidence;
        return revision with { GoalEvidence = observations };
    }

    private static AgentEvidence<AgentGoalObservation> Evidence(
        AgentEvaluationRevision revision, int index, AgentGoalObservation observation) => new()
        {
            EvidenceId = new Guid(index + 1, 0, 0, revision.Revision.RevisionId.ToByteArray()[8..]),
            Tool = "fixture",
            Provider = AgentProvider.Local,
            DeckRevisionId = revision.Revision.RevisionId,
            IntentRevisionId = revision.Revision.IntentRevisionId,
            ParameterHash = "fixture-parameters",
            Settings = new AgentToolSettings { Seed = 17 },
            ObservedAt = ObservedAt,
            Fingerprint = new AgentSourceFingerprint { Source = "fixture", LocalContentHash = "fixture-snapshot" },
            Status = AgentEvidenceStatus.Available,
            Freshness = AgentEvidenceFreshness.Fresh,
            Completeness = AgentEvidenceCompleteness.Complete,
            Result = observation
        };

    private static AgentCardQuantity[] Deck(int lands, params Guid[] cards) =>
        [Entry(AgentEvaluationPolicyTests.Commander) with { Zone = AgentZone.CommandZone }, Entry(Land) with { Quantity = lands }, .. cards.Select(Entry)];

    private static AgentCardQuantity Entry(Guid id) => new() { CardId = id, Zone = AgentZone.MainDeck, Quantity = 1 };

    private sealed class FixtureFacts : IAgentCommanderFacts, IModularCardLegalityCatalog
    {
        public AgentCommanderFacts? GetFacts(Guid cardId) =>
            cardId == AgentEvaluationPolicyTests.Commander ? new AgentCommanderFacts { TypeLine = "Legendary Creature — Human", OracleText = "", Keywords = [], FaceTexts = [] } : null;

        public ModularCardLegalityFacts? GetFacts(string normalizedCardName) =>
            new() { ColorIdentity = ["U"], IsBanned = false, IsSingletonExempt = normalizedCardName == "island" };
    }
}
