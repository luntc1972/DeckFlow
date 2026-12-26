using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Studio.ViewModels.Agent;
using Microsoft.Extensions.Logging;

namespace DeckFlow.Studio.Services.Agent;

/// <summary>Owns setup operations for the lifetime of the workbench session.</summary>
public sealed class AgentRunSetupCoordinator(
    IAgentRunService runs,
    AgentWorkbenchSessionState session,
    AgentCliFailureJournal journal,
    ILogger<AgentRunSetupCoordinator> logger)
{
    /// <summary>Occurs when the draft or operation state changes. The argument is the run ID if initialization just created a run.</summary>
    public event Action<Guid?>? Changed;

    /// <summary>Imports the current deck source into the session draft.</summary>
    public async Task DraftAsync(AgentDraftRunSpecRequest request)
    {
        if (session.Draft?.Fields is not { } draft || draft.IsDrafting
            || draft.InitializePhase == AgentRunInitializePhase.Initializing
            || request.SourceKind != draft.SourceKind || request.Source != draft.Source)
        {
            return;
        }

        draft.ClearImport();
        var version = draft.SourceVersion;
        draft.IsDrafting = true;
        Changed?.Invoke(null);
        try
        {
            AgentWorkbenchResult<AgentRunSpecDraft> result;
            try
            {
                result = request.Validate() is { } validation
                    ? AgentWorkbenchResult<AgentRunSpecDraft>.MalformedInput(Guid.Empty, validation)
                    : await runs.DraftRunSpecAsync(request);
            }
            catch (Exception exception)
            {
                var operationId = Guid.NewGuid();
                logger.LogError("Unexpected run draft failure for operation {OperationId} ({ExceptionType}).",
                    operationId, exception.GetType().Name);
                result = AgentWorkbenchResult<AgentRunSpecDraft>.ExecutionFailure(operationId,
                    "Studio could not draft the run spec.");
            }

            if (session.Draft?.Fields == draft && version == draft.SourceVersion
                && request.SourceKind == draft.SourceKind && request.Source == draft.Source)
            {
                draft.Import = result;
                draft.ImportFailure = result.OperationId == Guid.Empty ? null : journal.Find(result.OperationId);
            }
        }
        finally
        {
            draft.IsDrafting = false;
            Changed?.Invoke(null);
        }
    }

    internal bool MayInitialize => session.Draft?.Fields is { IsDrafting: false } draft
        && draft.InitializePhase != AgentRunInitializePhase.Initializing
        && (draft.InitializePhase != AgentRunInitializePhase.Unknown || draft.LibraryChecked);

    /// <summary>Submits the reviewed draft once and records what happened.</summary>
    public async Task InitializeAsync(AgentInitializeRunRequest? request)
    {
        if (request is null || !MayInitialize || session.Draft?.Fields is not { } draft)
        {
            return;
        }

        draft.InitializePhase = AgentRunInitializePhase.Initializing;
        draft.LibraryChecked = false;
        var context = new AgentWorkbenchOperationContext
        {
            Caller = AgentWorkbenchCaller.Owner,
            OperationId = Guid.NewGuid()
        };
        AgentRunInitializationResult result;
        try
        {
            var pending = runs.InitializeAsync(request, context);
            Changed?.Invoke(null);
            result = await pending;
        }
        catch (Exception exception)
        {
            logger.LogError("Unexpected run initialization failure for operation {OperationId} ({ExceptionType}).",
                context.OperationId, exception.GetType().Name);
            result = new(AgentRunInitializationKind.Unknown, null, AgentWorkbenchOutcome.ExecutionFailure,
                "Studio does not know whether the run was created.", context.OperationId, false);
        }

        draft.InitializeResult = result;
        draft.InitializeFailure = journal.Find(result.OperationId);
        if (result.Kind == AgentRunInitializationKind.Created && result.RunId is { } runId)
        {
            session.LastRunId = runId.ToString();
            session.Draft = null;
            session.SetupVisible = false;
        }
        else
        {
            draft.InitializePhase = result.Kind == AgentRunInitializationKind.NotCreated
                ? AgentRunInitializePhase.Failed : AgentRunInitializePhase.Unknown;
        }

        Changed?.Invoke(result.Kind == AgentRunInitializationKind.Created ? result.RunId : null);
    }

    /// <summary>Records the owner's confirmation that the run is absent from the library.</summary>
    public void RecordLibraryCheck(bool isChecked)
    {
        if (session.Draft?.Fields is { InitializePhase: AgentRunInitializePhase.Unknown } draft)
        {
            draft.LibraryChecked = isChecked;
            Changed?.Invoke(null);
        }
    }
}
