namespace DeckFlow.Core.Goldfish;

/// <summary>Reserves individual Oracle lines implemented by the shared parser.</summary>
internal static class GoldfishRuleOwnership
{
    // Saved readings and local rules both identify abilities by normalized text.
    internal static bool OwnsNativeLine(GoldfishCard card, string normalizedLine) =>
        (card.TapsOpposingCreatures && normalizedLine == GoldfishCardProfiler.TappedEntryLine)
        || (card.TransmuteLineIndex is int index && GoldfishReadingReader.NormalizeLine(card.Lines[index].Text) == normalizedLine);
}
