using System.Globalization;
using System.Collections.Concurrent;
using DeckFlow.CLI.AgentTools;
using DeckFlow.CLI.AgentTools.Rulings;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Bracket;
using DeckFlow.Core.Commander;
using DeckFlow.Core.CutLab;
using DeckFlow.Core.Diffing;
using DeckFlow.Core.Integration.Scryfall;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Loading;
using DeckFlow.Core.Manabase;
using DeckFlow.Core.Models;
using DeckFlow.Core.Normalization;
using DeckFlow.Hosting.Http;
using DeckFlow.Web.Models;
using DeckFlow.Web.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using DeckFlow.Core.Analysis.Comparison;
using DeckFlow.Core.Analysis.Packets;

namespace DeckFlow.CLI.Agent;

public sealed partial class AgentObservationSession
{
    internal const string WizardsRulesClient = "agent-wizards-rules";

    internal static void ConfigureDeckToolServices(IServiceCollection services, IReadOnlyDictionary<string, DeckEntry[]> decks,
        Action<string> onSuppressed)
    {
        services.RemoveAll<IDeckEntryLoader>();
        services.AddSingleton<IDeckEntryLoader>(new AgentObservationDeckLoader(decks));


        services.RemoveAll<IEdhrecCommanderThemeService>();
        services.AddSingleton<IEdhrecCommanderThemeService>(new AgentObservationEdhrecTheme(onSuppressed));

        services.RemoveAll<IScryfallTaggerLookupService>();
        services.AddSingleton<IScryfallTaggerLookupService>(new AgentObservationTaggerLookup(onSuppressed));

        services.RemoveAll<IEdhTop16Client>();
        services.AddSingleton<IEdhTop16Client>(new AgentObservationEdhTop16(onSuppressed));

        // Rules downloads contain no deck input and share the observation's request cap.
        services.AddHttpClient(WizardsRulesClient, client =>
        {
            client.DefaultRequestHeaders.UserAgent.ParseAdd("DeckFlow/1.0 (+https://github.com/luntc1972/DeckFlow)");
            client.DefaultRequestHeaders.Accept.ParseAdd("text/plain, text/html, application/xhtml+xml, */*;q=0.8");
        });
        services.RemoveAll<IMechanicLookupService>();
        services.AddSingleton<IMechanicLookupService, AgentObservationMechanicLookup>();
    }

    internal static bool IsDeckTool(string tool) =>
        tool is "cutlab" or "manabase" or "bracket" or "analysis" or "compare" or "diff" or "category-suggest" or SwapTest;

    private static bool UsesDeckToolKnowledge(string tool) => tool is "cutlab" or "manabase" or "category-suggest";

    private static bool AllowsCardNames(AgentRunAuthorization authorization, AgentProvider provider) =>
        AgentRunAuthorization.AllowsProviderData(authorization.Providers, provider, AgentProviderData.CardName);

    private static void ValidateKnownCutLabPool(
        AgentDeckRevision revision, AgentCommandCardCatalog catalog, IReadOnlyList<DeckEntry> entries)
    {
        var commanderNames = new List<string>();
        foreach (var card in revision.Entries.Where(card => card.Zone == AgentZone.CommandZone))
        {
            var typeLine = catalog.GetFacts(card.CardId)?.TypeLine;
            // Why: stored facts join face types, while Cut Lab reads the card-level type line.
            if (string.IsNullOrWhiteSpace(typeLine) || typeLine.Contains(" // ", StringComparison.Ordinal))
            {
                return;
            }

            if (CommanderEligibility.IsEligible(typeLine, oracleText: null))
            {
                commanderNames.Add(catalog.Names[card.CardId]);
            }
        }

        if (commanderNames.Count == 0)
        {
            return;
        }

        // Why: Cut Lab's 151-card exemption applies only to the commander picker, with no eligible flagged commander.
        var counts = CutLabPoolRules.Count(
            entries.Select(entry => (entry.Name, entry.Board, entry.Quantity)), commanderNames);
        if (!CutLabPoolRules.IsWithinBounds(counts.MainboardCount))
        {
            throw new AgentCommandException(
                $"Cut Lab requires {CutLabPoolRules.MinPoolCards} to {CutLabPoolRules.MaxPoolCards} non-commander cards.",
                AgentErrorCode.ObservationUnsupported);
        }
    }

