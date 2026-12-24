using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Studio.Services.Agent;
using DeckFlow.Studio.ViewModels.Agent;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DeckFlow.Studio.Tests.Services.Agent;

/// <summary>Exercises the setup operations independently of the Workbench page.</summary>
public sealed class AgentRunSetupCoordinatorTests
{
    private const string Url = "https://archidekt.com/decks/123";

    [Fact]
    public async Task InitializeAsync_DuplicateDuringInitialization_SubmitsOnlyOnce()
    {
        var (setup, session, runs) = Arrange();
        var completion = new TaskCompletionSource<AgentRunInitializationResult>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        runs.InitializeOverride = (_, _) => completion.Task;
        var request = ReviewedRequest();

        var pending = setup.InitializeAsync(request);
        Assert.Equal(AgentRunInitializePhase.Initializing, session.Draft!.Value.Fields.InitializePhase);
        await setup.InitializeAsync(request);
        Assert.Equal(1, runs.InitializeRequests);

        completion.SetResult(new(AgentRunInitializationKind.Created, runs.RunId,
            AgentWorkbenchOutcome.Succeeded, "Initialized a run.", Guid.NewGuid(), false));
        await pending;
        Assert.Equal(runs.RunId.ToString(), session.LastRunId);
        Assert.Null(session.Draft);
        Assert.False(session.SetupVisible);
    }

    [Fact]
    public async Task InitializeAsync_NotCreatedWithJournalFailure_AttachesFailureAndSetsFailedPhase()
    {
        var journal = new AgentCliFailureJournal();
        var (setup, session, runs) = Arrange(journal);
        var failure = new AgentCliFailure("The CLI could not initialize the run.", "init_error", Guid.NewGuid(), []);
        journal.Record(failure);
        runs.InitializeOverride = (_, _) => Task.FromResult(new AgentRunInitializationResult(
            AgentRunInitializationKind.NotCreated, null, AgentWorkbenchOutcome.ExecutionFailure,
            failure.Sentence, failure.CorrelationId, true));

        await setup.InitializeAsync(ReviewedRequest());

        var draft = session.Draft!.Value.Fields;
        Assert.Same(failure, draft.InitializeFailure);
        Assert.Equal(AgentRunInitializePhase.Failed, draft.InitializePhase);
    }

