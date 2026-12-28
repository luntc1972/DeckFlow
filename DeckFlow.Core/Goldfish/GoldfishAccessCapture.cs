namespace DeckFlow.Core.Goldfish;

// One byte per game carries each candidate's bit for the accessed original library slots.
internal readonly record struct GoldfishAccessCapture(ReadOnlyMemory<byte> Slots, Memory<byte> Games)
{
    internal GoldfishAccessCapture Slice(int offset, int count) =>
        Slots.IsEmpty ? default : new(Slots, Games.Slice(offset, count));

    internal void Record(int game, int id)
    {
        if ((uint)id < (uint)Slots.Length)
        {
            Games.Span[game] |= Slots.Span[id];
        }
    }
}
