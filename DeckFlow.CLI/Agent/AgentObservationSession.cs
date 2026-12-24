using Microsoft.Extensions.DependencyInjection;
using System.Text.Json;
using DeckFlow.CLI.AgentTools;
using DeckFlow.CLI.AgentTools.Commands;
using DeckFlow.CLI.AgentTools.Dto;
using DeckFlow.CLI.CategoryKnowledgeApi;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Analysis.Packets;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Models;
using DeckFlow.Core.Normalization;
using Polly.Timeout;
using DeckFlow.Core.Knowledge.Discovery;

namespace DeckFlow.CLI.Agent;

/// <summary>Runs the allowlisted, typed observation operations for one sealed run.</summary>
public sealed partial class AgentObservationSession
{
    internal const string CommanderCategories = "commander-categories";
    internal const string Discover = "discover";
    private const string Spellbook = SpellbookObservationTool.Name;
    private const string KnowledgeUnavailable = "knowledge-unavailable";
    private static readonly TimeSpan RemoteReuseWindow = TimeSpan.FromMinutes(1);

    private readonly AgentRunStore _store;
    private readonly string _runId;
    private Guid? _expectedRevisionId;
    private readonly IReadOnlyDictionary<string, bool>? _sealedFeatureFlags;
    private readonly string _dataDir;
    private readonly string _contentRoot;
    private readonly TimeProvider _clock;
    private readonly Uri? _categoryEndpoint;
    private readonly string? _apiKey;
    private readonly string? _apiKeyError;
    private readonly string _categoryUrl;
    private readonly Func<AgentToolInvocation, Func<IServiceProvider, CancellationToken, Task<AgentToolOutcome>>,
        AgentObservationRequestBudget, CancellationToken, Task<AgentToolEnvelope>> _execute;
    private readonly IAgentObservationSanitizer _sanitizer;
    private readonly Func<HttpMessageHandler>? _transportHandlerFactory;
    private readonly int _maxNestedRequests;
    private readonly Func<string?> _readCommanderRulesetId;

    /// <summary>Creates an adapter for a stored run and resolves the configured host context once.</summary>
    public AgentObservationSession(
        AgentRunStore store, string runId, string dataDir, string? contentRoot = null, TimeProvider? timeProvider = null)
        : this(store, runId, dataDir, contentRoot, timeProvider ?? TimeProvider.System, Environment.GetEnvironmentVariable)
    {
    }

