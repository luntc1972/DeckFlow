namespace DeckFlow.Core.Goldfish.Swaps;

/// <summary>Display formatting for swap verdicts.</summary>
public static class SwapVerdictExtensions
{
    /// <summary>Gets the display label for the verdict.</summary>
    public static string ToLabel(this SwapVerdict verdict) => verdict switch
    {
        SwapVerdict.Change => "Change",
        SwapVerdict.FasterYourCall => "Faster, your call",
        SwapVerdict.YourCall => "Your call",
        SwapVerdict.NoRealDifference => "No real difference",
        SwapVerdict.Worse => "Worse",
        SwapVerdict.CannotTell => "Can't tell",
        SwapVerdict.NotConfirmed => "Not confirmed",
        _ => throw new ArgumentOutOfRangeException(nameof(verdict)),
    };
}
