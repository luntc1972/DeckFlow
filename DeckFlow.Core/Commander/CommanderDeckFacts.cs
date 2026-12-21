using DeckFlow.Core.Bracket;

namespace DeckFlow.Core.Commander;

/// <summary>Card detections and caller-supplied evidence used to assess a Commander deck.</summary>
public sealed class CommanderDeckFacts
{
    private CommanderDeckFacts(
        IReadOnlyList<CommanderGameChanger> gameChangers,
        IReadOnlyList<string> massLandDenialCards,
        IReadOnlyList<string> extraTurnCards,
        CommanderComboEvidence comboEvidence,
        CommanderExtraTurnIntent extraTurnIntent)
    {
        GameChangers = gameChangers;
        MassLandDenialCards = massLandDenialCards;
        ExtraTurnCards = extraTurnCards;
        ComboEvidence = comboEvidence;
        ExtraTurnIntent = extraTurnIntent;
    }

    /// <summary>Gets the detected Game Changers with their ruleset categories.</summary>
    public IReadOnlyList<CommanderGameChanger> GameChangers { get; }

    /// <summary>Counts the detected Permanent Fast Mana Game Changers.</summary>
    public int CountPermanentFastManaGameChangers() =>
        GameChangers.Count(static card => card.Category == CommanderGameChangerCategory.PermanentFastMana);

    /// <summary>Gets the detected mass land denial cards.</summary>
    public IReadOnlyList<string> MassLandDenialCards { get; }

    /// <summary>Gets the detected extra-turn cards.</summary>
    public IReadOnlyList<string> ExtraTurnCards { get; }

    /// <summary>Gets the caller's evidence about two-card combos.</summary>
    public CommanderComboEvidence ComboEvidence { get; }

    /// <summary>Gets the declared or inferred multi-extra-turn intent.</summary>
    public CommanderExtraTurnIntent ExtraTurnIntent { get; }

    /// <summary>Detects the deck's cards using the supplied ruleset and records the caller's evidence.</summary>
    /// <param name="cardNames">Names of cards in the deck.</param>
    /// <param name="ruleset">The ruleset used for card-name lookups.</param>
    /// <param name="comboEvidence">
    /// Evidence built from <c>SpellbookTwoCardCombos.Select</c> output. Use
    /// <see cref="CommanderComboEvidence.Unavailable"/> for a null or unavailable combo result.
    /// </param>
    /// <param name="declaredExtraTurnPlan">Whether the caller declared a multi-extra-turn plan.</param>
    /// <returns>The detected cards and evidence.</returns>
    public static CommanderDeckFacts Create(
        IReadOnlyList<string> cardNames,
        CommanderRuleset ruleset,
        CommanderComboEvidence comboEvidence,
        bool declaredExtraTurnPlan = false)
    {
        ArgumentNullException.ThrowIfNull(cardNames);
        ArgumentNullException.ThrowIfNull(ruleset);
        ArgumentNullException.ThrowIfNull(comboEvidence);

        var gameChangers = new List<CommanderGameChanger>();
        var massLandDenialCards = new List<string>();
        var extraTurnCards = new List<string>();

        var seenNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var cardName in cardNames)
        {
            if (!seenNames.Add(ruleset.NormalizeCardName(cardName)))
            {
                continue;
            }

            if (ruleset.TryGetGameChanger(cardName, out var gameChanger))
            {
                gameChangers.Add(gameChanger);
            }

            if (ruleset.IsMassLandDenial(cardName))
            {
                massLandDenialCards.Add(cardName);
            }

            if (ruleset.IsExtraTurnCard(cardName))
            {
                extraTurnCards.Add(cardName);
            }
        }

        var extraTurnIntent = CommanderExtraTurnIntent.Unknown;
        if (declaredExtraTurnPlan)
        {
            extraTurnIntent = CommanderExtraTurnIntent.Declared;
        }
        else if (extraTurnCards.Count >= 2)
        {
            extraTurnIntent = CommanderExtraTurnIntent.Inferred;
        }

        return new CommanderDeckFacts(
            gameChangers.AsReadOnly(),
            massLandDenialCards.AsReadOnly(),
            extraTurnCards.AsReadOnly(),
            comboEvidence,
            extraTurnIntent);
    }
}