    internal async Task<object> ObserveDeckToolAsync(AgentKnowledgeSource source, string tool, AgentToolSettings settings,
        AgentDeckRevision revision, AgentDeckRevision? comparison, AgentCommandCardCatalog catalog, string? commander,
        AgentRunDeckRulings? deckRulings, CancellationToken cancellationToken)
    {
        var entries = catalog.EntriesFor(revision).ToArray();
        AgentRunDeckRulingsResult? rulings = null;
        if (tool == "cutlab")
        {
            ValidateKnownCutLabPool(revision, catalog, entries);
            rulings = deckRulings?.Read();
            if (rulings is { IsNotNamed: false })
            {
                // Why: A cancellation during the synchronous read must end the observation before charging.
                cancellationToken.ThrowIfCancellationRequested();
            }
        }

        var roleOverrides = rulings?.Rulings is { } savedRulings
            ? CutLabRulingOverrides.ToRoleOverrides(savedRulings)
            : null;
        var current = revision.RevisionId.ToString("D");
        var against = comparison?.RevisionId.ToString("D");
        var decks = new Dictionary<string, DeckEntry[]>
        {
            [current] = entries,
        };
        if (comparison is not null)
        {
            decks[against!] = catalog.EntriesFor(comparison).ToArray();
        }

        var catalogNames = catalog.Names.Values.ToLookup(CardNormalizer.Normalize, StringComparer.Ordinal);
        var categoryLookup = tool == "cutlab" ? CategoryLookupOptions.CutLabMeaningful : null;
        var suppressionReasons = new ConcurrentDictionary<string, byte>(StringComparer.Ordinal);
        var settingsFingerprint = AgentLocalFingerprint.Hash(new
        {
            // Older cached evidence may omit suppression reasons or include unattributed requests.
            ProviderPolicyVersion = 2,
            FeatureFlags = settings.FeatureFlags.OrderBy(flag => flag.Key, StringComparer.Ordinal).ToArray(),
            CutLabCategoryMode = categoryLookup,
            CutLabStructuralMode = tool == "cutlab" ? (int?)CutLabRoleAssigner.ResolveMode(null) : null,
        });
        // Why: Preserve the existing key for unnamed runs and hash the same overrides passed to analysis.
        if (rulings is { IsNotNamed: false })
        {
            settingsFingerprint = AgentLocalFingerprint.Hash(new { settingsFingerprint, RoleOverrides = roleOverrides, rulings.Problem });
        }

        var parameters = new
        {
            Against = comparison?.RevisionId,
            LookupCard = tool == "category-suggest" ? commander : null,
        };
        if (tool == "category-suggest" && commander is null)
        {
            throw new AgentCommandException("The stored revision has no commander.", AgentErrorCode.InvalidRunInput);
        }

        string[] dependencies = tool switch
        {
            "category-suggest" => [KnowledgeDependency(commander!)],
            "cutlab" or "manabase" => decks[current].Select(entry => KnowledgeDependency(entry.Name))
                .Distinct(StringComparer.Ordinal).ToArray(),
            _ => [],
        };

        var bracket = tool is "analysis" or "compare" or "bracket"
            ? CommanderBracketCatalog.FindByNumber(settings.Bracket ?? 3)
                ?? throw new AgentCommandException("The sealed run bracket is unsupported.", AgentErrorCode.InvalidRunInput)
            : null;

        return tool switch
        {
            // Why: the typed analyzer takes the stored entries directly, so no pasted text or page session is built.
            // Why: the agent projects only the portable facts; page card text and combo badge views are never built here.
            "cutlab" => await Run<CutLabAnalysisFacts, ObservedCutLab>(
                async (services, token) => (await services.GetRequiredService<ICutLabAnalysisService>().AnalyzeAsync(
                    entries, new CutLabAnalysisOptions
                    {
                        Bracket = settings.Bracket,
                        PriorState = roleOverrides is { Count: > 0 }
                            ? CutLabRulingOverrides.ToPriorState(roleOverrides)
                            : null,
                    }, token)).Facts,
                result => new ObservedCutLab(result.CardCount, result.BoardCounts.MainboardCount, result.IsLegal,
                    CatalogNames(result.BannedCardsPresent), result.CommanderSelectionRequired, CatalogNames(result.CommanderChoices),
                    result.RoleAssignmentsByCardName
                        .Where(pair => CatalogName(pair.Key) is not null)
                        .Select(pair => new ObservedCutLabRole(
                            RequireCatalogName(pair.Key), pair.Value.Where(CutLabRoleKeys.Scorable.Contains).ToArray())).ToArray(),
                    result.ComboDataAvailable, result.CategoryDataAvailable, result.Findings.Findings.Count,
                    result.CurrentActualLands, result.CurrentTargetLands, ObserveRulings(result)),
                result => !string.IsNullOrWhiteSpace(result.ErrorMessage),
                partialReason: result => result is { HasResult: true, ComboDataAvailable: false }
                    ? "Commander Spellbook combo data was unavailable."
                    : null),
            "bracket" => await Run<BracketClassificationResult, ObservedBracket>(
                // Why: the stored entries go straight to the typed Bracket service, so the revision id is never reloaded.
                (services, token) => services.GetRequiredService<IBracketClassificationService>()
                    .ClassifyLoadedDeckAsync(new DeckSourceLoadResult(entries.ToList(), FallbackNotice: null),
                        bracket!.Number, AgentToolOptions.PlatformKey(null),
                        deckName: null, declaredExtraTurnPlan: false, token),
                result => ObserveBracket(result.Assessment),
                partialReason: result => result.Assessment.Facts.ComboEvidence.Status == CommanderComboEvidenceStatus.Unavailable
                    ? "Commander Spellbook combo data was unavailable."
                    : null),
            "manabase" => await Run<ManabaseRunResult, ObservedManabase>(
                // Why: the stored entries go straight to analysis, and automatic bracket classification
                // evaluates that same loaded payload through typed Bracket intake; DeckSource stays the revision id.
                (services, token) => services.GetRequiredService<IManabaseRunService>().RunLoadedDeckAsync(new ManabaseRunRequest
                {
                    DeckSource = current,
                    Bracket = settings.Bracket,
                }, new DeckSourceLoadResult(entries.ToList(), FallbackNotice: null), null, token),
                result => new ObservedManabase(result.Analysis.Report?.ActualLands, result.Analysis.Report?.TargetLands,
                    result.Analysis.Verdict?.HasIssues, CatalogNames(result.Analysis.Unresolved),
                    result.Analysis.CommanderSelectionRequired, CatalogNames(result.Analysis.CommanderChoices),
                    result.RequestedBracket, result.RequestedBracketSource, result.EffectiveMode)),
            "analysis" => await Run<DeckAnalysisPacketResult, ObservedAnalysis>(
                (services, token) => services.GetRequiredService<IDeckAnalysisPacketService>().BuildAsync(new DeckAnalysisRequest
                {
                    WorkflowStep = 2,
                    DeckInputSource = DeckInputSource.PasteText,
                    DeckText = current,
                    TargetCommanderBracket = bracket!.Value,
                    TargetCommanderBracketTier = bracket!.Number,
                    CommanderRulesetId = AgentToolOptions.Ruleset.RulesetId,
                    SelectedAnalysisQuestions = ["combo-in-deck"],
                }, token),
                result => new ObservedAnalysis(CatalogName(result.ResolvedCommanderName), result.Score?.PowerBand,
                    result.Score?.SpeedBand, result.Score?.ControlBand, result.Score?.ConsistencyBand,
                    result.Score?.BracketNumber, result.Score?.ScoreAlignsBracket, ObserveAnalysisCoverage(result)),
                partialReason: result => ObserveAnalysisCoverage(result).Provisional
                    ? "Analysis score or scoring input coverage is incomplete."
                    : null),
            "compare" => await Run<DeckComparisonResult, ObservedCompare>(
                (services, token) =>
                {
                    var request = new DeckComparisonRequest
                    {
                        DeckAInputSource = DeckInputSource.PasteText,
                        DeckAText = current,
                        DeckBInputSource = DeckInputSource.PasteText,
                        DeckBText = against!,
                        DeckABracket = bracket!.Value,
                        DeckBBracket = bracket!.Value,
                        DeckABracketTier = bracket!.Number,
                        DeckBBracketTier = bracket!.Number,
                        CommanderRulesetId = AgentToolOptions.Ruleset.RulesetId,
                    };
                    request.NormalizeDeckSources();
                    return services.GetRequiredService<IDeckComparisonService>().BuildAsync(request, token);
                },
                result => new ObservedCompare(CatalogName(result.ResolvedDeckACommander), CatalogName(result.ResolvedDeckBCommander),
                    decks[current].Sum(entry => entry.Quantity), decks[against!].Sum(entry => entry.Quantity),
                    ObserveStatistics(result.StatTable))),
            "diff" => await Run<DeckSyncResult, ObservedDiff>(
                (services, token) => services.GetRequiredService<IDeckSyncService>().CompareDecksAsync(new DeckDiffRequest
                {
                    MoxfieldText = current,
                    ArchidektText = against!,
                }, token),
                result => new ObservedDiff(result.Diff.ToAdd.Select(ObserveEntry).ToArray(),
                    result.Diff.CountMismatch.Select(ObserveEntry).ToArray(),
                    result.Diff.OnlyInArchidekt.Select(ObserveEntry).ToArray(),
                    result.Diff.PrintingConflicts.Select(conflict => new ObservedPrintingConflict(
                        RequireCatalogName(conflict.CardName),
                        Untrusted(conflict.MoxfieldVersion.SetCode), Untrusted(conflict.MoxfieldVersion.CollectorNumber),
                        Untrusted(conflict.ArchidektVersion.SetCode), Untrusted(conflict.ArchidektVersion.CollectorNumber),
                        conflict.Resolution)).ToArray()),
                empty: result => result.Diff is
                { ToAdd.Count: 0, CountMismatch.Count: 0, OnlyInArchidekt.Count: 0, PrintingConflicts.Count: 0 }),
            "category-suggest" => await Run<CategorySuggestionResult, ObservedCategorySuggest>(
                (services, token) => services.GetRequiredService<ICategorySuggestionService>().SuggestAsync(new CategorySuggestionRequest
                {
                    CardName = commander!,
                    Mode = CategorySuggestionMode.CachedData,
                }, token),
                result => new ObservedCategorySuggest(commander!,
                    result.ExactCategories.Select(AgentUntrustedText.FromProvider).ToArray(),
                    result.InferredCategories.Select(AgentUntrustedText.FromProvider).ToArray(),
                    result.CategoryDeckCounts.Select(pair => new ObservedCategoryCount(
                        AgentUntrustedText.FromProvider(pair.Key), pair.Value)).ToArray(),
                    result.CardDeckTotals.TotalDeckCount, result.NothingFound),
                empty: result => result.NothingFound),
            _ => throw new AgentCommandException("The observation tool is not supported.", AgentErrorCode.ObservationUnsupported),
        };

        async Task<AgentEvidence<T>> Run<TRaw, T>(
            Func<IServiceProvider, CancellationToken, Task<TRaw>> invoke,
            Func<TRaw, T> project,
            Func<TRaw, bool>? failed = null,
            Func<TRaw, bool>? empty = null,
            Func<TRaw, string?>? partialReason = null)
            where TRaw : class where T : class =>
            AgentCommandException.Require(await ObserveAsync<TRaw, T>(source, tool, parameters, dependencies,
                async (services, token) =>
                {
                    var result = await invoke(services, token);
                    return new AgentToolOutcome(result, null, [], failed?.Invoke(result) == true ? "Observation tool failed." : null);
                },
                result => (empty?.Invoke(result) == true, AgentEvidenceCompleteness.Complete), cancellationToken,
                project: project,
                configureServices: services => ConfigureDeckToolServices(services, decks,
                    reason => suppressionReasons.TryAdd(reason, 0)),
                settingsFingerprint: settingsFingerprint,
                suppressedInput: () => suppressionReasons.IsEmpty
                    ? null
                    : string.Join(" ", suppressionReasons.Keys.Order(StringComparer.Ordinal)),
                partialReason: partialReason,
                requiresRuleset: tool is "analysis" or "compare" or "cutlab" or "manabase" or "bracket"));

        ObservedBracket ObserveBracket(CommanderAssessment assessment)
        {
            var bans = assessment.BanFindings
                .Select(finding => CatalogName(finding.CardName) is { } name
                    ? new ObservedBracketBanFinding(name, finding.Source, finding.Placement)
                    : null)
                .OfType<ObservedBracketBanFinding>().ToArray();
            var reviewCards = CatalogNames(assessment.ReviewExtraTurnCards);
            return new ObservedBracket(assessment.RulesetId, assessment.EffectiveDate, assessment.Floor,
                assessment.IsProvisional, assessment.Facts.ComboEvidence.Status != CommanderComboEvidenceStatus.Unavailable,
                assessment.FloorReasons.Select(ObserveReason).ToArray(), assessment.TargetTier,
                assessment.TargetReasons.Select(ObserveReason).ToArray(), bans, reviewCards,
                assessment.BanFindings.Count - bans.Length, assessment.ReviewExtraTurnCards.Count - reviewCards.Length);
        }

        ObservedBracketReason ObserveReason(CommanderConstraintReason reason)
        {
            var names = CatalogNames(reason.AffectedCards);
            return new ObservedBracketReason(reason.Code, names, reason.Count, reason.Limit, reason.Category,
                reason.AffectedCards.Count - names.Length);
        }

        ObservedCutLabRulings? ObserveRulings(CutLabAnalysisFacts facts)
        {
            if (rulings is null or { IsNotNamed: true })
            {
                return null;
            }

            if (rulings.Rulings is not { } saved)
            {
                return new ObservedCutLabRulings(false, rulings.Message, 0, [], [], 0);
            }

            // Why: Classify with the raw pool and role facts, then expose only catalog names.
            var rows = CutLabRulingsReport.BuildRows(saved, facts);
            var applied = rows.Applied
                .Select(row => CatalogName(row.Card) is { } name
                    ? new ObservedCutLabAppliedRuling(name, row.Add, row.Remove, row.ReportedRoles)
                    : null)
                .OfType<ObservedCutLabAppliedRuling>().ToArray();
            var notApplied = rows.NotApplied
                .Select(row => CatalogName(row.Card) is { } name
                    ? new ObservedCutLabNotAppliedRuling(name, row.Add, row.Remove, row.ReportedRoles,
                        row.Reason, row.Explanation, row.MissingAdds, row.RemainingRemoves)
                    : null)
                .OfType<ObservedCutLabNotAppliedRuling>().ToArray();

            return new ObservedCutLabRulings(true, null, saved.Count, applied, notApplied,
                saved.Count - applied.Length - notApplied.Length);
        }

        string? CatalogName(string? name) =>
            name is null ? null : catalogNames[CardNormalizer.Normalize(name)].FirstOrDefault();

        string[] CatalogNames(IEnumerable<string> names) => names.Select(CatalogName).OfType<string>().ToArray();

        string RequireCatalogName(string name) =>
            CatalogName(name) ?? throw new InvalidDataException("The observation returned an unknown card name.");

        ObservedDeckEntry ObserveEntry(DeckEntry entry) =>
            new(RequireCatalogName(entry.Name), entry.Quantity,
                entry.Board.Equals("commander", StringComparison.OrdinalIgnoreCase) ? "commander" : "mainboard",
                Untrusted(entry.Category));
    }

