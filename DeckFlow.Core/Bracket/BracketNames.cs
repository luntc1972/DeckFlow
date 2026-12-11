using System.Globalization;

namespace DeckFlow.Core.Bracket;

/// <summary>Shared bracket names and labels for Manabase and Cut Lab.</summary>
public static class BracketNames
{
    /// <summary>The five supported bracket values and labels in bracket order.</summary>
    public static IReadOnlyList<(int Value, string Label)> Options { get; } =
        Array.AsReadOnly(Enumerable.Range(1, 5).Select(bracket => (bracket, Label(bracket)!)).ToArray());

    /// <summary>Returns the tier name or an invariant numbered label for an unsupported bracket.</summary>
    public static string Name(int bracket) => bracket switch
    {
        1 => "Exhibition",
        2 => "Core",
        3 => "Upgraded",
        4 => "Optimized",
        5 => "cEDH",
        _ => string.Create(CultureInfo.InvariantCulture, $"B{bracket}"),
    };

    /// <summary>Returns the numbered tier label, or null for an unset or unsupported bracket.</summary>
    public static string? Label(int? bracket) => bracket is >= 1 and <= 5
        ? string.Create(CultureInfo.InvariantCulture, $"B{bracket} {Name(bracket.Value)}")
        : null;
}
