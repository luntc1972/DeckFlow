using System.Text.Json.Serialization;

using System.Globalization;
using DeckFlow.Core.Analysis.Packets;

namespace DeckFlow.Core.Agent;

/// <summary>
/// Sealed tool configuration; bracket is an unverified tool argument.
/// </summary>
public sealed record AgentToolSettings
{
    internal const string AnalyzeMaxLineageDepth = "analyze.maxLineageDepth";

    internal bool HasValidAnalyzeLineageDepth(AgentMode mode) => mode == AgentMode.Analyze
        ? TryGetAnalyzeLineageDepth(out _)
        : Parameters is not null && !Parameters.ContainsKey(AnalyzeMaxLineageDepth);

    internal bool TryGetAnalyzeLineageDepth(out int depth) =>
        int.TryParse(Parameters?.GetValueOrDefault(AnalyzeMaxLineageDepth),
            NumberStyles.Integer, CultureInfo.InvariantCulture, out depth) && depth is >= 1 and <= 16;

    /// <summary>Optional bracket argument for tools, not a compliance assertion.</summary>
    public int? Bracket { get; init; }

    /// <summary>Optional deterministic random seed.</summary>
    public int? Seed { get; init; }

    /// <summary>Feature settings used by tools.</summary>
    public IReadOnlyDictionary<string, bool> FeatureFlags { get; init; } = new Dictionary<string, bool>();

    /// <summary>Checks whether the sealed settings explicitly enable analysis scoring.</summary>
    public bool IsAnalysisScoreEnabled() =>
        FeatureFlags.TryGetValue(DeckAnalysisPacketService.MultiAxisScoreFlag, out var enabled) && enabled;

    /// <summary>Normalized tool parameter settings.</summary>
    public IReadOnlyDictionary<string, string> Parameters { get; init; } = new Dictionary<string, string>();

    /// <summary>Identifies the Commander ruleset sealed at initialization.</summary>
    [JsonPropertyName("commanderRulesetId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CommanderRulesetId { get; init; }

    /// <summary>SHA-256 of the shipped Game Changer catalog sealed at initialization.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? GameChangerCatalogSha256 { get; init; }

    /// <summary>Effective date of the sealed catalog in invariant yyyy-MM-dd format.</summary>
    // Why: The pinned v1 contract permits string leaves and does not permit DateOnly.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? GameChangerCatalogEffectiveDate { get; init; }
}
