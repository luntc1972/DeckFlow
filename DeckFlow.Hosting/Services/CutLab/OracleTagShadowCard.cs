using DeckFlow.Core.Manabase;

namespace DeckFlow.Web.Services.CutLab;

/// <summary>A card projected for single-card role comparison.</summary>
/// <param name="OracleId">Stable oracle card identifier.</param>
/// <param name="Name">Card name.</param>
/// <param name="EdhrecRank">Popularity rank, when available.</param>
/// <param name="Fact">Facts used by the hand-written role assigner.</param>
public sealed record OracleTagShadowCard(Guid OracleId, string Name, int? EdhrecRank,
    CardFact Fact)
{
    /// <summary>Type lines used in the label sample.</summary>
    public string TypeLine { get; init; } = "";

    /// <summary>Oracle text used in the label sample.</summary>
    public string OracleText { get; init; } = "";
}
