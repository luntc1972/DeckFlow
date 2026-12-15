namespace DeckFlow.Core.Commander;

/// <summary>Evaluates a Commander deck against a single ruleset snapshot.</summary>
public sealed class CommanderEvaluator
{
    private const int MinimumFloor = 2;
    private const int TwoCardComboFloor = 4;

    private readonly CommanderRuleset _ruleset;
    private readonly CommanderBanResolver _banResolver;

    /// <summary>Creates an evaluator for the supplied ruleset.</summary>
    /// <param name="ruleset">The ruleset to apply to card detection, constraints, and bans.</param>
    public CommanderEvaluator(CommanderRuleset ruleset)
    {
        ArgumentNullException.ThrowIfNull(ruleset);
        _ruleset = ruleset;
        _banResolver = new CommanderBanResolver(ruleset.BanRuleset);
    }

    /// <summary>Computes the floor, target reasons, and findings for a Commander deck.</summary>
    /// <param name="cardNames">Names of cards in the deck, including its commanders.</param>
    /// <param name="comboEvidence">The caller's evidence about two-card combos in the deck.</param>
    /// <param name="declaredExtraTurnPlan">Whether the caller declared a multi-extra-turn plan.</param>
    /// <param name="targetTier">The chosen tier number, from 1 through 5, if supplied.</param>
    /// <param name="companionName">The optional companion to check for bans in that placement.</param>
    /// <param name="competitiveIntent">The caller's competitive intent, if supplied.</param>
    /// <returns>The deck assessment against this evaluator's ruleset.</returns>
    public CommanderAssessment Evaluate(
        IReadOnlyList<string> cardNames,
        CommanderComboEvidence comboEvidence,
        bool declaredExtraTurnPlan = false,
        int? targetTier = null,
        string? companionName = null,
        bool? competitiveIntent = null)
    {
        ArgumentNullException.ThrowIfNull(cardNames);

        var cards = cardNames.ToArray();
        var facts = CommanderDeckFacts.Create(cards, _ruleset, comboEvidence, declaredExtraTurnPlan);
        IReadOnlyList<CommanderConstraintReason> targetReasons = [];
        if (targetTier is int number)
        {
            var target = _ruleset.Tiers.FirstOrDefault(tier => tier.Number == number)
                ?? throw new ArgumentOutOfRangeException(nameof(targetTier), number, "Choose a tier from 1 through 5.");
            targetReasons = CommanderConstraintChecks.Check(facts, target);
        }

        IReadOnlyList<CommanderConstraintReason> floorReasons = [];
        foreach (var tier in _ruleset.Tiers)
        {
            if (tier.Number < MinimumFloor)
            {
                continue;
            }

            var reasons = tier.Number == targetTier ? targetReasons : CommanderConstraintChecks.Check(facts, tier);
            if (reasons.Count == 0)
            {
                return new CommanderAssessment(
                    _ruleset.RulesetId,
                    _ruleset.EffectiveDate,
                    tier.Number,
                    facts.ComboEvidence.Status == CommanderComboEvidenceStatus.Unavailable && tier.Number < TwoCardComboFloor,
                    floorReasons,
                    targetTier,
                    targetReasons,
                    FindBans(cards, companionName),
                    facts.ExtraTurnIntent == CommanderExtraTurnIntent.Inferred ? facts.ExtraTurnCards : [],
                    competitiveIntent);
            }

            floorReasons = reasons;
        }

        throw new InvalidOperationException("No Commander tier from 2 through 5 allows this deck under the supplied ruleset.");
    }

    private IReadOnlyList<CommanderBanFinding> FindBans(IReadOnlyList<string> cardNames, string? companionName)
    {
        var findings = new List<CommanderBanFinding>();
        foreach (var cardName in cardNames)
        {
            AddBanFinding(cardName, CommanderCardPlacement.MainDeck);
        }

        if (companionName is not null)
        {
            AddBanFinding(companionName, CommanderCardPlacement.Companion);
        }

        return findings.AsReadOnly();

        void AddBanFinding(string cardName, CommanderCardPlacement placement)
        {
            var result = _banResolver.Resolve(cardName, placement);
            if (result is { Status: CommanderBanStatus.Banned, Source: { } source })
            {
                findings.Add(new CommanderBanFinding(cardName, source));
            }
        }
    }
}
