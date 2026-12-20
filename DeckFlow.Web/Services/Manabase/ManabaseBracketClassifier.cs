using DeckFlow.Core.Loading;
using DeckFlow.Core.Manabase;
using DeckFlow.Web.Services.Bracket;

namespace DeckFlow.Web.Services.Manabase;

/// <summary>
/// Web adapter for <see cref="IManabaseBracketClassifier"/>: runs the bracket classification pipeline once
/// for the "manabase" platform and returns only the classified floor.
/// </summary>
internal sealed class ManabaseBracketClassifier : IManabaseBracketClassifier
{
    private readonly IBracketClassificationService _bracketClassification;

    /// <summary>Creates the adapter over the Web bracket classification service.</summary>
    public ManabaseBracketClassifier(IBracketClassificationService bracketClassification)
    {
        ArgumentNullException.ThrowIfNull(bracketClassification);
        _bracketClassification = bracketClassification;
    }

    /// <inheritdoc />
    public async Task<int> ClassifyFloorAsync(string deckSource, string? deckName, CancellationToken cancellationToken)
    {
        BracketClassificationResult classification = await _bracketClassification.ClassifyAsync(
            deckSource,
            targetBracketNumber: null,
            platform: "manabase",
            deckName: deckName,
            declaredExtraTurnPlan: false,
            cancellationToken);
        return classification.Assessment.Floor;
    }

    /// <inheritdoc />
    public async Task<int> ClassifyLoadedDeckFloorAsync(
        DeckSourceLoadResult loadedDeck,
        string? deckName,
        CancellationToken cancellationToken = default)
    {
        BracketClassificationResult classification = await _bracketClassification.ClassifyLoadedDeckAsync(
            loadedDeck,
            targetBracketNumber: null,
            platform: "manabase",
            deckName: deckName,
            declaredExtraTurnPlan: false,
            cancellationToken);
        return classification.Assessment.Floor;
    }
}
