using System.Text.Json.Serialization;

namespace DeckFlow.Core.Analysis.Packets;

/// <summary>
/// Per-set entry in the set-upgrade response: set code, set name, the recommended top adds, plus the AI's trap and speculative-test annotations.
/// </summary>
public sealed class SetUpgradeSet
{
    /// <summary>
    /// Official set code used to identify which release produced the recommendations.
    /// </summary>
    [JsonPropertyName("set_code")]
    public string SetCode { get; init; } = string.Empty;

    /// <summary>
    /// Human-readable set name shown with the upgrade recommendations.
    /// </summary>
    [JsonPropertyName("set_name")]
    public string SetName { get; init; } = string.Empty;

    /// <summary>
    /// Highest-priority add recommendations from this set.
    /// </summary>
    [JsonPropertyName("top_adds")]
    public IReadOnlyList<SetUpgradeTopAdd> TopAdds { get; init; } = Array.Empty<SetUpgradeTopAdd>();

    /// <summary>
    /// Cards the prompt warns against treating as upgrades for this deck.
    /// </summary>
    [JsonPropertyName("traps")]
    public IReadOnlyList<SetUpgradeCardNote> Traps { get; init; } = Array.Empty<SetUpgradeCardNote>();

    /// <summary>
    /// Lower-confidence cards the prompt says are worth testing rather than adopting outright.
    /// </summary>
    [JsonPropertyName("speculative_tests")]
    public IReadOnlyList<SetUpgradeCardNote> SpeculativeTests { get; init; } = Array.Empty<SetUpgradeCardNote>();
}
