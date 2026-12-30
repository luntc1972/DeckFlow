namespace DeckFlow.Core.Goldfish.Swaps;

/// <summary>A candidate deck for comparison with the current deck.</summary>
/// <param name="Id">Unique identifier for the variant.</param>
/// <param name="Deck">Deck to simulate.</param>
public sealed record SwapVariant(string Id, GoldfishDeck Deck)
{
    /// <summary>Whether the swap removes interaction that its replacements do not cover.</summary>
    public bool LosesInteraction { get; init; }

    private AccessAlignment? Alignment { get; init; }

    /// <summary>Creates a variant from a replacement deck prepared by the caller.</summary>
    internal static SwapVariant ForPreparedReplacement(string id, GoldfishDeck before, GoldfishDeck after,
        IReadOnlyList<(string Outgoing, string Incoming)> replacements)
    {
        var candidate = new SwapVariant(id, after);
        var names = StringComparer.OrdinalIgnoreCase;
        if (replacements.Count == 0 || before.Library.Count != after.Library.Count
            || !before.Commanders.Select(card => card.Name).SequenceEqual(after.Commanders.Select(card => card.Name), names))
        {
            return candidate;
        }

        var unmatched = replacements.ToList();
        var slots = new List<int>(replacements.Count);
        for (int i = 0; i < before.Library.Count; i++)
        {
            string outgoing = before.Library[i].Name;
            string incoming = after.Library[i].Name;
            if (names.Equals(outgoing, incoming))
            {
                continue;
            }

            int replacement = unmatched.FindIndex(pair => names.Equals(pair.Outgoing, outgoing) && names.Equals(pair.Incoming, incoming));
            if (replacement < 0)
            {
                return candidate;
            }

            slots.Add(before.Commanders.Count + i);
            unmatched.RemoveAt(replacement);
        }

        return unmatched.Count == 0 ? candidate with { Alignment = new(before, after, slots.AsReadOnly()) } : candidate;
    }

    /// <summary>Matches monitored slots in the variant to the original deck.</summary>
    internal IReadOnlyList<int>? AccessSlotsAgainst(GoldfishDeck deck) =>
        Alignment is { } alignment && ReferenceEquals(alignment.Before, deck) && ReferenceEquals(alignment.After, Deck)
            ? alignment.Slots
            : null;

    /// <summary>Stores the alignment between outgoing and incoming slots.</summary>
    private sealed record AccessAlignment(GoldfishDeck Before, GoldfishDeck After, IReadOnlyList<int> Slots);
}
