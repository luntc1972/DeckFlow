using System.Text.Json.Serialization;

namespace DeckFlow.Core.Goldfish;

/// <summary>A listed combo excluded from the simulation.</summary>
/// <param name="CardNames">The named pieces in the combo.</param>
/// <param name="Reason">Why the simulator excluded it.</param>
public sealed record GoldfishSkippedCombo(IReadOnlyList<string> CardNames, string Reason)
{
    /// <summary>Gets whether all pieces are in the deck but the simulator cannot win with the combo.</summary>
    [JsonIgnore]
    public bool NoSupportedPayoff { get; init; }
}
