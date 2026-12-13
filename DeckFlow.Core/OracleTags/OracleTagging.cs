namespace DeckFlow.Core.OracleTags;

/// <summary>A direct association between a tag and an oracle card.</summary>
/// <param name="OracleId">Oracle card identifier.</param>
/// <param name="Weight">Source tagging weight.</param>
public sealed record OracleTagging(Guid OracleId, string Weight);
