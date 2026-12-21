namespace DeckFlow.Core.OracleTags;

/// <summary>The outcome of loading a card index snapshot.</summary>
public enum OracleTagCardIndexLoadStatus
{
    /// <summary>The snapshot loaded successfully.</summary>
    Ok,

    /// <summary>The snapshot file or its directory does not exist.</summary>
    Missing,

    /// <summary>The snapshot could not be read or did not match the supported schema.</summary>
    Invalid,
}
