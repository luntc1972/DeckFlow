using DeckFlow.Core.Bracket;
using DeckFlow.Core.Commander;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Loading;
using DeckFlow.Web.Services.PromptBuilders.Bracket;
using Microsoft.Extensions.Logging;

namespace DeckFlow.Web.Services.Bracket;

/// <summary>
/// Composes the Core <see cref="BracketClassificationService"/> from the raw Web adapters: the Spellbook
/// evidence provider and the bracket prompt registry.
/// </summary>
internal static class BracketClassificationComposition
{
    /// <summary>Logger category the classifier has always logged under (its former Web type name).</summary>
    internal const string LoggerCategory = "DeckFlow.Web.Services.Bracket.BracketClassificationService";

    /// <summary>Creates the classifier over the loader, Spellbook service, ruleset and prompt registry.</summary>
    /// <param name="deckEntryLoader">Loads a deck from a URL or pasted text.</param>
    /// <param name="spellbookService">Spellbook service wrapped by the combo evidence adapter.</param>
    /// <param name="rulesetProvider">Supplies the active Commander ruleset.</param>
    /// <param name="registry">Prompt registry that renders the artifact.</param>
    /// <param name="logger">Receives classification diagnostics; omitted means no logging.</param>
    /// <returns>The Core classifier wired to the Web adapters.</returns>
    public static BracketClassificationService Create(
        IDeckEntryLoader deckEntryLoader,
        ICommanderSpellbookService spellbookService,
        ICommanderRulesetProvider rulesetProvider,
        BracketPromptVariantRegistry registry,
        ILogger? logger = null)
    {
        // Why: the old constructor required all four dependencies; keep failing at composition.
        ArgumentNullException.ThrowIfNull(deckEntryLoader);
        ArgumentNullException.ThrowIfNull(spellbookService);
        ArgumentNullException.ThrowIfNull(rulesetProvider);
        ArgumentNullException.ThrowIfNull(registry);
        return new BracketClassificationService(
            deckEntryLoader,
            new BracketSpellbookComboEvidenceProvider(spellbookService),
            rulesetProvider,
            registry,
            logger);
    }
}
