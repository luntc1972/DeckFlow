namespace DeckFlow.Core.Knowledge;

/// <summary>The changes calculated by one purge transaction, suitable for a JSON dry-run report.</summary>
/// <param name="NamesSha256">SHA-256 hash of the non-deck card names input.</param>
/// <param name="RealCollisionsSha256">SHA-256 hash of the real-card collisions input.</param>
/// <param name="EligibleCardIds">IDs of cards that passed the eligibility rules.</param>
/// <param name="SkippedCards">Resolved cards that failed an eligibility rule.</param>
/// <param name="ResidualCounts">Pre-purge residual fact counts by eligible card.</param>
/// <param name="TableCounts">Number of rows deleted and updated in each table.</param>
/// <param name="FingerprintsFilled">Number of missing retention fingerprints filled.</param>
/// <param name="ManifestsRewritten">Number of archive manifests rewritten.</param>
/// <param name="ManifestsLeftEmpty">Number of rewritten manifests left without facts.</param>
/// <param name="ArchiveLeftoversDeleted">Number of residual archive rows deleted.</param>
public sealed record NonDeckCardFactPurgeReport(
    string NamesSha256,
    string RealCollisionsSha256,
    IReadOnlyList<long> EligibleCardIds,
    IReadOnlyList<NonDeckCardPurgeSkip> SkippedCards,
    IReadOnlyList<NonDeckCardPurgeResidual> ResidualCounts,
    IReadOnlyDictionary<string, NonDeckCardPurgeTableCount> TableCounts,
    int FingerprintsFilled,
    int ManifestsRewritten,
    int ManifestsLeftEmpty,
    int ArchiveLeftoversDeleted);

/// <summary>A resolved card that failed an eligibility rule.</summary>
/// <param name="CardId">ID of the resolved card.</param>
/// <param name="Reason">Code for the eligibility rule that excluded the card.</param>
public sealed record NonDeckCardPurgeSkip(long CardId, string Reason);

/// <summary>Pre-purge facts for which a live observation cannot corroborate the raw card name.</summary>
/// <param name="CardId">ID of the eligible card.</param>
/// <param name="TotalsOnlyRows">Live deck total rows with no observation from the same source.</param>
/// <param name="CategoryArchiveRows">Rows in the card category archive.</param>
/// <param name="CategoryDeckArchiveRows">Rows in the card category deck archive.</param>
/// <param name="DeckTotalsArchiveRows">Rows in the card deck totals archive.</param>
public sealed record NonDeckCardPurgeResidual(
    long CardId,
    long TotalsOnlyRows,
    long CategoryArchiveRows,
    long CategoryDeckArchiveRows,
    long DeckTotalsArchiveRows);

/// <summary>Affected rows in a single table, including both operations when a row is updated then deleted.</summary>
/// <param name="Deleted">Number of rows deleted.</param>
/// <param name="Updated">Number of rows updated.</param>
public sealed record NonDeckCardPurgeTableCount(int Deleted, int Updated);
