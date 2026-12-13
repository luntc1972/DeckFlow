namespace DeckFlow.Core.OracleTags;

/// <summary>A versioned lookup of oracle card identifiers to roles.</summary>
/// <param name="FormatVersion">Index schema version.</param>
/// <param name="Generated">Generation date (YYYY-MM-DD).</param>
/// <param name="SourceUpdatedAt">Source bulk update timestamp.</param>
/// <param name="MapVersion">Mapping revision used to build the index.</param>
/// <param name="Roles">Roles assigned to each mapped oracle card.</param>
public sealed record OracleTagRoleIndex(
    int FormatVersion,
    string Generated,
    string SourceUpdatedAt,
    int MapVersion,
    IReadOnlyDictionary<Guid, IReadOnlyList<string>> Roles)
{
    /// <summary>The current index schema version.</summary>
    public const int CurrentFormatVersion = 1;
}
