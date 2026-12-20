using DeckFlow.Core.Bracket;
using DeckFlow.Core.Loading;

namespace DeckFlow.Core.Manabase;

/// <summary>
/// Core adapter for <see cref="IManabaseBracketClassifier"/>: runs the bracket classification pipeline once
/// for the "manabase" platform and returns only the classified floor.
/// </summary>
public sealed class ManabaseBracketClassifier : IManabaseBracketClassifier
{
    private readonly IBracketClassificationService _bracketClassification;

    /// <summary>Creates the adapter over the bracket classification service.</summary>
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
