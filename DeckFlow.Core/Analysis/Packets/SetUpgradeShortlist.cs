using System.Text.Json.Serialization;

namespace DeckFlow.Core.Analysis.Packets;

/// <summary>
/// Cross-set final shortlist produced by the set-upgrade prompt: cards the AI marks as must-test, optional, or skip after considering every evaluated set.
/// </summary>
public sealed class SetUpgradeShortlist
{
    /// <summary>
    /// Cards the prompt considers strong enough to test first across all evaluated sets.
    /// </summary>
    [JsonPropertyName("must_test")]
    public IReadOnlyList<SetUpgradeTopAdd> MustTest { get; init; } = Array.Empty<SetUpgradeTopAdd>();

    /// <summary>
    /// Cards the prompt marks as lower-priority optional tests.
    /// </summary>
    [JsonPropertyName("optional")]
    public IReadOnlyList<SetUpgradeTopAdd> Optional { get; init; } = Array.Empty<SetUpgradeTopAdd>();

    /// <summary>
    /// Cards the prompt recommends skipping after cross-set comparison.
    /// </summary>
    [JsonPropertyName("skip")]
    public IReadOnlyList<string> Skip { get; init; } = Array.Empty<string>();
}
