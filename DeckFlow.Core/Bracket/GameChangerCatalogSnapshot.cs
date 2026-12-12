namespace DeckFlow.Core.Bracket;

/// <summary>
/// Captures the parsed Game Changer catalog and its provenance from one load.
/// </summary>
/// <param name="Catalog">The parsed Game Changer catalog.</param>
/// <param name="EffectiveDate">The effective date declared by the catalog.</param>
/// <param name="Sha256">The lowercase hexadecimal SHA-256 digest of the exact file bytes used to parse the catalog.</param>
public sealed record GameChangerCatalogSnapshot(
    GameChangerCatalog Catalog,
    DateOnly EffectiveDate,
    string Sha256);
