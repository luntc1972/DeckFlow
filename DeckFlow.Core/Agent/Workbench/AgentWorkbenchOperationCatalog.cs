namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Describes adapter policy, nominal charges, and CLI pre-call exhaustion gates.</summary>
public static class AgentWorkbenchOperationCatalog
{
    private static readonly IReadOnlyList<AgentMode> PreRun = Array.Empty<AgentMode>();
    private static readonly IReadOnlyList<AgentMode> AllModes =
        Array.AsReadOnly(new[] { AgentMode.Trim, AgentMode.Tune, AgentMode.Analyze });
    private static readonly IReadOnlyList<AgentMode> TuneTrim = Array.AsReadOnly(new[] { AgentMode.Trim, AgentMode.Tune });
    private static readonly IReadOnlyList<AgentMode> AnalyzeOnly = Array.AsReadOnly(new[] { AgentMode.Analyze });

    /// <summary>DeckFlow.CLI/AgentTools/Commands/DraftRunSpecTool.cs:26. Pre-run. The adapter enforces Owner; the CLI tool has no caller check.</summary>
    private static readonly AgentWorkbenchOperationRule DraftRunSpec = new()
    {
        Operation = AgentWorkbenchOperation.DraftRunSpec,
        CliVerb = "tool draft-run-spec",
        OwnerOnly = true,
        AllowedModes = PreRun,
        ChargedCounter = AgentWorkbenchChargedCounter.None,
        ExhaustionGate = AgentWorkbenchExhaustionGate.None,
        Notes = "Pre-run. The adapter enforces Owner; the CLI tool has no caller check."
    };

    /// <summary>DeckFlow.CLI/Agent/AgentCommands.cs:87; DeckFlow.Core/Agent/AgentRunInitializer.cs:58.</summary>
    private static readonly AgentWorkbenchOperationRule Initialize = new()
    {
        Operation = AgentWorkbenchOperation.Initialize,
        CliVerb = "agent init",
        OwnerOnly = true,
        AllowedModes = AllModes,
        ChargedCounter = AgentWorkbenchChargedCounter.None,
        ExhaustionGate = AgentWorkbenchExhaustionGate.None
    };

    /// <summary>DeckFlow.CLI/Agent/AgentCommands.cs:90; DeckFlow.Core/Agent/AgentCostTable.cs:26.</summary>
    private static readonly AgentWorkbenchOperationRule Status = new()
    {
        Operation = AgentWorkbenchOperation.Status,
        CliVerb = "agent status",
        AllowedModes = AllModes,
        ChargedCounter = AgentWorkbenchChargedCounter.None,
        ExhaustionGate = AgentWorkbenchExhaustionGate.None
    };

    /// <summary>DeckFlow.CLI/Agent/AgentCommands.cs:94; DeckFlow.CLI/Agent/AgentCommandSession.cs:458. Cache hits and failures after reservation still charge; pre-call refusals do not.</summary>
    private static readonly AgentWorkbenchOperationRule Observe = new()
    {
        Operation = AgentWorkbenchOperation.Observe,
        CliVerb = "agent observe",
        AllowedModes = AllModes,
        ChargedCounter = AgentWorkbenchChargedCounter.Observation,
        ExhaustionGate = AgentWorkbenchExhaustionGate.AnyCounter,
        Notes = "Cache hits and failures after reservation still charge; pre-call refusals do not."
    };

    /// <summary>DeckFlow.CLI/Agent/AgentCommands.cs:113; DeckFlow.CLI/Agent/AgentCommandSession.cs:465. Trim with OriginalOnly is refused (UnsupportedPool).</summary>
    private static readonly AgentWorkbenchOperationRule Discover = new()
    {
        Operation = AgentWorkbenchOperation.Discover,
        CliVerb = "agent discover",
        AllowedModes = AllModes,
        ChargedCounter = AgentWorkbenchChargedCounter.Observation,
        ExhaustionGate = AgentWorkbenchExhaustionGate.AnyCounter,
        Notes = "Trim with OriginalOnly is refused (UnsupportedPool)."
    };

