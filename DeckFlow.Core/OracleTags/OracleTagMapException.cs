namespace DeckFlow.Core.OracleTags;

/// <summary>Indicates a mapping that cannot be applied to the source tags or role order.</summary>
public sealed class OracleTagMapException : Exception
{
    /// <summary>Creates an exception describing an invalid tag mapping.</summary>
    public OracleTagMapException(string message, Exception? innerException = null) : base(message, innerException)
    {
    }
}
