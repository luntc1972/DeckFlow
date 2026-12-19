namespace DeckFlow.Core.Commander;

/// <summary>Identifies how a tier was referenced in text.</summary>
public enum CommanderTierReferenceForm
{
    /// <summary>A tier number.</summary>
    Number,

    /// <summary>A current tier name.</summary>
    CurrentName,

    /// <summary>A legacy tier name.</summary>
    LegacyName,
}