    [Fact]
    public async Task InitializeAsync_UnexpectedException_BlocksRetryUntilLibraryConfirmed()
    {
        var logger = new SetupLogger();
        var (setup, session, runs) = Arrange(logger: logger);
        runs.InitializeOverride = (_, _) => throw new InvalidOperationException(Url);
        var request = ReviewedRequest();

        await setup.InitializeAsync(request);
        var draft = session.Draft!.Value.Fields;
        Assert.Equal(AgentRunInitializePhase.Unknown, draft.InitializePhase);
        Assert.Equal(AgentRunInitializationKind.Unknown, draft.InitializeResult!.Kind);
        var error = Assert.Single(logger.Entries, entry => entry.Level == LogLevel.Error);
        Assert.Contains("Unexpected run initialization failure for operation", error.Message);
        Assert.Equal($"Unexpected run initialization failure for operation {draft.InitializeResult!.OperationId} (InvalidOperationException).",
            error.Message);
        Assert.Null(error.Exception);

        await setup.InitializeAsync(request);
        Assert.Equal(1, runs.InitializeRequests);
        setup.RecordLibraryCheck(true);
        await setup.InitializeAsync(request);
        Assert.Equal(2, runs.InitializeRequests);
        Assert.False(draft.LibraryChecked);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DraftAsync_DraftRemovedOrReplaced_DropsLateResult(bool replace)
    {
        var (setup, session, runs) = Arrange();
        var original = session.Draft!.Value.Fields;
        var completion = new TaskCompletionSource<AgentWorkbenchResult<AgentRunSpecDraft>>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        runs.DraftOverride = _ => completion.Task;

        var pending = setup.DraftAsync(SourceRequest());
        Assert.True(original.IsDrafting);
        var replacement = new AgentRunDraftState { Source = Url + "4" };
        session.Draft = replace ? (replacement, 1) : null;
        completion.SetResult(AgentRunSetupWizardTests.SuccessfulDraft());
        await pending;

        Assert.False(original.IsDrafting);
        Assert.Null(original.Import);
        Assert.Null(replacement.Import);
        Assert.Equal(replace ? replacement : null, session.Draft?.Fields);
    }

    [Fact]
    public async Task DraftAsync_UnexpectedException_StoresFailedImportAndNotifies()
    {
        var logger = new SetupLogger();
        var (setup, session, runs) = Arrange(logger: logger);
        var draft = session.Draft!.Value.Fields;
        runs.DraftOverride = _ => throw new InvalidOperationException(Url);
        var draftingStates = new List<bool>();
        setup.Changed += _ => draftingStates.Add(draft.IsDrafting);

        await setup.DraftAsync(SourceRequest());

        Assert.False(draft.IsDrafting);
        Assert.NotNull(draft.Import);
        Assert.Equal(AgentWorkbenchOutcome.ExecutionFailure, draft.Import.Outcome);
        Assert.Equal("Studio could not draft the run spec.", draft.Import.Message);
        Assert.Equal(new[] { true, false }, draftingStates);
        var error = Assert.Single(logger.Entries, entry => entry.Level == LogLevel.Error);
        Assert.Equal($"Unexpected run draft failure for operation {draft.Import.OperationId} (InvalidOperationException).",
            error.Message);
        Assert.Null(error.Exception);
    }

    [Fact]
    public async Task DraftAsync_PreviousImport_ClearsImportAndChoicesBeforeServiceCall()
    {
        var (setup, session, runs) = Arrange();
        var draft = session.Draft!.Value.Fields;
        var card = Guid.NewGuid();
        draft.ApprovedCards.Add(card);
        draft.ApproveAllLegal = true;
        draft.ProtectedCards.Add(card);
        draft.PackageName = "Previous package";
        draft.PackageCards.Add(card);
        var result = AgentRunSetupWizardTests.SuccessfulDraft();
        draft.Import = result;
        draft.ImportFailure = new AgentCliFailure("Previous import failed.", "ExecutionFailure", Guid.NewGuid(), []);
        var version = draft.SourceVersion;
        var source = draft.Source;
        var sourceKind = draft.SourceKind;
        Action? assertCaptured = null;
        runs.DraftOverride = _ =>
        {
            var state = (ApprovedCards: draft.ApprovedCards.ToArray(), draft.ApproveAllLegal,
                ProtectedCards: draft.ProtectedCards.ToArray(), draft.PackageName,
                PackageCards: draft.PackageCards.ToArray(), draft.Import, draft.ImportFailure,
                draft.SourceVersion, draft.Source, draft.SourceKind);
            assertCaptured = () =>
            {
                Assert.Empty(state.ApprovedCards);
                Assert.False(state.ApproveAllLegal);
                Assert.Empty(state.ProtectedCards);
                Assert.Empty(state.PackageName);
                Assert.Empty(state.PackageCards);
                Assert.Null(state.Import);
                Assert.Null(state.ImportFailure);
                Assert.True(state.SourceVersion > version);
                Assert.Equal(source, state.Source);
                Assert.Equal(sourceKind, state.SourceKind);
            };
            return Task.FromResult(result);
        };

        await setup.DraftAsync(SourceRequest());

        Assert.NotNull(assertCaptured);
        assertCaptured();
    }

    [Fact]
    public async Task DraftAsync_DuplicateDuringImport_PreservesChoicesAndAttachesFirstResult()
    {
        var (setup, session, runs) = Arrange();
        var draft = session.Draft!.Value.Fields;
        var completion = new TaskCompletionSource<AgentWorkbenchResult<AgentRunSpecDraft>>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var requests = 0;
        runs.DraftOverride = _ =>
        {
            requests++;
            return completion.Task;
        };

        var pending = setup.DraftAsync(SourceRequest());
        draft.ApproveAllLegal = true;
        var version = draft.SourceVersion;
        await setup.DraftAsync(SourceRequest());
        Assert.Equal(1, requests);
        Assert.True(draft.ApproveAllLegal);
        Assert.Equal(version, draft.SourceVersion);

        var result = AgentRunSetupWizardTests.SuccessfulDraft();
        completion.SetResult(result);
        await pending;
        Assert.Same(result, draft.Import);
    }

    private static AgentDraftRunSpecRequest SourceRequest() => new()
    {
        SourceKind = AgentDraftDeckSourceKind.Url,
        Source = Url
    };

    private static AgentInitializeRunRequest ReviewedRequest() => new()
    {
        Spec = AgentRunSetupWizardTests.SuccessfulDraft().Value!.Spec,
        Budget = new()
    };

    private sealed class SetupLogger : ILogger<AgentRunSetupCoordinator>
    {
        public List<(LogLevel Level, string Message, Exception? Exception)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Entries.Add((logLevel, formatter(state, exception), exception));
        }
    }

    private static (AgentRunSetupCoordinator Setup, AgentWorkbenchSessionState Session, FakeAgentServices Runs) Arrange(
        AgentCliFailureJournal? journal = null, ILogger<AgentRunSetupCoordinator>? logger = null)
    {
        var session = new AgentWorkbenchSessionState
        {
            Draft = (new AgentRunDraftState { Source = Url }, 1),
            SetupVisible = true
        };
        var runs = new FakeAgentServices(AgentMode.Tune);
        var setup = new AgentRunSetupCoordinator(runs, session, journal ?? new AgentCliFailureJournal(),
            logger ?? NullLogger<AgentRunSetupCoordinator>.Instance);
        return (setup, session, runs);
    }
}