    /// <summary>DeckFlow.CLI/Agent/AgentCommandSession.cs:246; DeckFlow.Core/Agent/AgentRevisionWorkflow.cs:77; DeckFlow.Core/Agent/AgentRevisionWorkflow.GoalMeasurements.cs:81. Stored previews can replay; a replacement or provider retry can charge another Proposal. The store decides at reservation time and can reuse a pending reservation when a stored preview is missing. Goal measurement may charge one Observation. Observation exhaustion never blocks preview.</summary>
    private static readonly AgentWorkbenchOperationRule Preview = new()
    {
        Operation = AgentWorkbenchOperation.Preview,
        CliVerb = "agent preview",
        AllowedModes = AllModes,
        ChargedCounter = AgentWorkbenchChargedCounter.Proposal,
        ConditionalSecondCharge = AgentWorkbenchChargedCounter.Observation,
        ExhaustionGate = AgentWorkbenchExhaustionGate.DeadlineOnly,
        Notes = "Stored previews can replay; a replacement or provider retry can charge another Proposal. The store decides at reservation time and can reuse a pending reservation when a stored preview is missing. Goal measurement may charge one Observation. Observation exhaustion never blocks preview."
    };

    /// <summary>DeckFlow.CLI/Agent/AgentCommandSession.cs:346; DeckFlow.CLI/Agent/AgentCommandReport.cs:130.</summary>
    private static readonly AgentWorkbenchOperationRule Apply = new()
    {
        Operation = AgentWorkbenchOperation.Apply,
        CliVerb = "agent apply",
        AllowedModes = TuneTrim,
        ChargedCounter = AgentWorkbenchChargedCounter.AcceptedRevision,
        ExhaustionGate = AgentWorkbenchExhaustionGate.AcceptedRevisions
    };

    /// <summary>DeckFlow.CLI/Agent/AgentCommandSession.cs:362; DeckFlow.Core/Agent/AgentCostTable.cs:26. Available in Analyze as well.</summary>
    private static readonly AgentWorkbenchOperationRule Reject = new()
    {
        Operation = AgentWorkbenchOperation.Reject,
        CliVerb = "agent reject",
        AllowedModes = AllModes,
        ChargedCounter = AgentWorkbenchChargedCounter.None,
        ExhaustionGate = AgentWorkbenchExhaustionGate.None,
        Notes = "Available in Analyze as well."
    };

    /// <summary>DeckFlow.CLI/Agent/AgentCommandSession.cs:377; DeckFlow.Core/Agent/AgentRunStore.Rollback.cs:12. Valid owner authorization removes the charge and all exhaustion gates. The store reserves a Proposal without it, although AgentCostTable.For(Rollback) is zero.</summary>
    private static readonly AgentWorkbenchOperationRule Rollback = new()
    {
        Operation = AgentWorkbenchOperation.Rollback,
        CliVerb = "agent rollback",
        AllowedModes = TuneTrim,
        ChargedCounter = AgentWorkbenchChargedCounter.Proposal,
        ExhaustionGate = AgentWorkbenchExhaustionGate.AnyCounter,
        Notes = "Valid owner authorization removes the charge and all exhaustion gates. The store reserves a Proposal without it, although AgentCostTable.For(Rollback) is zero."
    };

    /// <summary>DeckFlow.CLI/Agent/AgentCommandSession.cs:108; DeckFlow.Core/Agent/AgentRevisionWorkflow.GoalMeasurements.cs:81. Charges a second counter when goal measurement is reserved.</summary>
    private static readonly AgentWorkbenchOperationRule Import = new()
    {
        Operation = AgentWorkbenchOperation.Import,
        CliVerb = "agent import",
        OwnerOnly = true,
        AllowedModes = AnalyzeOnly,
        ChargedCounter = AgentWorkbenchChargedCounter.Proposal,
        ConditionalSecondCharge = AgentWorkbenchChargedCounter.Observation,
        ExhaustionGate = AgentWorkbenchExhaustionGate.Proposals,
        Notes = "Charges a second counter when goal measurement is reserved."
    };

    /// <summary>DeckFlow.CLI/Agent/AgentCommandSession.cs:561.</summary>
    private static readonly AgentWorkbenchOperationRule CompareAnalyze = new()
    {
        Operation = AgentWorkbenchOperation.CompareAnalyze,
        CliVerb = "agent compare",
        AllowedModes = AnalyzeOnly,
        ChargedCounter = AgentWorkbenchChargedCounter.None,
        ExhaustionGate = AgentWorkbenchExhaustionGate.None
    };

    /// <summary>DeckFlow.CLI/Agent/AgentCommandSession.cs:434; DeckFlow.CLI/Agent/AgentCommandSession.cs:458. In Tune and Trim the primary revision must be current.</summary>
    private static readonly AgentWorkbenchOperationRule CompareRevisions = new()
    {
        Operation = AgentWorkbenchOperation.CompareRevisions,
        CliVerb = "agent observe diff/compare --against",
        AllowedModes = AllModes,
        ChargedCounter = AgentWorkbenchChargedCounter.Observation,
        ExhaustionGate = AgentWorkbenchExhaustionGate.AnyCounter,
        Notes = "In Tune and Trim the primary revision must be current."
    };

