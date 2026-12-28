namespace DeckFlow.Core.Goldfish.Swaps;

internal sealed class SwapAccessCatalog
{
    private readonly GoldfishAccessCapture[] _captures;

    private SwapAccessCatalog(GoldfishAccessCapture[] captures) => _captures = captures;

    internal static SwapAccessCatalog? Create(GoldfishDeck current, SwapVariant[] variants, int games)
    {
        if (variants.Length > 8)
        {
            return null;
        }

        byte[]? baseline = null;
        var captures = new GoldfishAccessCapture[variants.Length + 1];
        int cards = current.Commanders.Count + current.Library.Count;
        for (int i = 0; i < variants.Length; i++)
        {
            if (variants[i].AccessSlotsAgainst(current) is not { } slots)
            {
                continue;
            }

            baseline ??= new byte[cards];
            var masks = new byte[cards];
            byte bit = (byte)(1 << i);
            foreach (int slot in slots)
            {
                masks[slot] = bit;
                baseline[slot] |= bit;
            }

            captures[i + 1] = new(masks, new byte[games]);
        }

        if (baseline is null)
        {
            return null;
        }

        captures[0] = new(baseline, new byte[games]);
        return new(captures);
    }

    internal GoldfishAccessCapture Batch(int deck, int offset, int count) => _captures[deck].Slice(offset, count);

    internal Pair? ForVariant(int variant) =>
        _captures[variant + 1].Games.IsEmpty
            ? null
            : new(_captures[0].Games, _captures[variant + 1].Games, 1 << variant);

    internal readonly record struct Pair(ReadOnlyMemory<byte> Before, ReadOnlyMemory<byte> After, int Mask);
}
