namespace DeckFlow.Core.OracleTags;

/// <summary>Outcome of loading a serialized role index.</summary>
public enum OracleTagRoleIndexLoadStatus
{
    /// <summary>The index was loaded successfully.</summary>
    Loaded,

    /// <summary>The JSON or index structure was invalid.</summary>
    Corrupt,

    /// <summary>The index schema version is unsupported.</summary>
    IncompatibleVersion,

    /// <summary>The index file was not found.</summary>
    Missing
}