    /// <summary>DeckFlow.CLI/Agent/AgentCommandSession.cs:398; DeckFlow.Core/Agent/AgentRevisionWorkflow.cs:277. Remains available after budget or deadline exhaustion.</summary>
    private static readonly AgentWorkbenchOperationRule Finish = new()
    {
        Operation = AgentWorkbenchOperation.Finish,
        CliVerb = "agent finish",
        AllowedModes = TuneTrim,
        ChargedCounter = AgentWorkbenchChargedCounter.None,
        ExhaustionGate = AgentWorkbenchExhaustionGate.None,
        Notes = "Remains available after budget or deadline exhaustion."
    };

    private static readonly AgentWorkbenchOperationRule Ruling = new()
    {
        Operation = AgentWorkbenchOperation.Ruling,
        CliVerb = "agent ruling",
        AllowedModes = AllModes,
        ChargedCounter = AgentWorkbenchChargedCounter.None,
        ExhaustionGate = AgentWorkbenchExhaustionGate.None
    };

    /// <summary>Gets one rule per operation.</summary>
    public static IReadOnlyList<AgentWorkbenchOperationRule> Rows { get; } = Array.AsReadOnly(new[]
    {
        DraftRunSpec, Initialize, Status, Observe, Discover, Preview, Apply, Reject, Rollback, Import,
        CompareAnalyze, CompareRevisions, Finish, Ruling
    });

    private static readonly IReadOnlyDictionary<AgentWorkbenchOperation, AgentWorkbenchOperationRule> Rules =
        Rows.ToDictionary(rule => rule.Operation);

    /// <summary>Gets the rule for an operation.</summary>
    public static AgentWorkbenchOperationRule GetRule(AgentWorkbenchOperation operation) => Rules[operation];

    /// <summary>Checks whether the caller, run mode, and pool allow the operation.</summary>
    public static bool IsAllowed(AgentWorkbenchOperation operation, AgentMode mode, AgentPoolMode pool, AgentWorkbenchCaller caller)
    {
        var rule = GetRule(operation);
        return AllModes.Contains(mode)
            && (!rule.OwnerOnly || caller == AgentWorkbenchCaller.Owner)
            && (rule.AllowedModes.Count == 0 || rule.AllowedModes.Contains(mode))
            && (operation != AgentWorkbenchOperation.Discover || IsToolAllowed(AgentObservationTool.Discover, mode, pool));
    }

    /// <summary>Checks whether an observation tool is supported by the run mode and pool.</summary>
    public static bool IsToolAllowed(AgentObservationTool tool, AgentMode mode, AgentPoolMode pool) =>
        AllModes.Contains(mode) && Enum.IsDefined(tool)
        && (tool != AgentObservationTool.SwapTest || mode == AgentMode.Analyze
            || (mode == AgentMode.Tune && pool is AgentPoolMode.ApprovedList or AgentPoolMode.AllLegal))
        && (pool != AgentPoolMode.OriginalOnly
            || (tool != AgentObservationTool.Candidates
                && (tool != AgentObservationTool.Discover || mode != AgentMode.Trim)));

    /// <summary>Gets the nominal primary charge. Only rollback uses the validated owner authorization flag.</summary>
    public static AgentWorkbenchChargedCounter ChargeFor(AgentWorkbenchOperation operation, bool ownerAuthorized) =>
        operation == AgentWorkbenchOperation.Rollback && ownerAuthorized
            ? AgentWorkbenchChargedCounter.None
            : GetRule(operation).ChargedCounter;

    /// <summary>Checks the CLI pre-call gate. Only rollback uses the validated owner authorization flag.</summary>
    public static bool IsBlockedByBudget(AgentWorkbenchOperation operation, AgentBudgetSnapshot budget, bool deadlinePassed,
        bool ownerAuthorized)
    {
        if (operation == AgentWorkbenchOperation.Rollback && ownerAuthorized)
        {
            return false;
        }

        return GetRule(operation).ExhaustionGate switch
        {
            AgentWorkbenchExhaustionGate.None => false,
            AgentWorkbenchExhaustionGate.DeadlineOnly => deadlinePassed,
            AgentWorkbenchExhaustionGate.Proposals => deadlinePassed || budget.Proposals.Exhausted,
            AgentWorkbenchExhaustionGate.AcceptedRevisions => deadlinePassed || budget.AcceptedRevisions.Exhausted,
            AgentWorkbenchExhaustionGate.AnyCounter => deadlinePassed || budget.Observations.Exhausted
                || budget.Proposals.Exhausted || budget.AcceptedRevisions.Exhausted,
            _ => throw new InvalidOperationException("The exhaustion gate is unsupported.")
        };
    }
}
