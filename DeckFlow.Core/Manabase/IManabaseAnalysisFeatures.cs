namespace DeckFlow.Core.Manabase;

/// <summary>
/// Reads the manabase analysis feature decisions. Each call is an independent read: implementations
/// must fail safe to off, and callers must not assume a stable value across calls.
/// </summary>
public interface IManabaseAnalysisFeatures
{
    /// <summary>Returns true only when the feature is explicitly enabled.</summary>
    /// <param name="feature">Feature to read.</param>
    /// <returns>True when enabled; false when disabled or unknown.</returns>
    bool IsEnabled(ManabaseAnalysisFeature feature);
}
