namespace DeckFlow.Core.Knowledge;

/// <summary>The changes calculated by one purge transaction, suitable for a JSON dry-run report.</summary>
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
public sealed record NonDeckCardPurgeSkip(long CardId, string Reason);

/// <summary>Pre-purge facts for which a live observation cannot corroborate the raw card name.</summary>
public sealed record NonDeckCardPurgeResidual(
    long CardId,
    long TotalsOnlyRows,
    long CategoryArchiveRows,
    long CategoryDeckArchiveRows,
    long DeckTotalsArchiveRows);

/// <summary>Affected rows in a single table, including both operations when a row is updated then deleted.</summary>
public sealed record NonDeckCardPurgeTableCount(int Deleted, int Updated);
