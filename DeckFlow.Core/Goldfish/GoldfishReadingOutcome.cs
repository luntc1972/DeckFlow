namespace DeckFlow.Core.Goldfish;

/// <summary>How an assistant interpreted an Oracle line.</summary>
public enum GoldfishReadingOutcome
{
    /// <summary>Replace the line with the supplied effects.</summary>
    Effects,

    /// <summary>Remove the line's effects and count it as read.</summary>
    NoEffectThatMatters,

    /// <summary>Keep the line and its current effects.</summary>
    CannotBeExpressed,

    /// <summary>Replace the line with an approximate effect.</summary>
    Approximate,
}
