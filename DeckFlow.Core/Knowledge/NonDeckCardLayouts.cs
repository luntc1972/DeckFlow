namespace DeckFlow.Core.Knowledge;

internal static class NonDeckCardLayouts
{
    private static readonly HashSet<string> Layouts = new(StringComparer.OrdinalIgnoreCase)
    {
        "token",
        "double_faced_token",
        "emblem",
        "art_series",
    };

    internal static bool Contains(string layout) => Layouts.Contains(layout);

    // Scryfall list generation matches the canonical layout names case-sensitively.
    internal static bool ContainsExact(string? layout) =>
        layout is not null && Layouts.TryGetValue(layout, out var canonicalLayout)
        && string.Equals(layout, canonicalLayout, StringComparison.Ordinal);
}
