namespace DeckFlow.Core.Goldfish;

// One byte per game carries each candidate's bit for the accessed original library slots.
/// <summary>Tracks which deck slots become accessible during a game.</summary>
internal readonly record struct GoldfishAccessCapture(ReadOnlyMemory<byte> Slots, Memory<byte> Games)
{
    /// <summary>Shares the slot mapping while restricting access records to the requested range of games.</summary>
    internal GoldfishAccessCapture Slice(int offset, int count) =>
        Slots.IsEmpty ? default : new(Slots, Games.Slice(offset, count));

    /// <summary>Marks the observed slot as accessible for this trial.</summary>
    internal void Record(int game, int id)
    {
        if ((uint)id < (uint)Slots.Length)
        {
            Games.Span[game] |= Slots.Span[id];
        }
    }
}