    internal AgentObservationSession(
        AgentRunStore store,
        string runId,
        string dataDir,
        string? contentRoot,
        TimeProvider timeProvider,
        Func<string, string?> getEnvironment,
        Func<AgentToolInvocation, Func<IServiceProvider, CancellationToken, Task<AgentToolOutcome>>,
            AgentObservationRequestBudget, CancellationToken, Task<AgentToolEnvelope>>? execute = null,
        IAgentObservationSanitizer? sanitizer = null,
        Func<HttpMessageHandler>? transportHandlerFactory = null,
        Guid? expectedRevisionId = null,
        IReadOnlyDictionary<string, bool>? sealedFeatureFlags = null,
        int maxNestedRequests = AgentCostTable.MaxNestedRequests,
        Func<string?>? readCommanderRulesetId = null)
    {
        _store = store;
        _runId = runId;
        _expectedRevisionId = expectedRevisionId;
        _sealedFeatureFlags = sealedFeatureFlags;
        _dataDir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dataDir));
        _contentRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(contentRoot ?? AgentToolInvocation.DefaultContentRoot));
        _clock = timeProvider;
        try
        {
            _apiKey = new CategoryKnowledgeApiEnvironment(getEnvironment).GetVariable(CategoryKnowledgeApiClientOptions.KeyEnvVar);
        }
        catch (InvalidOperationException exception)
        {
            _apiKeyError = exception.Message;
        }

        var configuredUrl = getEnvironment(CategoryKnowledgeApiClientOptions.UrlEnvVar)?.Trim();
        var categoryUrl = string.IsNullOrEmpty(configuredUrl) ? CategoryKnowledgeApiClientOptions.DefaultBaseUrl : configuredUrl;
        if (Uri.TryCreate(categoryUrl, UriKind.Absolute, out var endpoint)
            && endpoint.Scheme is "http" or "https"
            && endpoint.UserInfo.Length == 0
            && endpoint.AbsolutePath == "/"
            && endpoint.Query.Length == 0
            && endpoint.Fragment.Length == 0)
        {
            _categoryEndpoint = endpoint;
        }

        _categoryUrl = _categoryEndpoint?.AbsoluteUri ?? "invalid";
        _execute = execute ?? ExecuteAsync;
        _sanitizer = sanitizer ?? new AgentObservationSanitizer();
        _transportHandlerFactory = transportHandlerFactory;
        _maxNestedRequests = maxNestedRequests;
        _readCommanderRulesetId = readCommanderRulesetId ?? (() => AgentToolOptions.Ruleset.RulesetId);
    }

    /// <summary>Observes category rows and harvest coverage for a commander.</summary>
    public Task<AgentRunStoreResult<AgentEvidence<ObservedCommanderCategories>>> ObserveCommanderCategoriesAsync(
        AgentKnowledgeSource source, string commander, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(commander))
        {
            return Task.FromResult(Failure<ObservedCommanderCategories>(AgentErrorCode.InvalidRunInput));
        }

        var name = commander.Trim();
        return ObserveAsync<CommanderCategoriesData, ObservedCommanderCategories>(
            source, CommanderCategories, name, [KnowledgeDependency(name)],
            (services, token) => CommanderCategoriesTool.RunAsync(services, name, token),
            (CommanderCategoriesData data) => (data.Rows.Count == 0, AgentEvidenceCompleteness.Complete),
            cancellationToken);
    }

    /// <summary>Observes card discovery for commander names and structured filters.</summary>
    public Task<AgentRunStoreResult<AgentEvidence<ObservedDiscovery>>> ObserveDiscoverAsync(
        AgentKnowledgeSource source, CardDiscoveryRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.DeckSource is not null)
        {
            return Task.FromResult(Failure<ObservedDiscovery>(AgentErrorCode.ObservationUnsupported));
        }

        if (string.IsNullOrWhiteSpace(request.RoleKey)
            || request.CommanderNames.Any(string.IsNullOrWhiteSpace)
            || (request.MinManaValue is { } min && !double.IsFinite(min))
            || (request.MaxManaValue is { } max && !double.IsFinite(max)))
        {
            return Task.FromResult(Failure<ObservedDiscovery>(AgentErrorCode.InvalidRunInput));
        }

        var normalized = request with
        {
            CommanderNames = request.CommanderNames.Select(name => name.Trim()).ToArray(),
            RoleKey = request.RoleKey.Trim(),
            TypeLine = request.TypeLine?.Trim(),
            OracleText = request.OracleText?.Trim(),
            Exclude = request.Exclude.Select(name => name.Trim()).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray(),
            PlayExperience = request.PlayExperience?.Trim(),
        };
        return ObserveAsync<DiscoverData, ObservedDiscovery>(
            source, Discover, normalized, normalized.CommanderNames.Select(KnowledgeDependency).ToArray(),
            (services, token) => DiscoverTool.RunAsync(services, normalized, token, sessionSearch: true),
            (DiscoverData data) => (data.Candidates.Count == 0,
                data.SearchTruncated ? AgentEvidenceCompleteness.Partial : AgentEvidenceCompleteness.Complete),
            cancellationToken, filterBuildDiscovery: FilterBuildDiscovery);
    }

    private DiscoverData FilterBuildDiscovery(DiscoverData data, AgentRunState state)
    {
        var names = AgentCommandSession.ReadCatalog(_store, state).Names;
        var approvedNames = GetApprovedNames(state.RunSpec.Pool.Entries.Select(entry => entry.CardId), names);
        var candidates = data.Candidates.Where(candidate => approvedNames.Contains(CardNormalizer.Normalize(candidate.Name))).ToArray();
        if (candidates.Length == data.Candidates.Count)
        {
            return data;
        }

        var excludedCounts = new Dictionary<string, int>(data.ExcludedCounts, StringComparer.Ordinal)
        {
            ["outside-approved-pool"] = data.Candidates.Count - candidates.Length,
        };
        return data with { Candidates = candidates, ExcludedCounts = excludedCounts };
    }

    /// <summary>Checks original import names against existing resolution results without contacting a provider.</summary>
    /// <param name="importNames">Names as presented to the resolver, including any punctuation.</param>
    /// <param name="resolvedIdentities">Canonical identities keyed by the original names given to the resolver.</param>
    public AgentImportNameCheck CheckImportNames(
        IReadOnlyList<string> importNames, IReadOnlyDictionary<string, AgentResolvedCardIdentity> resolvedIdentities)
    {
        ArgumentNullException.ThrowIfNull(importNames);
        ArgumentNullException.ThrowIfNull(resolvedIdentities);
        var resolvedNames = resolvedIdentities
            .Where(pair => pair.Value.CardId != Guid.Empty)
            .Select(pair => pair.Key)
            .ToHashSet(StringComparer.Ordinal);

        return importNames.All(name => !string.IsNullOrWhiteSpace(name) && resolvedNames.Contains(name))
            ? new AgentImportNameCheck { Status = AgentEvidenceStatus.Available }
            : new AgentImportNameCheck
            {
                Status = AgentEvidenceStatus.Blocked,
                Error = AgentErrorCode.UnresolvedImportName,
                Diagnostic = "An imported name did not resolve to a canonical Scryfall card.",
            };
    }

    /// <summary>Observes structured Spellbook combo facts for entries with resolved card identities.</summary>
    public Task<AgentRunStoreResult<AgentEvidence<ObservedSpellbook>>> ObserveSpellbookAsync(
        AgentKnowledgeSource source,
        IReadOnlyList<DeckEntry> entries,
        IReadOnlyDictionary<string, AgentResolvedCardIdentity> resolvedIdentities,
        CancellationToken cancellationToken = default) =>
        ObserveSpellbookAsync(source, entries, resolvedIdentities, cancellationToken, preview: null);

    /// <summary>Observes Spellbook for the candidate of a stored preview.</summary>
    internal async Task<(AgentRunStoreResult<AgentEvidence<ObservedSpellbook>> Result, bool Reserved)> ObservePreviewPackageAsync(
        AgentKnowledgeSource source,
        AgentRevisionPreview preview,
        AgentCommandCardCatalog catalog,
        CancellationToken cancellationToken)
    {
        var candidate = preview.Candidate.Revision;
        var identities = candidate.Entries.Select(entry => entry.CardId).Distinct()
            .ToDictionary(id => catalog.Names[id], catalog.Identity, StringComparer.Ordinal);
        var entries = candidate.Entries.Select(card => AgentCommandCardCatalog.ToEntry(card, catalog.Names[card.CardId])).ToArray();
        var reserved = false;
        var result = await ObserveSpellbookAsync(source, entries, identities, cancellationToken, preview, () => reserved = true);
        return (result, reserved);
    }

    private Task<AgentRunStoreResult<AgentEvidence<ObservedSpellbook>>> ObserveSpellbookAsync(
        AgentKnowledgeSource source,
        IReadOnlyList<DeckEntry> entries,
        IReadOnlyDictionary<string, AgentResolvedCardIdentity> resolvedIdentities,
        CancellationToken cancellationToken,
        AgentRevisionPreview? preview,
        Action? onReserved = null)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var deckEntries = entries.ToArray();
        var names = deckEntries.Select(entry => entry.Name).ToArray();
        var check = CheckImportNames(names, resolvedIdentities);
        if (check.Error is { } error)
        {
            return Task.FromResult(Failure<ObservedSpellbook>(error));
        }

        if (!deckEntries.Any(entry => entry.Board.Equals("mainboard", StringComparison.OrdinalIgnoreCase)
            || entry.Board.Equals("commander", StringComparison.OrdinalIgnoreCase)))
        {
            return Task.FromResult(Failure<ObservedSpellbook>(AgentErrorCode.InvalidRunInput));
        }

        var parameters = new
        {
            Entries = deckEntries,
            CardIds = names.Select(name => resolvedIdentities[name].CardId).ToArray(),
        };
        var hasAmbiguousIdentity = names.Distinct(StringComparer.OrdinalIgnoreCase)
            .GroupBy(name => resolvedIdentities[name].CardId)
            .Any(group => group.Skip(1).Any());
        return ObserveAsync<SpellbookObservationData, ObservedSpellbook>(source, Spellbook, parameters, [],
            InvokeSpellbookAsync,
            data => (data.Combos.IncludedCombos.Count == 0 && data.Combos.AlmostIncludedCombos.Count == 0,
                data.Combos.Proof is { } proof
                    ? ClassifySpellbookProof(data.Combos.Truncation, proof)
                    : data.Combos.Truncation switch
                    {
                        { IncludedTruncated: true } or { AlmostTruncated: true } => AgentEvidenceCompleteness.Partial,
                        { IncludedTruncated: false, AlmostTruncated: false } => AgentEvidenceCompleteness.Complete,
                        _ => AgentEvidenceCompleteness.Unknown,
                    }),
            cancellationToken,
            (evidence, spec, revision, proof, packageIds, token) => ProjectSpellbookInventory(
                evidence, spec, revision, deckEntries, resolvedIdentities, proof, packageIds, token),
            getProofTargets: spec => GetSpellbookProofTargets(spec, deckEntries, resolvedIdentities),
            hasAmbiguousSpellbookIdentity: hasAmbiguousIdentity,
            preview: preview, onReserved: onReserved);

        async Task<AgentToolOutcome> InvokeSpellbookAsync(IServiceProvider services, CancellationToken token)
        {
            // Why: Spellbook receives names; the observation already knows which names share a card ID.
            if (hasAmbiguousIdentity
                && services.GetRequiredService<ICommanderSpellbookService>() is CommanderSpellbookService spellbook)
            {
                var combos = await spellbook.FindCombosAsync(deckEntries, token, hasAmbiguousIdentity);
                return combos is null
                    ? new AgentToolOutcome(null, null, [], "Spellbook combo data is unavailable.")
                    : new AgentToolOutcome(new SpellbookObservationData(deckEntries, combos), null, [], null);
            }

            return await SpellbookObservationTool.RunAsync(services, deckEntries, token);
        }
    }

    internal AgentObservationSession ForRevision(Guid revisionId)
    {
        var session = (AgentObservationSession)MemberwiseClone();
        session._expectedRevisionId = revisionId;
        return session;
    }

    private AgentErrorCode? RevisionTargetError(AgentRunState state)
    {
        if (_expectedRevisionId is not { } revisionId)
        {
            return null;
        }

        if (state.RunSpec.Mode == AgentMode.Analyze)
        {
            return revisionId == state.InitialRevisionId || state.AnalyzeVersions.ContainsKey(revisionId)
                ? null
                : AgentErrorCode.RevisionNotFound;
        }

        return revisionId == state.CurrentRevisionId ? null : AgentErrorCode.StaleRevision;
    }

    private async Task<AgentRunStoreResult<AgentEvidence<T>>> ObserveAsync<TRaw, T>(
        AgentKnowledgeSource source,
        string tool,
        object parameters,
        IReadOnlyList<string> knowledgeDependencies,
        Func<IServiceProvider, CancellationToken, Task<AgentToolOutcome>> invoke,
        Func<TRaw, (bool Empty, AgentEvidenceCompleteness Completeness)> classify,
        CancellationToken cancellationToken,
        Func<AgentEvidence<T>, AgentRunSpec, AgentDeckRevision, CommanderSpellbookProof?, IReadOnlyList<string>,
            CancellationToken, AgentComboInventory>? projectInventory = null,
        Func<TRaw, T>? project = null,
        Action<IServiceCollection>? configureServices = null,
        string? settingsFingerprint = null,
        Func<string?>? suppressedInput = null,
        Func<TRaw, string?>? partialReason = null,
        bool requiresRuleset = false,
        Func<TRaw, bool>? canCache = null,
        Func<TRaw, AgentRunState, TRaw>? filterBuildDiscovery = null,
        Func<AgentRunSpec, IReadOnlyList<(string PackageId, IReadOnlyList<string> EntryNames)>?>? getProofTargets = null,
        bool hasAmbiguousSpellbookIdentity = false,
        AgentRevisionPreview? preview = null,
        Action? onReserved = null)
        where TRaw : class where T : class
    {
        if (tool is not (CommanderCategories or Discover or Candidates or Spellbook or Goldfish) && !IsDeckTool(tool))
        {
            return Failure<T>(AgentErrorCode.ObservationUnsupported);
        }

        var opened = _store.Open(_runId);
        if (opened.Value is not { } state)
        {
            return Failure<T>(opened.Error!.Value);
        }

        if (preview is null && RevisionTargetError(state) is { } targetError)
        {
            return Failure<T>(targetError);
        }

        // Why: Even cached evidence can mix tier definitions across rulesets.
        var settings = state.RunSpec.ToolSettings;
        if (requiresRuleset || (tool == Candidates && settings.Bracket.HasValue))
        {
            string? currentRulesetId;
            try
            {
                currentRulesetId = _readCommanderRulesetId();
            }
            catch (Exception)
            {
                currentRulesetId = null;
            }

            var sealedRulesetId = settings.CommanderRulesetId;
            var missingSeal = string.IsNullOrWhiteSpace(sealedRulesetId);
            var unavailable = string.IsNullOrWhiteSpace(currentRulesetId);
            if (missingSeal || unavailable || !string.Equals(sealedRulesetId, currentRulesetId, StringComparison.Ordinal))
            {
                var currentDiagnostic = unavailable
                    ? "Current Commander ruleset: unavailable. The current Commander ruleset could not be read."
                    : $"Current Commander ruleset: {currentRulesetId}.";
                return new AgentRunStoreResult<AgentEvidence<T>>
                {
                    Error = AgentErrorCode.InvalidRunInput,
                    Diagnostic = $"Sealed Commander ruleset: {(missingSeal ? "none" : sealedRulesetId)}. "
                        + $"{currentDiagnostic} The run must be re-initialised."
                };
            }
        }

        if (tool == "analysis" && !settings.IsAnalysisScoreEnabled())
        {
            throw new AgentCommandException(
                $"Analysis requires '{DeckAnalysisPacketService.MultiAxisScoreFlag}' to be true. "
                + "This flag can only be set in the run spec before init.",
                AgentErrorCode.ObservationUnsupported);
        }

        var authorization = state.RunSpec.Authorization;
        var selectedSource = source switch
        {
            AgentKnowledgeSource.Local => AgentProvider.Local,
            AgentKnowledgeSource.Prod => AgentProvider.ProductionCategories,
            _ => (AgentProvider?)null,
        };
        if (selectedSource != authorization.KnowledgeSource)
        {
            return Failure<T>(AgentErrorCode.ObservationSourceMismatch);
        }

        var discovers = tool == Discover;
        var buildDiscovery = discovers && state.RunSpec.Mode == AgentMode.Build;
        var candidates = tool == Candidates;
        var usesEdhrec = candidates && AllowsEdhrec(authorization);
        var usesSpellbook = tool == Spellbook;
        var goldfish = tool == Goldfish;
        var deckTool = goldfish || IsDeckTool(tool);
        var usesKnowledge = !candidates && !usesSpellbook && (!deckTool || UsesDeckToolKnowledge(tool));
        var needsProductionKnowledge = usesKnowledge && source == AgentKnowledgeSource.Prod;
        var allowsProductionKnowledge = deckTool && tool != "category-suggest"
            ? AllowsCardNames(authorization, AgentProvider.ProductionCategories)
            : AllowsCommanderNames(authorization, AgentProvider.ProductionCategories);
        var usesDeckProviders = tool is "cutlab" or "manabase" or "analysis" or "compare" or "bracket";
        if ((needsProductionKnowledge && !allowsProductionKnowledge)
            || (discovers && !AllowsCommanderNames(authorization, AgentProvider.Scryfall))
            || ((usesSpellbook || usesDeckProviders) && !AgentRunAuthorization.AllowsSpellbookObservation(authorization.Providers)))
        {
            return Failure<T>(AgentErrorCode.UnsupportedProvider);
        }

        var context = ((goldfish || candidates) ? state.ObservationSource : null) ?? SourceContext(authorization);
        var endpoint = context.RemoteEndpoint;
        // Why: The preview candidate does not become a stored revision until apply.
        var revisionResult = preview is null
            ? _store.ReadRevision(_runId, _expectedRevisionId ?? state.CurrentRevisionId)
            : new AgentRunStoreResult<AgentDeckRevision> { Value = preview.Candidate.Revision };
        if (revisionResult.Value is not { } revision)
        {
            return Failure<T>(revisionResult.Error!.Value);
        }

        var deadline = authorization.Budget.Deadline;
        if (_clock.GetUtcNow() >= deadline)
        {
            return Failure<T>(AgentErrorCode.DeadlineExpired);
        }

        var parameterHash = AgentLocalFingerprint.Hash(parameters);
        var reserved = preview is null
            ? _store.Reserve(_runId, AgentOperation.Observe, context, revision.RevisionId,
                bindObservationSource: !goldfish && !candidates)
            : _store.ReservePreviewPackageObservation(_runId, preview.Id, revision.RevisionId, revision.DeckHash, context);
        if (reserved.Value is not { } reservation)
        {
            return Failure<T>(reserved.Error!.Value);
        }

        onReserved?.Invoke();
        var remote = discovers || usesSpellbook || usesEdhrec || usesDeckProviders || needsProductionKnowledge;
        var evidence = new AgentEvidence<T>
        {
            SchemaVersion = AgentEvaluationEvidence.ObservationSchemaVersion,
            EvidenceId = reservation.ReservationId,
            Tool = tool,
            Provider = tool switch
            {
                Discover => AgentProvider.Scryfall,
                Spellbook => AgentProvider.Spellbook,
                Candidates when usesEdhrec => AgentProvider.Edhrec,
                _ when !deckTool && needsProductionKnowledge => AgentProvider.ProductionCategories,
                _ => AgentProvider.Local,
            },
            DeckRevisionId = revision.RevisionId,
            DeckHash = usesSpellbook ? revision.DeckHash : null,
            IntentRevisionId = revision.IntentRevisionId,
            ParameterHash = parameterHash,
            SolverVersion = goldfish ? AgentGoldfishSimulator.SimulatorVersion : null,
            // Why: Spellbook package provenance compares against the full sealed settings.
            Settings = usesSpellbook
                ? state.RunSpec.ToolSettings
                : state.RunSpec.ToolSettings with { Parameters = new Dictionary<string, string>() },
            ObservedAt = _clock.GetUtcNow(),
            Fingerprint = new AgentSourceFingerprint
            {
                Source = tool switch
                {
                    Candidates => usesEdhrec ? "edhrec" : "local",
                    _ => source == AgentKnowledgeSource.Prod ? "prod" : "local",
                },
                // Why: Keep Build's pool-filtered evidence separate from unfiltered discovery.
                LocalVersion = buildDiscovery ? "build-approved-pool-discover-v1" : settingsFingerprint,
                RemoteEndpoint = tool switch
                {
                    Discover => "https://api.scryfall.com/",
                    Spellbook => SpellbookObservationTool.Endpoint,
                    Candidates => usesEdhrec ? EdhrecEndpoint : null,
                    _ when needsProductionKnowledge || !deckTool => endpoint,
                    _ when usesDeckProviders => "https://api.scryfall.com/",
                    _ => null,
                },
            },
        };

        var requestBudget = new AgentObservationRequestBudget(
            _transportHandlerFactory,
            deckTool ? AgentCostTable.MaxDeckToolNestedRequests : _maxNestedRequests);
        AgentErrorCode? error = null;
        string? cacheKey = null;
        var affectsKnowledgeSource = false;
        try
        {
            ThrowIfExpired(deadline);
            using var deadlineCancellation = new ObservationDeadline(deadline, _clock);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadlineCancellation.Token);
            var token = linked.Token;
            token.ThrowIfCancellationRequested();
            var usesLocalKnowledge = usesKnowledge && source == AgentKnowledgeSource.Local;
            var localHash = usesLocalKnowledge ? await ReadLocalFingerprintAsync("category-knowledge.db", token) : null;
            var flagsHash = candidates ? null : await ReadLocalFingerprintAsync("feedback.db", token);
            evidence = evidence with { Fingerprint = evidence.Fingerprint with { LocalContentHash = localHash } };
            var key = AgentLocalFingerprint.Hash(new
            {
                evidence.SchemaVersion,
                evidence.Tool,
                evidence.DeckRevisionId,
                evidence.IntentRevisionId,
                evidence.ParameterHash,
                evidence.Settings,
                evidence.Fingerprint,
                ContextHash = candidates ? null : context.ContextHash,
                FlagsHash = flagsHash,
            });

            var targets = getProofTargets?.Invoke(state.RunSpec);
            var proofTargets = targets?.Select(target => target.EntryNames).ToArray();
            var packageIds = targets?.Select(target => target.PackageId).ToArray() ?? [];
            if (proofTargets is not null)
            {
                // Why: Legacy entries and entries for a different proof projection cannot satisfy this request.
                key = AgentLocalFingerprint.Hash(new
                {
                    key,
                    AgentSpellbookProof.CurrentProjectionVersion,
                    Targets = targets!.Select(target => new { target.PackageId, target.EntryNames }).ToArray(),
                });
            }

            // Read again after reserving so a recent completion from another process can be reused.
            var latest = _store.Open(_runId);
            if (latest.Value is not { } current)
            {
                error = latest.Error!.Value;
                evidence = Failed(evidence, AgentEvidenceStatus.Unavailable, "Observation state could not be reopened.");
            }
            // Why: Older Cut Lab observations could cache results with missing combo data as complete (ObservedCutLab test below).
            // Why: A cached Spellbook proof can predate the check for ambiguous deck identities.
            // Why: Package planning already considered stored evidence for this candidate.
            else if (preview is null && current.ObservationCache.TryGetValue(key, out var hash)
                && ReadCached<T>(hash) is { SchemaVersion: AgentEvaluationEvidence.ObservationSchemaVersion } cached
                && cached.Result is not ObservedCutLab { ComboDataAvailable: false }
                && (proofTargets is null || !hasAmbiguousSpellbookIdentity)
                && (proofTargets is null || cached.ComboInventory?.Proof is
                {
                    ProjectionVersion: AgentSpellbookProof.CurrentProjectionVersion, Coverage: AgentSpellbookCoverage.Exact,
                    Scan: AgentSpellbookScan.Complete
                })
                && (!usesSpellbook || cached.DeckHash is null || cached.DeckHash == revision.DeckHash)
                && (tool != "analysis" || cached.Result is ObservedAnalysis { Coverage: not null })
                && (!remote || (_clock.GetUtcNow() >= cached.ObservedAt && _clock.GetUtcNow() - cached.ObservedAt < RemoteReuseWindow)))
            {
                evidence = cached with
                {
                    EvidenceId = reservation.ReservationId,
                    ReusedEvidenceId = cached.EvidenceId,
                    // Why: Older cached Spellbook results did not carry a deck hash.
                    DeckHash = cached.DeckHash ?? evidence.DeckHash,
                    // Why: Older Spellbook evidence could claim completeness without any pre-cap counts.
                    Completeness = cached.Result is ObservedSpellbook { Truncation: null }
                        && cached.Completeness == AgentEvidenceCompleteness.Complete
                        ? AgentEvidenceCompleteness.Unknown
                        : cached.Completeness,
                };
            }
            else
            {
                ThrowIfExpired(deadline);
                token.ThrowIfCancellationRequested();
                // The first category rows request serves as the reachability check.
                var invocationSource = (deckTool || candidates) && !usesKnowledge ? AgentKnowledgeSource.Local : source;
                var invocation = new AgentToolInvocation(tool, invocationSource, _dataDir, _contentRoot, Pretty: false)
                {
                    RequiresKnowledge = false,
                    ConfigureServices = configureServices,
                    SpellbookProofTargets = proofTargets,
                };
                var result = await _execute(invocation, invoke, requestBudget, token);
                ThrowIfExpired(deadline);
                token.ThrowIfCancellationRequested();
                evidence = evidence with { ObservedAt = _clock.GetUtcNow() };

                if (requestBudget.BlockedRequest)
                {
                    error = AgentErrorCode.ObservationFailed;
                    evidence = Failed(evidence, AgentEvidenceStatus.Unavailable, AgentObservationRequestBudget.BlockedRequestReason);
                }
                else if (requestBudget.Exceeded)
                {
                    error = AgentErrorCode.NestedRequestCap;
                    evidence = Failed(evidence, AgentEvidenceStatus.Unavailable, "Provider request cap exceeded.");
                }
                else if (!result.Ok || result.Data is not TRaw payload)
                {
                    affectsKnowledgeSource = result.Error?.Code == KnowledgeUnavailable;
                    const string redirectPrefix = nameof(CategoryKnowledgeUnavailableReason.Redirected) + ": ";
                    var message = result.Error?.Message;
                    var redirectGuidance = affectsKnowledgeSource && message?.StartsWith(redirectPrefix, StringComparison.Ordinal) == true
                        ? message[redirectPrefix.Length..] : null;
                    var reasonName = redirectGuidance is null ? message : nameof(CategoryKnowledgeUnavailableReason.Redirected);
                    var reason = affectsKnowledgeSource && Enum.TryParse<CategoryKnowledgeUnavailableReason>(reasonName, out var knownReason)
                        && Enum.IsDefined(knownReason) ? knownReason : (CategoryKnowledgeUnavailableReason?)null;
                    error = result.Error?.Code == "provider-timeout"
                        || reason is CategoryKnowledgeUnavailableReason.Timeout or CategoryKnowledgeUnavailableReason.CallerTimeout
                        ? AgentErrorCode.ObservationTimedOut : AgentErrorCode.ObservationFailed;
                    var diagnostic = affectsKnowledgeSource
                        ? $"Category knowledge unavailable ({KnowledgeUnavailable}{(reason is null ? string.Empty : $": {reason}")})."
                        : error == AgentErrorCode.ObservationTimedOut ? "Provider timed out." : "Observation tool failed.";
                    if (redirectGuidance is not null)
                    {
                        diagnostic += $" {redirectGuidance}";
                    }

                    if (affectsKnowledgeSource && invocationSource == AgentKnowledgeSource.Prod && _apiKeyError is not null)
                    {
                        diagnostic += $" {_apiKeyError}.";
                    }

                    evidence = Failed(evidence, AgentEvidenceStatus.Unavailable, diagnostic);
                }
                else
                {
                    // Why: Empty Build evidence describes the approved pool, while truncation describes the search.
                    if (buildDiscovery && filterBuildDiscovery is not null)
                    {
                        payload = filterBuildDiscovery(payload, state);
                    }

                    var (empty, completeness) = classify(payload);
                    var warnings = deckTool ? Array.Empty<string>() : result.Warnings.Select(CleanWarning).Take(8).ToArray();
                    var commanderRowsTruncated = result.Warnings.Any(
                        warning => warning.StartsWith("commander rows truncated", StringComparison.Ordinal));
                    if (commanderRowsTruncated)
                    {
                        completeness = AgentEvidenceCompleteness.Partial;
                    }

                    var proofData = proofTargets is not null && payload is SpellbookObservationData { Combos.Proof: not null } spellbook
                        ? spellbook.Combos : null;
                    var truncated = proofData is null
                        ? completeness == AgentEvidenceCompleteness.Partial
                        : proofData.Truncation is { IncludedTruncated: true } or { AlmostTruncated: true };
                    var suppression = suppressedInput?.Invoke();
                    var missingData = proofData is not null && completeness == AgentEvidenceCompleteness.Partial
                        ? DescribePartialSpellbookResponse(proofData)
                        : partialReason?.Invoke(payload);
                    var diagnostic = truncated ? "Provider evidence was truncated." : missingData ?? suppression;
                    if (missingData is not null && (suppression is not null || (proofData is not null && truncated)))
                    {
                        var combined = suppression is null ? missingData : $"{missingData} {suppression}";
                        diagnostic = truncated ? $"{diagnostic} {combined}" : combined;
                    }
                    if (missingData is not null)
                    {
                        completeness = AgentEvidenceCompleteness.Partial;
                        if (proofData is null)
                        {
                            warnings = [.. warnings, missingData];
                        }
                    }

                    if (suppression is not null)
                    {
                        completeness = AgentEvidenceCompleteness.Partial;
                        if (proofData is null)
                        {
                            warnings = [.. warnings, suppression];
                        }
                    }

                    var safePayload = project is null
                        ? SanitizeExistingResult<TRaw, T>(tool, payload, usesSpellbook)
                        : RedactResult(project(payload));
                    var fingerprint = evidence.Fingerprint;
                    if (payload is AgentGoldfishResult goldfishResult)
                    {
                        fingerprint = fingerprint with { LocalVersion = goldfishResult.InputFingerprint };
                    }

                    evidence = evidence with
                    {
                        Status = completeness == AgentEvidenceCompleteness.Partial ? AgentEvidenceStatus.Partial
                            : empty ? AgentEvidenceStatus.NoData : AgentEvidenceStatus.Available,
                        Completeness = completeness,
                        Freshness = AgentEvidenceFreshness.Fresh,
                        Result = safePayload,
                        Settings = evidence.Settings with
                        {
                            FeatureFlags = deckTool || candidates ? evidence.Settings.FeatureFlags
                                : result.FeatureFlagSnapshot ?? evidence.Settings.FeatureFlags,
                        },
                        Truncated = truncated,
                        Diagnostic = diagnostic,
                        Warnings = truncated && proofData is null ? [.. warnings, diagnostic!] : warnings,
                        Fingerprint = remote
                            ? fingerprint with { ResponseHash = AgentLocalFingerprint.Hash(safePayload), ResponseObservedAt = evidence.ObservedAt }
                            : fingerprint,
                    };
                    if (proofData is { Proof: { } proof })
                    {
                        var inventory = projectInventory!(evidence, state.RunSpec, revision, proof, packageIds, token);
                        // Why: Projection can add causes to partial and unknown proof evidence.
                        if (inventory.Proof is { } projectedProof
                            && (evidence.Completeness is AgentEvidenceCompleteness.Partial or AgentEvidenceCompleteness.Unknown
                                || (evidence.Completeness == AgentEvidenceCompleteness.Complete
                                    && (projectedProof.Scan == AgentSpellbookScan.Incomplete
                                        || projectedProof.Coverage != AgentSpellbookCoverage.Exact))))
                        {
                            var reason = string.Join(" ", new[]
                            {
                                truncated ? "Provider evidence was truncated." : null,
                                DescribePartialSpellbookResponse(proofData, projectedProof),
                                suppression,
                            }.OfType<string>());
                            if (reason.Length > 0)
                            {
                                // Why: A diagnostic cannot make a missing included bucket assessable.
                                var completenessUnknown = evidence.Completeness == AgentEvidenceCompleteness.Unknown;
                                evidence = evidence with
                                {
                                    Status = completenessUnknown ? evidence.Status : AgentEvidenceStatus.Partial,
                                    Completeness = completenessUnknown ? evidence.Completeness : AgentEvidenceCompleteness.Partial,
                                    Diagnostic = reason,
                                    Warnings = [.. evidence.Warnings, reason],
                                };
                                if (!completenessUnknown)
                                {
                                    // Why: Inventory must assess absence using the downgraded evidence.
                                    inventory = projectInventory!(evidence, state.RunSpec, revision, proof, packageIds, token);
                                }
                            }
                        }

                        evidence = evidence with { ComboInventory = inventory };
                    }

                    var finalLocalHash = usesLocalKnowledge
                        ? await ReadLocalFingerprintAsync("category-knowledge.db", token) : null;
                    var finalFlagsHash = candidates ? null : await ReadLocalFingerprintAsync("feedback.db", token);
                    if (localHash != finalLocalHash)
                    {
                        evidence = evidence with
                        {
                            Status = AgentEvidenceStatus.Stale,
                            Freshness = AgentEvidenceFreshness.Stale,
                            Diagnostic = "Local source changed during the observation.",
                            Warnings = [.. evidence.Warnings, "Local source changed during the observation."],
                        };
                    }
                    // Goldfish resolves current card facts on every call, reusing only the card-facts cache.
                    else if (!goldfish && flagsHash == finalFlagsHash && (canCache?.Invoke(payload) ?? true)
                        && (proofTargets is not null
                            ? evidence.ComboInventory?.Proof is { Coverage: AgentSpellbookCoverage.Exact, Scan: AgentSpellbookScan.Complete }
                            : evidence.CanAssessRequiredGoal() || (usesSpellbook && !commanderRowsTruncated)))
                    {
                        // Why: A capped Spellbook result still records the combos the provider returned.
                        cacheKey = key;
                    }
                }
            }

            // Why: Only a fresh raw answer can be projected in proof mode. Reused proofs are already bound.
            if (projectInventory is not null && (proofTargets is null || evidence.ComboInventory is null))
            {
                evidence = evidence with { ComboInventory = projectInventory(evidence, state.RunSpec, revision, null, [], token) };
            }

            ThrowIfExpired(deadline);
            token.ThrowIfCancellationRequested();
        }
        catch (Exception exception)
        {
            cacheKey = null;
            (error, var status, var reason) = ClassifyFailure(exception, deadline, cancellationToken,
                requestBudget.Exceeded, requestBudget.BlockedRequest);
            evidence = Failed(evidence with { EvidenceId = reservation.ReservationId, ObservedAt = _clock.GetUtcNow() }, status, reason);
            if (projectInventory is not null)
            {
                evidence = evidence with { ComboInventory = projectInventory(evidence, state.RunSpec, revision, null, [], CancellationToken.None) };
            }
        }

        if ((deckTool || candidates) && evidence.ReusedEvidenceId is null)
        {
            var contacts = requestBudget.ProviderEndpoints.OrderBy(contact => contact.Key).ToArray();
            var primary = contacts.FirstOrDefault();
            var warnings = evidence.Warnings;
            if (contacts.Length > 1)
            {
                warnings = [.. warnings, $"Contacted providers include {string.Join(", ", contacts.Select(contact => contact.Key))}."];
            }

            var auxiliaryHosts = requestBudget.AuxiliaryHosts.Order(StringComparer.Ordinal).ToArray();
            if (deckTool && auxiliaryHosts.Length > 0)
            {
                warnings = [.. warnings, $"Static data hosts contacted include {string.Join(", ", auxiliaryHosts)}."];
            }

            evidence = evidence with { Warnings = warnings };
            // Why: EDHREC remains the primary source for candidate evidence.
            if (deckTool)
            {
                evidence = evidence with
                {
                    Provider = primary.Key,
                    Fingerprint = evidence.Fingerprint with { RemoteEndpoint = primary.Value },
                };
            }
        }

        // Why: Incomplete Spellbook proofs can carry a health reason while completeness stays unknown.
        var incident = evidence.Status is AgentEvidenceStatus.Unavailable or AgentEvidenceStatus.Partial
            or AgentEvidenceStatus.BudgetExpired or AgentEvidenceStatus.Stale
            || (usesSpellbook && evidence is
            { Completeness: AgentEvidenceCompleteness.Unknown, Diagnostic: not null, ComboInventory.Proof.Scan: AgentSpellbookScan.Incomplete })
            ? new AgentObservationHealth
            {
                Source = context.Source,
                Tool = tool,
                ParameterHash = parameterHash,
                KnowledgeDependencies = affectsKnowledgeSource || evidence.Status == AgentEvidenceStatus.Partial
                    && evidence.Warnings.Any(warning => warning.StartsWith("commander rows truncated", StringComparison.Ordinal))
                    ? knowledgeDependencies : [],
                AffectsKnowledgeSource = affectsKnowledgeSource,
                ObservedAt = evidence.ObservedAt,
                Status = evidence.Status,
                Reason = evidence.Diagnostic!,
            }
            : null;
        var history = _store.Open(_runId).Value?.ObservationHealth ?? [];
        var historyWarnings = history
            .Where(entry => (!candidates && entry.AffectsKnowledgeSource)
                || (entry.Tool == tool && entry.ParameterHash == parameterHash)
                || entry.KnowledgeDependencies.Intersect(knowledgeDependencies, StringComparer.Ordinal).Any())
            .Select(entry => entry.Reason)
            .Where(reason => !string.IsNullOrWhiteSpace(reason))
            .Distinct(StringComparer.Ordinal);
        evidence = evidence with
        {
            Warnings = evidence.Warnings
                .Concat(historyWarnings)
                .Concat(evidence.ReusedEvidenceId is not null && remote ? ["Reused remote evidence from the current comparison window."] : Array.Empty<string>())
                .Distinct(StringComparer.Ordinal).ToArray(),
        };
        var completed = _store.Complete(_runId, reservation.ReservationId,
            error is null ? AgentReservationStatus.Succeeded : AgentReservationStatus.Failed, evidence, incident, cacheKey);
        return completed.Error is { } storageError
            ? Failure<T>(storageError)
            : new AgentRunStoreResult<AgentEvidence<T>> { Value = evidence, Error = error, Diagnostic = error is null ? null : evidence.Diagnostic };
    }

    private async Task<AgentToolEnvelope> ExecuteAsync(
        AgentToolInvocation invocation,
        Func<IServiceProvider, CancellationToken, Task<AgentToolOutcome>> invoke,
        AgentObservationRequestBudget budget,
        CancellationToken cancellationToken)
    {
        var runner = new AgentToolRunner(
            options => AgentToolHost.Build(options, budget, _sealedFeatureFlags, needsLocalKnowledge: invocation.Tool != Candidates
                && (_sealedFeatureFlags is null || (invocation.Tool != Spellbook && invocation.Tool != Goldfish
                    && (!IsDeckTool(invocation.Tool) || UsesDeckToolKnowledge(invocation.Tool)))),
                configureServices: invocation.ConfigureServices, proofTargets: invocation.SpellbookProofTargets),
            _sealedFeatureFlags is null ? CliFeatureFlagServices.InitializeFeatureFlagsAsync : (_, _) => Task.CompletedTask,
            name => name switch
            {
                CategoryKnowledgeApiClientOptions.KeyEnvVar => _apiKey,
                CategoryKnowledgeApiClientOptions.UrlEnvVar => _categoryUrl,
                _ => null,
            },
            TextWriter.Null, TextWriter.Null);
        return await runner.RunStructuredAsync(invocation, invoke, cancellationToken);
    }

    private AgentEvidence<T>? ReadCached<T>(string hash) => ReadCached<T>(_store, _runId, hash);

    private static AgentEvidence<T>? ReadCached<T>(AgentRunStore store, string runId, string hash)
    {
        var blob = store.ReadBlob(runId, hash);
        if (blob.Error is not null)
        {
            throw new InvalidDataException("Cached observation evidence could not be read.");
        }

        return blob.Value.Deserialize<AgentEvidence<T>>(AgentCommandJson.Stored);
    }

    private T SanitizeExistingResult<TRaw, T>(string tool, TRaw payload, bool usesSpellbook)
        where TRaw : class where T : class
    {
        // Spellbook's inventory-only fields are hidden from general tool JSON until sanitized.
        var sanitized = _sanitizer.Sanitize<object>(tool, usesSpellbook ? payload : RedactResult(payload)) as T
            ?? throw new InvalidOperationException("The observation sanitizer returned an unexpected payload type.");
        return usesSpellbook ? RedactResult(sanitized) : sanitized;
    }

    private T RedactResult<T>(T data) where T : class
    {
        if (string.IsNullOrEmpty(_apiKey))
        {
            return data;
        }

        var writeOptions = new JsonSerializerOptions(AgentCommandJson.Stored);
        AgentToolRunner.AddRedaction(writeOptions, _apiKey);
        return JsonSerializer.SerializeToElement(data, writeOptions).Deserialize<T>(AgentCommandJson.Stored)!;
    }

    private string CleanWarning(string warning)
    {
        var redacted = string.IsNullOrEmpty(_apiKey) ? warning : warning.Replace(_apiKey, "[redacted]", StringComparison.Ordinal);
        return redacted.Length > 256 ? redacted[..256] : redacted;
    }

    private Task<string?> ReadLocalFingerprintAsync(string database, CancellationToken cancellationToken) =>
        AgentLocalFingerprint.ReadAsync(_dataDir, database, cancellationToken);

    private void ThrowIfExpired(DateTimeOffset deadline)
    {
        if (_clock.GetUtcNow() >= deadline)
        {
            throw new OperationCanceledException("Observation deadline elapsed.");
        }
    }

    private (AgentErrorCode Error, AgentEvidenceStatus Status, string Reason) ClassifyFailure(
        Exception exception, DateTimeOffset deadline, CancellationToken caller, bool requestCapExceeded, bool requestBlocked)
    {
        if (_clock.GetUtcNow() >= deadline)
        {
            return (AgentErrorCode.DeadlineExpired, AgentEvidenceStatus.BudgetExpired, "Observation deadline elapsed.");
        }

        if (caller.IsCancellationRequested)
        {
            return (AgentErrorCode.ObservationCancelled, AgentEvidenceStatus.Unavailable, "Observation cancelled by the caller.");
        }

        if (requestBlocked)
        {
            return (AgentErrorCode.ObservationFailed, AgentEvidenceStatus.Unavailable, AgentObservationRequestBudget.BlockedRequestReason);
        }

        if (requestCapExceeded)
        {
            return (AgentErrorCode.NestedRequestCap, AgentEvidenceStatus.Unavailable, "Provider request cap exceeded.");
        }

        return exception is TimeoutException or TimeoutRejectedException or OperationCanceledException
            ? (AgentErrorCode.ObservationTimedOut, AgentEvidenceStatus.Unavailable, "Provider timed out.")
            : (AgentErrorCode.ObservationFailed, AgentEvidenceStatus.Unavailable, "Observation tool failed.");
    }

    private static bool AllowsCommanderNames(AgentRunAuthorization authorization, AgentProvider provider) =>
        authorization.Providers.Any(permission => permission.Provider == provider
            && (permission.AllowedData.Contains(AgentProviderData.CommanderName) || permission.AllowedData.Contains(AgentProviderData.CardName)));

    private static AgentEvidence<T> Failed<T>(AgentEvidence<T> evidence, AgentEvidenceStatus status, string reason) =>
        evidence with
        {
            Status = status,
            Freshness = AgentEvidenceFreshness.Unknown,
            Completeness = AgentEvidenceCompleteness.Unknown,
            Result = default,
            ReusedEvidenceId = null,
            Truncated = false,
            Diagnostic = reason,
            Warnings = [reason],
        };

    private static AgentRunStoreResult<AgentEvidence<T>> Failure<T>(AgentErrorCode error) => new() { Error = error };

    private static string KnowledgeDependency(string name) => AgentLocalFingerprint.Hash(name.ToUpperInvariant());

    private sealed class ObservationDeadline : IDisposable
    {
        private static readonly TimeSpan MaxTimerInterval = TimeSpan.FromDays(30);
        private readonly CancellationTokenSource _cancel = new();
        private readonly TimeProvider _clock;
        private readonly DateTimeOffset _deadline;
        private readonly ITimer _timer;
        private readonly object _gate = new();
        private bool _disposed;

        internal ObservationDeadline(DateTimeOffset deadline, TimeProvider clock)
        {
            _deadline = deadline;
            _clock = clock;
            lock (_gate)
            {
                _timer = clock.CreateTimer(_ => Tick(), null, NextInterval(), Timeout.InfiniteTimeSpan);
            }
        }

        internal CancellationToken Token => _cancel.Token;

        private TimeSpan NextInterval() =>
            TimeSpan.FromTicks(Math.Clamp((_deadline - _clock.GetUtcNow()).Ticks, 0, MaxTimerInterval.Ticks));

        private void Tick()
        {
            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }

                var interval = NextInterval();
                if (interval == TimeSpan.Zero)
                {
                    _cancel.Cancel();
                }
                else
                {
                    _timer.Change(interval, Timeout.InfiniteTimeSpan);
                }
            }
        }

        public void Dispose()
        {
            lock (_gate)
            {
                _disposed = true;
                _timer.Dispose();
                _cancel.Dispose();
            }
        }
    }
}
