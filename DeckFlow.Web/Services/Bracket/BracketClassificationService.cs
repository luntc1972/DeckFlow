using DeckFlow.Core.Commander;
using DeckFlow.Core.Loading;
using DeckFlow.Core.Models;
using DeckFlow.Core.Parsing;
using DeckFlow.Web.Models;
using DeckFlow.Web.Services.PromptBuilders.Bracket;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DeckFlow.Web.Services.Bracket;

/// <summary>
/// Orchestrates the bracket classification pipeline: load a deck from a URL or pasted
/// text, detect two-card combos via Commander Spellbook (null result = unavailable, not
/// zero combos — BRACKET-03), evaluate the deck with the Core <see cref="DeckFlow.Core.Commander.CommanderEvaluator"/>, and build
/// the paste artifact via <see cref="BracketPromptVariantRegistry"/>.
/// </summary>
public sealed class BracketClassificationService : IBracketClassificationService
{
    // Mirrors ManabaseAnalysisService.MaxDeckSourceChars — same abuse-cap rationale.
    private const int MaxDeckSourceChars = 100_000;

    private readonly IDeckEntryLoader _deckEntryLoader;
    private readonly ICommanderSpellbookService _spellbookService;
    private readonly ICommanderRulesetProvider _rulesetProvider;
    private readonly BracketPromptVariantRegistry _registry;
    private readonly ILogger<BracketClassificationService> _logger;

    /// <summary>Creates the classification service.</summary>
    internal BracketClassificationService(
        IDeckEntryLoader deckEntryLoader,
        ICommanderSpellbookService spellbookService,
        ICommanderRulesetProvider rulesetProvider,
        BracketPromptVariantRegistry registry,
        ILogger<BracketClassificationService>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(deckEntryLoader);
        ArgumentNullException.ThrowIfNull(spellbookService);
        ArgumentNullException.ThrowIfNull(rulesetProvider);
        ArgumentNullException.ThrowIfNull(registry);

        _deckEntryLoader = deckEntryLoader;
        _spellbookService = spellbookService;
        _rulesetProvider = rulesetProvider;
        _registry = registry;
        _logger = logger ?? NullLogger<BracketClassificationService>.Instance;
    }

    /// <inheritdoc />
    public async Task<BracketClassificationResult> ClassifyAsync(
        string deckSource,
        int? targetBracketNumber,
        string platform,
        string? deckName,
        bool declaredExtraTurnPlan,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(deckSource))
        {
            throw new InvalidOperationException("Enter a deck URL or paste a deck list.");
        }

        if (deckSource.Length > MaxDeckSourceChars)
        {
            throw new InvalidOperationException("That deck input is too large to classify.");
        }

        DeckSourceLoadResult load;
        try
        {
            load = await _deckEntryLoader
                .LoadFromSourceAsync(deckSource, cancellationToken: cancellationToken)
                .ConfigureAwait(false);
        }
        catch (DeckParseException exception)
        {
            // Surface a parse failure as a user-facing validation error, not a 500.
            throw new InvalidOperationException(exception.Message, exception);
        }

        EnsureNotEmpty(load);

        _logger.LogInformation(
            "BracketClassify: loaded {CardCount} entries from source.", load.Entries.Count);

        return await EvaluateAsync(load, targetBracketNumber, platform, deckName, declaredExtraTurnPlan, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<BracketClassificationResult> ClassifyLoadedDeckAsync(
        DeckSourceLoadResult loadedDeck,
        int? targetBracketNumber,
        string platform,
        string? deckName,
        bool declaredExtraTurnPlan,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(loadedDeck);
        ArgumentNullException.ThrowIfNull(loadedDeck.Entries);

        // Why: a typed caller never reaches the provider path on an already-cancelled token.
        cancellationToken.ThrowIfCancellationRequested();

        EnsureNotEmpty(loadedDeck);

        _logger.LogInformation(
            "BracketClassify: using {CardCount} entries from a loaded deck.", loadedDeck.Entries.Count);

        return await EvaluateAsync(loadedDeck, targetBracketNumber, platform, deckName, declaredExtraTurnPlan, cancellationToken)
            .ConfigureAwait(false);
    }

    private static void EnsureNotEmpty(DeckSourceLoadResult load)
    {
        if (load.Entries.Count == 0)
        {
            throw new InvalidOperationException("That deck looks empty.");
        }
    }

    // Why: the source and typed entry points differ only in how the deck arrives; evaluation is shared
    // so both routes see identical combo evidence, rules, prompt generation and output.
    private async Task<BracketClassificationResult> EvaluateAsync(
        DeckSourceLoadResult load,
        int? targetBracketNumber,
        string platform,
        string? deckName,
        bool declaredExtraTurnPlan,
        CancellationToken cancellationToken)
    {
        // Null means unavailable. Select uses the full set of complete Spellbook pairs.
        CommanderSpellbookResult? comboResult = await _spellbookService
            .FindCombosAsync(load.Entries, cancellationToken)
            .ConfigureAwait(false);

        var comboEvidence = CommanderComboEvidence.FromCombos(SpellbookTwoCardCombos.Select(comboResult));
        var ruleset = _rulesetProvider.Ruleset;
        var assessment = new CommanderEvaluator(ruleset).Evaluate(
            load.Entries.Where(entry => entry.Board is "mainboard" or "commander").Select(entry => entry.Name).ToArray(),
            comboEvidence,
            declaredExtraTurnPlan,
            targetBracketNumber,
            load.DetectedCompanionName);

        _logger.LogInformation(
            "BracketClassify: deck classified as B{BracketNumber}; ComboEvidence={ComboEvidence}; " +
            "TwoCardCombos={TwoCardComboCount}.",
            assessment.Floor,
            comboEvidence.Status,
            comboEvidence.Pairs.Count);

        string artifact = _registry.Build(
            AiPlatform.Normalize(platform),
            assessment,
            deckName,
            ruleset,
            cancellationToken);

        return new BracketClassificationResult(
            assessment,
            ruleset.Tiers,
            artifact,
            targetBracketNumber,
            load.FallbackNotice);
    }
}
