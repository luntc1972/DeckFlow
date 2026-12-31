using DeckFlow.Core.CutLab;
using DeckFlow.Web.Services.CutLab;
using System.Text.Json;
using System.Text.Json.Nodes;
using DeckFlow.CLI.AgentTools;
using DeckFlow.CLI.AgentTools.Rulings;
using DeckFlow.CLI.CategoryKnowledgeApi;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Core.Normalization;
using Microsoft.Extensions.DependencyInjection;
using DeckFlow.Core.Knowledge.Discovery;
using Request = DeckFlow.CLI.Agent.AgentCommands.Request;

namespace DeckFlow.CLI.Agent;

internal sealed class AgentCommandSession(
    Func<string, string?> getEnvironment,
    TextReader stdin,
    TimeProvider clock,
    IAgentRunRootProbe? rootProbe,
    Func<AgentRunStore, string, string, AgentObservationSession>? observationFactory,
    Func<AgentObservationRequestBudget?, ServiceProvider>? cardResolutionServices,
    Func<AgentRunDeckRulings, IAgentGoalEvidenceProducer?>? goalEvidenceProducerFactory = null,
    Func<CategoryKnowledgeApiClientOptions, ServiceProvider>? apiRoleServices = null)
{
    internal AgentCommandSession(
        Func<string, string?> getEnvironment,
        TextReader stdin,
        TimeProvider clock,
        IAgentRunRootProbe? rootProbe,
        Func<AgentRunStore, string, string, AgentObservationSession>? observationFactory,
        Func<ServiceProvider>? unbudgetedCardResolutionServices,
        Func<AgentRunDeckRulings, IAgentGoalEvidenceProducer?>? goalEvidenceProducerFactory = null,
        Func<CategoryKnowledgeApiClientOptions, ServiceProvider>? apiRoleServices = null)
        : this(getEnvironment, stdin, clock, rootProbe, observationFactory,
            unbudgetedCardResolutionServices is null ? null : _ => unbudgetedCardResolutionServices(),
            goalEvidenceProducerFactory, apiRoleServices)
    {
    }

    private const int MaximumRationaleLength = 2048;
    private readonly string? _dataDir = getEnvironment("MTG_DATA_DIR");
    private readonly string? _inputDir = getEnvironment("DECKFLOW_AGENT_INPUT_DIR");
    private readonly bool _isSupervised = getEnvironment("DECKFLOW_AGENT_SUPERVISED") == "1";

    internal void RequireOwner(string verb)
    {
        if (_isSupervised)
        {
            throw new AgentCommandException(
                $"The '{verb}' command is unavailable in a supervised session. The owner decides in the Workbench or in a terminal of their own. The agent must stop.",
                AgentErrorCode.UserAuthorizationRequired);
        }
    }

    internal async Task<object?> RulingAsync(Request request, string? inputName, CancellationToken cancellationToken = default)
    {
        using var services = BuildServices();
        var handler = new AgentRulingSession(services.GetRequiredService<AgentRunStore>(), getEnvironment,
            services.GetRequiredService<IAgentRunRootProbe>(), CreateRulingsStore);
        return await handler.RunAsync(request.RunId!, stdin, _inputDir, inputName, cancellationToken);
    }

    /// <summary>Creates a rulings store using the command session clock.</summary>
    private RulingsStore CreateRulingsStore(string folder) => new(folder, clock);

    private AgentRunDeckRulings CreateDeckRulings(IServiceProvider services, AgentRunState state) =>
        new(state.RunSpec.DeckName, getEnvironment, services.GetRequiredService<IAgentRunRootProbe>(), CreateRulingsStore);

    internal AgentRunState Open(string runId)
    {
        var launchedRunId = getEnvironment("DECKFLOW_AGENT_RUN_ID");
        if (launchedRunId is not null
            && (!Guid.TryParseExact(launchedRunId, "D", out var allowedRunId)
                || !string.Equals(runId, allowedRunId.ToString("D"), StringComparison.OrdinalIgnoreCase)))
        {
            throw new AgentCommandException("The requested run ID does not match DECKFLOW_AGENT_RUN_ID for this session.",
                AgentErrorCode.InvalidRunInput);
        }

        using var services = BuildServices();
        return AgentCommandException.Require(services.GetRequiredService<AgentRunStore>().Open(runId));
    }

    internal async Task<object?> InitAsync(string specPath, string budgetPath, Request request, CancellationToken cancellationToken)
    {
        const string inputName = "run spec";
        AgentCommandRunSpec input;
        try
        {
            input = AgentCommandJson.Parse<AgentCommandRunSpec>(AgentCommandJson.ReadFile(specPath, inputName), inputName);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException
            or NotSupportedException)
        {
            throw new AgentCommandException("The user run-spec file could not be read.", AgentErrorCode.UserAuthorizationRequired);
        }

        if (input.SchemaVersion != 1)
        {
            throw new AgentCommandException("Run-spec schemaVersion must be 1.");
        }

        using var services = BuildServices();
        var store = services.GetRequiredService<AgentRunStore>();
        if (input.RunId is { } existing)
        {
            request.RunId = existing.ToString("D");
            request.State = AgentCommandException.Require(store.Open(request.RunId));
            throw new AgentCommandException("This run already exists.", AgentErrorCode.RunAlreadyExists);
        }

        ValidateCatalog(input);
        var now = clock.GetUtcNow();
        var initialized = AgentValidationComposition.Initialize(services, input.ToRequest(budgetPath), new AgentCommandBudgetFiles(), now);
        if (initialized.Spec is not { } spec)
        {
            var error = initialized.Error ?? AgentErrorCode.InvalidRunInput;
            throw new AgentCommandException(error.ToString(), error);
        }

        var revision = new AgentDeckRevision
        {
            RevisionId = Guid.NewGuid(),
            DeckHash = spec.InitialDeckHash,
            Entries = input.InitialDeck,
            CreatedAt = now
        };
        using var resolverServices = BuildCardResolutionServices(spec, requestBudget: null);
        var (catalog, verifiedCards, unconfirmedCards) = await AgentValidationComposition.ResolveCardCatalogAsync(
            resolverServices, input, cancellationToken);
        request.Warnings.AddRange(AgentInitCardWarnings.Format(input, unconfirmedCards));
        var apiEnvironment = _isSupervised || (cardResolutionServices is not null && apiRoleServices is null)
            ? null
            : getEnvironment;
        var (roles, categoryDataAvailable) = await new AgentCatalogRoleAssigner(
            apiEnvironment, apiRoleServices, spec.ToolSettings.FeatureFlags, clock).AssignAsync(
            resolverServices, catalog, verifiedCards, input, PrivateDataDir()!, cancellationToken, request.Warnings.Add);
        if (roles is not null)
        {
            catalog = catalog with
            {
                Cards = catalog.Cards.ToDictionary(entry => entry.Key,
                    entry => entry.Value with { Roles = roles[entry.Key] })
            };
        }

        catalog = catalog with { CardDetails = new AgentRunCardDetails { CategoryDataAvailable = categoryDataAvailable } };
        cancellationToken.ThrowIfCancellationRequested();
        request.RunId = spec.RunId.ToString("D");
        request.State = AgentCommandException.Require(store.Create(spec, revision,
            [JsonSerializer.SerializeToElement(catalog, AgentCommandJson.Stored)]));
        request.RevisionId = revision.RevisionId;
        return new { revision.DeckHash };
    }

    internal async Task<object?> ImportAsync(Request request, string? authorizationPath, CancellationToken cancellationToken)
    {
        if (_isSupervised && authorizationPath is not null)
        {
            throw new AgentCommandException("The --authorization option for import is unavailable in a supervised session.",
                AgentErrorCode.ImportNotAuthorized);
        }

        var state = request.State!;
        if (state.RunSpec.Mode != AgentMode.Analyze)
        {
            throw new AgentCommandException("Import requires an analyze run.", AgentErrorCode.AnalyzeOperationUnavailable);
        }

        byte[] bytes;
        ImportInput input;
        try
        {
            bytes = await AgentCommandJson.ReadImportBytesAsync(stdin, cancellationToken);
            input = AgentCommandJson.Parse<ImportInput>(bytes);
        }
        catch (Exception exception) when (exception is JsonException or AgentCommandException)
        {
            throw InvalidImportInput();
        }

        if (input.SchemaVersion != 1 || input.Commanders.Concat(input.Cards).Any(card => card is null || card.Quantity <= 0))
        {
            throw InvalidImportInput();
        }

        if (!IsImportAuthorized(authorizationPath, state.RunId, bytes))
        {
            throw new AgentCommandException("Import requires user authorization for this run and stdin content.",
                AgentErrorCode.ImportNotAuthorized);
        }

        CheckBudget(state, AgentRunBudgetGate.Import);
        using var services = BuildServices();
        var store = services.GetRequiredService<AgentRunStore>();
        var catalog = ReadCatalog(store, state);
        var identities = catalog.Names.ToDictionary(pair => pair.Value, pair => catalog.Identity(pair.Key), StringComparer.Ordinal);
        var observation = AgentValidationComposition.CreateObservationSession(services, request.RunId!, _dataDir!, getEnvironment);
        var names = observation.CheckImportNames(
            input.Commanders.Concat(input.Cards).Select(card => card.Name).ToArray(), identities);
        if (names.Error is { } error)
        {
            throw new AgentCommandException(names.Diagnostic!, error);
        }

        var entries = input.Commanders.Select(card => (Card: card, Zone: AgentZone.CommandZone))
            .Concat(input.Cards.Select(card => (Card: card, Zone: AgentZone.MainDeck)))
            .GroupBy(item => (identities[item.Card.Name].CardId, item.Zone))
            .Select(group =>
            {
                var count = group.Sum(item => (long)item.Card.Quantity);
                return new AgentCardQuantity
                {
                    CardId = group.Key.CardId,
                    Zone = group.Key.Zone,
                    Quantity = count <= int.MaxValue ? (int)count : throw InvalidImportInput()
                };
            }).ToArray();

        var imported = AgentCommandException.Require(store.ImportAnalyzeVersion(request.RunId!, entries, catalog.Names));
        request.RevisionId = imported.RevisionId;
        request.BaseRevisionId = imported.BaseRevisionId;
        return AgentCommandException.Require(await CreateWorkflow(services, request, catalog).MeasureImportAsync(
            request.RunId!, imported.RevisionId, cancellationToken));
    }

    private static AgentCommandException InvalidImportInput() =>
        new("Import requires typed deck JSON with schema version 1, names, and positive quantities.", AgentErrorCode.InvalidRunInput);

    private static bool IsImportAuthorized(string? path, Guid runId, byte[] bytes)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        try
        {
            var authorization = AgentCommandJson.Parse<ImportAuthorization>(AgentCommandJson.ReadFile(path));
            return authorization.SchemaVersion == 1 && authorization.RunId == runId
                && authorization.ContentHash == AgentHash.Sha256(bytes);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException
            or NotSupportedException or JsonException or AgentCommandException)
        {
            return false;
        }
    }

    private sealed record ImportInput
    {
        public required int SchemaVersion { get; init; }
        public required IReadOnlyList<ImportCard> Commanders { get; init; }
        public required IReadOnlyList<ImportCard> Cards { get; init; }
    }

    private sealed record ImportCard
    {
        public required string Name { get; init; }
        public required int Quantity { get; init; }
    }

    private sealed record ImportAuthorization
    {
        public required int SchemaVersion { get; init; }
        public required Guid RunId { get; init; }
        public required string ContentHash { get; init; }
    }

    // Why: Stdin callers do not need to supply a session file name.
    internal Task<object?> PreviewAsync(Request request, CancellationToken cancellationToken) =>
        PreviewAsync(request, inputName: null, cancellationToken);

    internal async Task<object?> PreviewAsync(Request request, string? inputName, CancellationToken cancellationToken)
    {
        const string changeSet = "change set";
        var changes = inputName is null
            ? await AgentCommandJson.ReadAsync<ChangeInput>(stdin, changeSet, cancellationToken)
            : AgentCommandJson.Parse<ChangeInput>(
                AgentCommandJson.ReadPreviewFile(_inputDir, inputName, changeSet), changeSet);
        if (changes.BaseRevisionId == Guid.Empty || changes.Adds.Any(IsInvalidChange) || changes.Removes.Any(IsInvalidChange)
            || changes.Rationale?.Length > MaximumRationaleLength)
        {
            throw new AgentCommandException("Change input requires valid revision and card IDs, positive quantities, and a bounded rationale.");
        }

        var strategicAssessments = changes.StrategicAssessments
            ?.Select(assessment => assessment?.ToAssessment() ?? throw InvalidStrategicAssessment())
            .ToArray();
        if (!AgentPreviewStrategicAssessment.AreValidFor(request.State!.RunSpec, strategicAssessments))
        {
            throw InvalidStrategicAssessment();
        }

        request.BaseRevisionId = changes.BaseRevisionId;
        CheckBudget(request.State!, AgentRunBudgetGate.Preview);
        using var services = BuildServices();
        var store = services.GetRequiredService<AgentRunStore>();
        var catalog = ReadCatalog(store, request.State!);
        var workflow = CreateWorkflow(services, request, catalog);
        var preview = AgentCommandException.Require(await workflow.PreviewAsync(request.RunId!, new AgentRevisionChangeSet
        {
            BaseRevisionId = changes.BaseRevisionId,
            Adds = changes.Adds.Select(card => card.ToQuantity()).ToArray(),
            Removes = changes.Removes.Select(card => card.ToQuantity()).ToArray()
        }, baselineEvidence: null, rationale: changes.Rationale,
            (state, ids, token) => ResolvePreviewCardsAsync(services, request, state, ids, token), cancellationToken,
            strategicAssessments));
        var runId = request.RunId!;
        var state = AgentCommandException.Require(store.Open(runId));
        catalog = ReadCatalog(store, state);
        workflow = CreateWorkflow(services, request, catalog);
        var plan = AgentCommandException.Require(workflow.PlanPackageCheck(runId, preview.Id));
        if (plan.Action == AgentPackageCheckAction.Observe)
        {
            var dir = _dataDir!;
            var observation = observationFactory?.Invoke(store, runId, dir)
                ?? AgentValidationComposition.CreateObservationSession(services, runId, dir, getEnvironment,
                    sealedFeatureFlags: state.RunSpec.ToolSettings.FeatureFlags);
            var source = KnowledgeSourceFor(state);
            var (result, reserved) = await observation.ObservePreviewPackageAsync(source, preview, catalog, cancellationToken);
            plan = AgentCommandException.Require(workflow.PlanPackageCheck(runId, preview.Id, result.Error, reserved));
        }

        if (plan.Action == AgentPackageCheckAction.Attach && plan.EvidenceId is { } evidenceId)
        {
            preview = AgentCommandException.Require(workflow.AttachPackageEvidence(runId, preview.Id, evidenceId));
            plan = AgentCommandException.Require(workflow.PlanPackageCheck(runId, preview.Id));
        }

        request.PreviewId = preview.Id;
        request.RevisionId = preview.Candidate.Revision.RevisionId;

        return new
        {
            preview.Changes,
            preview.Evaluation,
            plan.PackageVerification,
            QualitativeJudgment = AgentPreviewJudgments.From(preview.Evaluation),
            Untrusted = new { changes.Rationale }
        };
    }

    private async Task<AgentRunStoreResult<AgentRevisionWorkflow>> ResolvePreviewCardsAsync(
        IServiceProvider services, Request request, AgentRunState state, IReadOnlyList<Guid> cardIds,
        CancellationToken cancellationToken)
    {
        var store = services.GetRequiredService<AgentRunStore>();
        var catalog = ReadCatalog(store, state);
        var missing = cardIds.Where(id => !catalog.Names.ContainsKey(id)).ToArray();
        if (missing.Length == 0)
        {
            return new() { Value = CreateWorkflow(services, request, catalog) };
        }

        AgentRunStoreResult<AgentRevisionWorkflow> MissingEvidence() => new()
        {
            Error = AgentErrorCode.RevisionEvidenceMissing,
            Diagnostic = $"The added card has no resolved evidence in this run. {missing[0]:D}"
        };

        var permissions = state.RunSpec.Authorization.Providers;
        bool AllowsScryfallData(AgentProviderData data) =>
            AgentRunAuthorization.AllowsProviderData(permissions, AgentProvider.Scryfall, data);

        if (!AllowsScryfallData(AgentProviderData.CardId) || !AllowsScryfallData(AgentProviderData.CardName))
        {
            return new()
            {
                Error = AgentErrorCode.UnsupportedProvider,
                Diagnostic = "Scryfall preview card resolution requires sealed CardId and CardName authorization."
            };
        }

        if (missing.Length > AgentCostTable.MaxScryfallCollectionIds)
        {
            return MissingEvidence();
        }

        var budget = new AgentObservationRequestBudget();
        AgentRunCardCatalog extension;
        try
        {
            using var resolverServices = BuildCardResolutionServices(state.RunSpec, budget);
            var (resolvedCatalog, verifiedCards) = await AgentValidationComposition.ResolveCardCatalogAsync(
                resolverServices, missing, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();

            if (budget.Exceeded || budget.BlockedRequest || resolvedCatalog.Cards.Count != missing.Length)
            {
                return MissingEvidence();
            }

            var roleInput = new AgentCommandRunSpec
            {
                SchemaVersion = state.RunSpec.SchemaVersion,
                Mode = state.RunSpec.Mode,
                Commanders = state.RunSpec.Commanders,
                InitialDeck = [],
                KnowledgeSource = AgentProvider.Local,
                CanonicalCards = new Dictionary<Guid, AgentCommandRunSpec.CardIdentity>()
            };
            var (roles, _) = await new AgentCatalogRoleAssigner(
                apiEnvironment: null, apiRoleServices: null, state.RunSpec.ToolSettings.FeatureFlags, clock).AssignAsync(
                resolverServices, resolvedCatalog, verifiedCards, roleInput, PrivateDataDir()!, cancellationToken);
            extension = roles is null ? resolvedCatalog : resolvedCatalog with
            {
                Cards = resolvedCatalog.Cards.ToDictionary(entry => entry.Key,
                    entry => entry.Value with { Roles = roles[entry.Key] })
            };
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or InvalidOperationException or JsonException
            || exception is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return MissingEvidence();
        }

        cancellationToken.ThrowIfCancellationRequested();

        var saved = store.AppendCatalogExtension(request.RunId!, state.CurrentRevisionId,
            JsonSerializer.SerializeToElement(extension, AgentCommandJson.Stored));
        if (saved.Error is { } error)
        {
            return new() { Error = error, Diagnostic = saved.Diagnostic };
        }

        request.State = saved.Value!;
        return new() { Value = CreateWorkflow(services, request) };
    }

    private ServiceProvider BuildCardResolutionServices(AgentRunSpec spec, AgentObservationRequestBudget? requestBudget)
    {
        var dataDir = PrivateDataDir() ?? throw new AgentCommandException("The private run root is unavailable.",
            AgentErrorCode.RunRootRejected);
        return cardResolutionServices?.Invoke(requestBudget)
            ?? AgentToolHost.Build(new AgentToolHostOptions(AgentKnowledgeSource.Local, dataDir, AppContext.BaseDirectory, null),
                requestBudget, sealedFlags: spec.ToolSettings.FeatureFlags, needsLocalKnowledge: false);
    }

    internal object Apply(Request request, string previewId, string? expectedPreviewHash = null)
    {
        if (request.State!.RunSpec.Mode == AgentMode.Analyze)
        {
            throw new AgentCommandException("Apply is unavailable in analyze runs.", AgentErrorCode.AnalyzeOperationUnavailable);
        }

        SetPreviewId(request, previewId);
        CheckBudget(request.State!, AgentRunBudgetGate.Apply);
        using var services = BuildServices();
        var state = AgentCommandException.Require(CreateWorkflow(services, request).Apply(request.RunId!, previewId, expectedPreviewHash));
        request.State = state;
        request.RevisionId = state.CurrentRevisionId;
        return new { Applied = true };
    }

    internal object Reject(Request request, string previewId, string rationale, string? expectedPreviewHash = null)
    {
        SetPreviewId(request, previewId);
        if (string.IsNullOrWhiteSpace(rationale) || rationale.Length > MaximumRationaleLength)
        {
            throw new AgentCommandException("Reject rationale must be between 1 and 2048 characters.");
        }

        using var services = BuildServices();
        var state = AgentCommandException.Require(CreateWorkflow(services, request).Reject(request.RunId!, previewId, rationale, expectedPreviewHash));
        request.State = state;
        request.RevisionId = state.Decisions.LastOrDefault(decision => decision.Operation == AgentOperation.Reject)?.RevisionId;
        return new { Untrusted = new { Rationale = rationale } };
    }

    internal object Rollback(Request request, Guid expected, Guid target, string? path)
    {
        request.BaseRevisionId = expected;
        request.RevisionId = target;
        var authorization = ReadRollbackAuthorization(request.State!.RunId, target, path);
        if (authorization is null)
        {
            CheckBudget(request.State);
        }

        using var services = BuildServices();
        var result = AgentCommandException.Require(CreateWorkflow(services, request).Rollback(request.RunId!, expected, target, authorization));
        return new { result.Evaluation };
    }

    internal object Finish(Request request)
    {
        using var services = BuildServices();
        var store = services.GetRequiredService<AgentRunStore>();
        var catalog = ReadCatalog(store, request.State!);
        var workflow = CreateWorkflow(services, request, catalog);
        var finished = workflow.Finish(request.RunId!);
        if (request.State!.RunSpec.Mode == AgentMode.Build && finished.Error is not null)
        {
            request.FailureData = AgentCommandReport.IncompleteBuild(workflow, request.RunId!);
        }
        var finalization = AgentCommandException.Require(finished);
        request.RevisionId = finalization.SelectedRevisionId;
        request.State = AgentCommandException.Require(store.Open(request.RunId!));
        return AgentCommandReport.Finish(store, request.State, finalization, catalog, clock.GetUtcNow(), workflow);
    }

    internal async Task<object?> ObserveAsync(Request request, string tool, Guid revisionId, string? role, CancellationToken cancellationToken, string? against = null, string? inputName = null)
    {
        bool swapTest = tool == AgentObservationSession.SwapTest;
        if (swapTest && inputName is null)
            throw new AgentCommandException("swap-test requires --input with a variants file.", AgentErrorCode.InvalidRunInput);
        if (!swapTest && inputName is not null)
            throw new AgentCommandException("--input is supported only for swap-test.", AgentErrorCode.InvalidRunInput);

        request.RevisionId = revisionId;
        if (tool is not (AgentObservationSession.CommanderCategories or AgentObservationSession.Discover
            or AgentObservationSession.Candidates or "spellbook" or AgentObservationSession.Goldfish)
            && !AgentObservationSession.IsDeckTool(tool))
        {
            throw new AgentCommandException("The observation tool is not supported.", AgentErrorCode.ObservationUnsupported);
        }

        var state = request.State!;
        if (state.RunSpec.Mode == AgentMode.Analyze
            && revisionId != state.InitialRevisionId && !state.AnalyzeVersions.ContainsKey(revisionId))
        {
            throw new AgentCommandException("The analyze version is not indexed.", AgentErrorCode.RevisionNotFound);
        }

        if (tool != AgentObservationSession.Discover && role is not null)
        {
            throw new AgentCommandException("--role is supported only for discover.",
                tool == AgentObservationSession.Goldfish ? AgentErrorCode.InvalidRunInput : null);
        }

        Guid? againstId = null;
        if (tool is "compare" or "diff")
        {
            if (!Guid.TryParseExact(against, "D", out var parsedAgainst) || parsedAgainst == Guid.Empty)
            {
                throw new AgentCommandException("Use --against with a nonempty stored revision ID.");
            }

            againstId = parsedAgainst;
        }
        else if (against is not null)
        {
            throw new AgentCommandException("--against is supported only for compare and diff.",
                tool == AgentObservationSession.Goldfish ? AgentErrorCode.InvalidRunInput : null);
        }

        AgentGoldfishSettings? goldfishSettings = null;
        if (tool == AgentObservationSession.Goldfish
            && !AgentGoldfishSettingsValidator.TryValidate(state.RunSpec.ToolSettings,
                state.RunSpec.Constraints.RequiredPackages, out goldfishSettings, out var rejection))
        {
            throw new AgentCommandException($"Invalid sealed goldfish setting '{rejection.ParameterName}' ({rejection.Reason}).",
                AgentErrorCode.InvalidRunInput);
        }

        CheckBudget(state);
        if (tool == AgentObservationSession.Candidates && state.RunSpec.Pool.Mode == AgentPoolMode.OriginalOnly)
        {
            throw new AgentCommandException("Candidates are unsupported for original-pool-only runs.",
                AgentErrorCode.UnsupportedPool);
        }

        if (tool == AgentObservationSession.Discover)
        {
            if (state.RunSpec.Mode == AgentMode.Trim && state.RunSpec.Pool.Mode == AgentPoolMode.OriginalOnly)
            {
                throw new AgentCommandException("Discovery is unsupported for original-pool-only trim runs.",
                    AgentErrorCode.UnsupportedPool);
            }

            if (role is null || !CutLabRoleKeys.Scorable.Contains(role, StringComparer.Ordinal))
            {
                throw new AgentCommandException("Use --role with a scorable Cut Lab role key.",
                    AgentErrorCode.InvalidRunInput);
            }
        }

        if (state.RunSpec.Mode != AgentMode.Analyze && revisionId != state.CurrentRevisionId)
        {
            throw new AgentCommandException("The observation requires the current stored revision.", AgentErrorCode.StaleRevision);
        }

        AgentSwapTestInput? swapInput = null;
        if (swapTest)
        {
            AgentSwapTestPreflight.CheckRun(state);
            const string inputKind = "swap test";
            swapInput = AgentCommandJson.Parse<AgentSwapTestInput>(
                AgentCommandJson.ReadPreviewFile(_inputDir, inputName!, inputKind), inputKind);
        }

        using var services = BuildServices();
        var store = services.GetRequiredService<AgentRunStore>();
        var revision = AgentCommandException.Require(store.ReadRevision(request.RunId!, revisionId));
        var catalog = ReadCatalog(store, state);
        if (revision.Entries.Any(card => !catalog.Names.ContainsKey(card.CardId)))
        {
            throw new AgentCommandException("The stored deck has unresolved card names.", AgentErrorCode.InvalidRunInput);
        }

        if (goldfishSettings is not null && state.RunSpec.Mode == AgentMode.Analyze)
        {
            AgentCommandException.Require(CreateWorkflow(services, request, catalog)
                .CheckAnalyzeGoldfishEligibility(request.RunId!, state, revision));
        }

        var dir = _dataDir!;
        var observation = observationFactory?.Invoke(store, request.RunId!, dir).ForRevision(revisionId)
            ?? AgentValidationComposition.CreateObservationSession(services, request.RunId!, dir, getEnvironment,
                expectedRevisionId: revisionId, sealedFeatureFlags: state.RunSpec.ToolSettings.FeatureFlags);
        var source = KnowledgeSourceFor(state);
        if (swapInput is not null)
        {
            var plan = AgentSwapTestPreflight.Check(swapInput, state, revision, catalog);
            return AgentCommandException.Require(await observation.ObserveSwapTestAsync(
                source, plan, revision, catalog, state.RunSpec.Mode, cancellationToken));
        }

        if (tool == AgentObservationSession.Candidates)
        {
            return AgentCommandException.Require(await observation.ObserveCandidatesAsync(
                source, state.RunSpec, revision, catalog.Names, cancellationToken));
        }

        if (goldfishSettings is not null)
        {
            return AgentCommandException.Require(await observation.ObserveGoldfishAsync(
                source, state, revision, goldfishSettings, cancellationToken));
        }

        var commanderNames = state.RunSpec.Commanders.OrderBy(commander => commander.Slot)
            .Where(commander => revision.Entries.Any(entry => entry.CardId == commander.CardId && entry.Zone == AgentZone.CommandZone))
            .Select(commander => catalog.Names[commander.CardId]).ToArray();

        if (AgentObservationSession.IsDeckTool(tool))
        {
            var comparison = againstId is { } id
                ? AgentCommandException.Require(store.ReadRevision(request.RunId!, id))
                : null;
            if (comparison?.Entries.Any(card => !catalog.Names.ContainsKey(card.CardId)) == true)
            {
                throw new AgentCommandException("The comparison deck has unresolved card names.", AgentErrorCode.InvalidRunInput);
            }

            var deckRulings = tool == "cutlab"
                ? CreateDeckRulings(services, state)
                : null;
            return await observation.ObserveDeckToolAsync(source, tool, state.RunSpec.ToolSettings,
                revision, comparison, catalog, commanderNames.FirstOrDefault(), deckRulings, cancellationToken);
        }

        switch (tool)
        {
            case "spellbook":
                var identities = catalog.IdentitiesFor(revision);
                var entries = catalog.EntriesFor(revision).ToArray();
                var evidence = AgentCommandException.Require(await observation.ObserveSpellbookAsync(source, entries, identities, cancellationToken));
                return ProjectSpellbookEvidenceForOutput(evidence);
            case AgentObservationSession.Discover:
                return AgentCommandException.Require(await observation.ObserveDiscoverAsync(source, new CardDiscoveryRequest
                {
                    CommanderNames = commanderNames,
                    RoleKey = role!,
                    Exclude = revision.Entries.Select(card => catalog.Names[card.CardId]).ToArray()
                }, cancellationToken));
            default:
                if (commanderNames.Length == 0)
                {
                    throw new AgentCommandException("The stored revision has no commander.", AgentErrorCode.InvalidRunInput);
                }

                return AgentCommandException.Require(await observation.ObserveCommanderCategoriesAsync(source, commanderNames[0], cancellationToken));
        }
    }

    private static JsonObject ProjectSpellbookEvidenceForOutput(AgentEvidence<ObservedSpellbook> evidence)
    {
        // Why: The revision hash is stored for provenance. Keep the existing output shape and omit private settings.
        var output = JsonSerializer.SerializeToNode(evidence with { DeckHash = null }, AgentCommandJson.Output)!.AsObject();
        var settings = output["settings"]!.AsObject();
        settings.Remove("parameters");
        settings.Remove("seed");
        if (output["comboInventory"]?["proof"]?["packageResults"] is JsonArray packageResults)
        {
            // Why: Stored evidence retains witnesses for the gate. Stdout carries the package verdicts.
            foreach (var package in packageResults)
            {
                package!.AsObject().Remove("witnesses");
            }
        }

        return output;
    }

    internal object Compare(Request request)
    {
        if (request.State!.RunSpec.Mode != AgentMode.Analyze)
        {
            throw new AgentCommandException("Compare is available only in analyze runs.",
                AgentErrorCode.AnalyzeOperationUnavailable);
        }

        using var services = BuildServices();
        return AgentCommandException.Require(CreateWorkflow(services, request).CompareAnalyzeVersions(request.RunId!));
    }

    internal object ReadStatusData(Request request)
    {
        var state = request.State!;
        using var services = BuildServices();
        var store = services.GetRequiredService<AgentRunStore>();
        var revision = AgentCommandException.Require(store.ReadRevision(request.RunId!, state.CurrentRevisionId));
        var catalog = ReadCatalog(store, state);
        var names = catalog.Names;
        IReadOnlyList<AgentStatusCard> decklist = revision.Entries.Select(card => new AgentStatusCard
        {
            CardId = card.CardId,
            Name = names.GetValueOrDefault(card.CardId),
            Quantity = card.Quantity,
            Zone = card.Zone
        }).OrderBy(card => card.Zone).ThenBy(card => card.Name, StringComparer.Ordinal)
            .ThenBy(card => card.CardId).ToArray();
        var isGoldfishValid = AgentGoldfishSettingsValidator.TryValidate(state.RunSpec.ToolSettings,
            state.RunSpec.Constraints.RequiredPackages, out _, out var goldfishRejection);
        var data = new
        {
            Mode = state.RunSpec.Mode,
            Goals = state.RunSpec.Goals.Select((goal, index) => new { GoalIndex = index, goal.Kind }).ToArray(),
            DecklistRevisionId = revision.RevisionId,
            Decklist = decklist,
            Goldfish = new { IsValid = isGoldfishValid, Rejection = goldfishRejection },
            Proposals = AgentCommandException.Require(store.ReadProposals(state))
                .Select(AgentStatusProposal.FromStored).ToArray()
        };
        return request.IncludeContext ? new
        {
            data.Mode,
            data.Goals,
            data.DecklistRevisionId,
            data.Decklist,
            data.Goldfish,
            data.Proposals,
            Context = AgentRunContextProjector.Project(state, revision, catalog.Cards)
        } : data;
    }

    internal object DescribeStatus(Request request)
    {
        using var services = BuildServices();
        var store = services.GetRequiredService<AgentRunStore>();
        var refreshed = store.Open(request.RunId!);
        var state = refreshed.Value ?? request.State!;
        return AgentCommandReport.Status(store, state, clock.GetUtcNow());
    }

    private ServiceProvider BuildServices()
    {
        var services = AgentValidationComposition.AddRunStore(new ServiceCollection(), getEnvironment: _ => PrivateDataDir());
        services.AddSingleton(clock);
        if (rootProbe is not null)
        {
            services.AddSingleton(rootProbe);
        }

        return services.BuildServiceProvider();
    }

    private string? PrivateDataDir()
    {
        if (string.IsNullOrWhiteSpace(_dataDir))
        {
            return null;
        }

        return AgentRunRootRules.HasGitAncestor(_dataDir) ? null : _dataDir;
    }

    private AgentRevisionWorkflow CreateWorkflow(IServiceProvider services, Request request, AgentCommandCardCatalog? catalog = null)
    {
        var store = services.GetRequiredService<AgentRunStore>();
        catalog ??= ReadCatalog(store, request.State!);
        var deckRulings = CreateDeckRulings(services, request.State!);
        return new AgentRevisionWorkflow(store, new AgentDeckValidator(catalog, catalog,
            () => AgentValidationComposition.ReadGameChangerList(services)), catalog.Names,
            goalEvidenceProducerFactory is null
                ? new AgentCompositeGoalEvidenceProducer(
                    new AgentRoleCountGoalProducer(store, PrivateDataDir()!, catalog.Names, clock,
                        deckRulings: deckRulings),
                    new AgentCastabilityGoalProducer(store, catalog.Names, clock, BuildCardResolutionServices),
                    new AgentBracketGoalProducer(PrivateDataDir()!, catalog.Names, clock))
                : goalEvidenceProducerFactory(deckRulings));
    }

    private static AgentKnowledgeSource KnowledgeSourceFor(AgentRunState state) =>
        state.RunSpec.Authorization.KnowledgeSource == AgentProvider.Local
            ? AgentKnowledgeSource.Local
            : AgentKnowledgeSource.Prod;

    internal static AgentCommandCardCatalog ReadCatalog(AgentRunStore store, AgentRunState state)
    {
        var runId = state.RunId.ToString("D");
        var cards = AgentRunCardCatalog.Merge(state, hash => AgentCommandException.Require(store.ReadBlob(runId, hash)))
            ?? throw new AgentCommandException("The run's card catalog extension is invalid.", AgentErrorCode.StateCorrupt);

        return new AgentCommandCardCatalog(cards);
    }

    private static void ValidateCatalog(AgentCommandRunSpec input)
    {
        if (input.CanonicalCards.Any(pair => pair.Key == Guid.Empty || pair.Value is null
                || string.IsNullOrWhiteSpace(pair.Value.Name) || pair.Value.Name != pair.Value.Name.Trim()
                || pair.Value.Name.Length > 256 || pair.Value.Name.Any(char.IsControl))
            || input.CanonicalCards.Values.Select(card => CardNormalizer.Normalize(card.Name)).Distinct().Count()
                != input.CanonicalCards.Count
            || input.InitialDeck.Any(entry => entry is null || !input.CanonicalCards.ContainsKey(entry.CardId)
                || entry.Quantity <= 0 || !Enum.IsDefined(entry.Zone))
            || input.Commanders.Any(commander => commander is null || !input.CanonicalCards.ContainsKey(commander.CardId)))
        {
            throw new AgentCommandException("Run spec requires unique canonical names for every initial card and commander.");
        }
    }

    private void CheckBudget(AgentRunState state, AgentRunBudgetGate gate = AgentRunBudgetGate.AnyCounter)
    {
        var error = AgentRunBudgetRule.GetBudgetError(state, clock.GetUtcNow(), gate);
        if (error is { } code)
        {
            throw new AgentCommandException(code.ToString(), code);
        }
    }

    private static void SetPreviewId(Request request, string previewId)
    {
        if (previewId.Length != 64 || previewId.Any(character => character is not (>= '0' and <= '9' or >= 'a' and <= 'f')))
        {
            throw new AgentCommandException("Preview ID must be a lowercase SHA-256 hash.");
        }

        request.PreviewId = previewId;
    }

    private static AgentRollbackAuthorization? ReadRollbackAuthorization(Guid runId, Guid target, string? path)
    {
        if (path is null)
        {
            return null;
        }

        RollbackInput authorization;
        try
        {
            authorization = AgentCommandJson.Parse<RollbackInput>(AgentCommandJson.ReadFile(path));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException
            or NotSupportedException or JsonException or AgentCommandException or System.Security.SecurityException)
        {
            throw new AgentCommandException("The rollback authorization file could not be read or parsed.",
                AgentErrorCode.UserAuthorizationRequired);
        }

        if (authorization.RunId != runId || authorization.TargetRevisionId != target)
        {
            throw new AgentCommandException("Rollback authorization must identify this run and the exact target revision.",
                AgentErrorCode.UserAuthorizationRequired);
        }

        return new AgentRollbackAuthorization
        {
            RunId = runId,
            TargetRevisionId = target,
            AuthorizedBy = AgentAuthority.User
        };
    }

    private static bool IsInvalidChange(ChangeCard card) => card is null || card.CardId == Guid.Empty || card.Quantity <= 0;

    private sealed record ChangeInput
    {
        /// <summary>Gets the stored revision on which the proposal is based.</summary>
        public required Guid BaseRevisionId { get; init; }
        /// <summary>Gets the proposed card additions.</summary>
        public required IReadOnlyList<ChangeCard> Adds { get; init; }
        /// <summary>Gets the proposed card removals.</summary>
        public required IReadOnlyList<ChangeCard> Removes { get; init; }
        /// <summary>Gets the proposed change rationale as text.</summary>
        public string? Rationale { get; init; }
        /// <summary>Gets the optional model judgments for sealed strategic goals.</summary>
        public IReadOnlyList<StrategicAssessmentInput?>? StrategicAssessments { get; init; }
    }

    private static AgentCommandException InvalidStrategicAssessment() =>
        new("Strategic assessments require distinct sealed strategic goal indexes, named assessments, and reasons of 1 to 2,048 characters.");

    private sealed record StrategicAssessmentInput
    {
        public required int GoalIndex { get; init; }
        public required StrategicJudgmentInput? Baseline { get; init; }
        public required StrategicJudgmentInput? Candidate { get; init; }

        internal AgentPreviewStrategicAssessment ToAssessment() => new()
        {
            GoalIndex = GoalIndex,
            Baseline = Baseline?.ToJudgment() ?? throw InvalidStrategicAssessment(),
            Candidate = Candidate?.ToJudgment() ?? throw InvalidStrategicAssessment()
        };
    }

    private sealed record StrategicJudgmentInput
    {
        public required string? Assessment { get; init; }
        public required string? Reason { get; init; }

        internal AgentStrategicJudgment ToJudgment() => new()
        {
            Assessment = Assessment switch
            {
                nameof(AgentQualitativeAssessment.Unfavorable) => AgentQualitativeAssessment.Unfavorable,
                nameof(AgentQualitativeAssessment.Neutral) => AgentQualitativeAssessment.Neutral,
                nameof(AgentQualitativeAssessment.Favorable) => AgentQualitativeAssessment.Favorable,
                _ => throw InvalidStrategicAssessment()
            },
            Reason = Reason ?? throw InvalidStrategicAssessment()
        };
    }

    private sealed record ChangeCard
    {
        /// <summary>Gets the canonical ID of the affected card.</summary>
        public required Guid CardId { get; init; }
        /// <summary>Gets the number of copies in the change.</summary>
        public required int Quantity { get; init; }
        /// <summary>Gets the zone affected by the change.</summary>
        public required AgentZone Zone { get; init; }

        internal AgentCardQuantity ToQuantity() => new()
        {
            CardId = CardId,
            Quantity = Quantity,
            Zone = Zone
        };
    }

    private sealed record RollbackInput
    {
        /// <summary>Gets the run authorized for rollback.</summary>
        public required Guid RunId { get; init; }
        /// <summary>Gets the exact ancestor revision authorized for rollback.</summary>
        public required Guid TargetRevisionId { get; init; }
    }
}
