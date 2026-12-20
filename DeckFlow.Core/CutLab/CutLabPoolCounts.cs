namespace DeckFlow.Core.CutLab;

/// <summary>Per-board card quantities of a Cut Lab pool, excluding selected commanders.</summary>
/// <param name="MainboardCount">Quantity on the mainboard and any board other than sideboard or maybeboard.</param>
/// <param name="SideboardCount">Quantity on the sideboard.</param>
/// <param name="MaybeboardCount">Quantity on the maybeboard (considering list).</param>
public sealed record CutLabPoolCounts(int MainboardCount, int SideboardCount, int MaybeboardCount);