    private static ObservedAnalysisCoverage ObserveAnalysisCoverage(DeckAnalysisPacketResult result)
    {
        var inputs = result.ScoreInputCoverage;
        var comboData = inputs?.ComboData switch
        {
            AnalysisComboDataCoverage.Complete => "complete",
            AnalysisComboDataCoverage.Incomplete => "incomplete",
            AnalysisComboDataCoverage.Unavailable => "unavailable",
            _ => "unknown",
        };
        var cardResolution = inputs is { ResolvedCardCount: int resolved, RequiredCardCount: int required }
            ? (resolved == required ? "complete" : "incomplete")
            : "unknown";
        var reasons = new List<string>();
        if (comboData != "complete")
            reasons.Add($"combo-data-{comboData}");
        if (cardResolution == "incomplete")
            reasons.Add("cards-unresolved");
        if (cardResolution == "unknown")
            reasons.Add("card-resolution-unknown");
        if (result.Score is null)
            reasons.Add("score-unavailable");

        return new ObservedAnalysisCoverage(comboData, cardResolution,
            inputs?.ResolvedCardCount, inputs?.RequiredCardCount, reasons.Count > 0, reasons);
    }

    private static IReadOnlyList<ObservedCompareStatistic> ObserveStatistics(DeckComparisonStatTable? stats)
    {
        if (stats is null)
        {
            return [];
        }

        var projected = new List<ObservedCompareStatistic>();
        foreach (var row in stats.Rows)
        {
            if (decimal.TryParse(row.DeckAValue, NumberStyles.Number, CultureInfo.InvariantCulture, out var a)
                && decimal.TryParse(row.DeckBValue, NumberStyles.Number, CultureInfo.InvariantCulture, out var b)
                && decimal.TryParse(row.Delta, NumberStyles.Number, CultureInfo.InvariantCulture, out var delta))
            {
                projected.Add(new ObservedCompareStatistic(AgentUntrustedText.FromProvider(row.Label), a, b, delta));
            }
        }

        return projected;
    }

    private static AgentUntrustedText? Untrusted(string? value) =>
        value is null ? null : AgentUntrustedText.FromProvider(value);
}
