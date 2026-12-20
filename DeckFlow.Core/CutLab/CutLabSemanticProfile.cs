namespace DeckFlow.Core.CutLab;

/// <summary>Resolved Oracle fields used only for deterministic proven-equivalence evidence.</summary>
/// <remarks>
/// <c>OracleName</c> is the resolved Scryfall Oracle name, used to redact self-references from
/// <c>OracleText</c> before hashing. Deliberately distinct from <see cref="CutLabAnalyzedCard.Name"/>,
/// which is the user's decklist string and may differ from the canonical name (accents,
/// apostrophe style, set suffix, alias import). Defaults to <see langword="null"/> so existing
/// construction sites keep compiling; a null or blank value disables self-name redaction rather
/// than guessing.
/// </remarks>
public sealed record CutLabSemanticProfile(
    string? OracleId,
    string? ManaCost,
    string? TypeLine,
    string? Power,
    string? Toughness,
    IReadOnlyList<string>? Keywords,
    IReadOnlyList<string>? ColorIdentity,
    string? OracleText,
    string? Layout,
    string? OracleName = null);
