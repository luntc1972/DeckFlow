using System.Text.Json.Serialization;

namespace DeckFlow.Core.CutLab;

/// <summary>Serializable declared intent for the finished 100-card deck.</summary>
public sealed record CutLabIntent
{
    /// <summary>
    /// Legacy free-text primary plan. Retained only so in-flight sessions deserialize; superseded by
    /// <see cref="PlanProfile"/>.
    /// </summary>
    public string PrimaryPlan { get; init; } = string.Empty;

    /// <summary>
    /// Legacy free-text secondary plan supporting <see cref="PrimaryPlan"/>. Retained only so
    /// in-flight sessions deserialize; superseded by <see cref="PlanProfile"/>.
    /// </summary>
    public string? SecondaryPlan { get; init; }

    /// <summary>Machine-readable plan profile — checked generic strategies and commander themes.</summary>
    public CutLabPlanProfile? PlanProfile { get; init; }

    /// <summary>Optional target Commander bracket for the finished deck.</summary>
    public int? Bracket { get; init; }

    /// <summary>Desired play experience for the finished deck.</summary>
    public string PlayExperience { get; init; } = string.Empty;

    /// <summary>When true, includes the deck's sideboard cards in the Cut Lab pool as trim candidates.</summary>
    public bool IncludeSideboard { get; init; }

    /// <summary>
    /// When true, includes the deck's considering or maybeboard cards in the Cut Lab pool as trim candidates.
    /// </summary>
    public bool IncludeMaybeboard { get; init; }

    [JsonInclude]
    private bool IncludeSideboardAndMaybeboard
    {
        init
        {
            if (!value)
            {
                return;
            }

            IncludeSideboard = true;
            IncludeMaybeboard = true;
        }
    }
}
