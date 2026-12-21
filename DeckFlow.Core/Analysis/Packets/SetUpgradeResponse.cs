using System.Text.Json.Serialization;

namespace DeckFlow.Core.Analysis.Packets;

/// <summary>
/// Top-level JSON shape returned by the set-upgrade prompt; carries one entry per evaluated Magic set plus a final cross-set shortlist.
/// </summary>
public sealed class SetUpgradeResponse
{
    /// <summary>
    /// Per-set upgrade analyses returned by the prompt.
    /// </summary>
    [JsonPropertyName("sets")]
    public IReadOnlyList<SetUpgradeSet> Sets { get; init; } = Array.Empty<SetUpgradeSet>();

    /// <summary>
    /// Cross-set shortlist after every evaluated set has been weighed, or null when absent.
    /// </summary>
    [JsonPropertyName("final_shortlist")]
    public SetUpgradeShortlist? FinalShortlist { get; init; }
}
