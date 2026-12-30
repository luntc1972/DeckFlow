namespace DeckFlow.Core.Goldfish;

/// <summary>Reasons a seat can leave a table game.</summary>
public enum TableLossCause
{
    /// <summary>Combat damage reduced the seat's life to zero or less.</summary>
    Combat = -2,

    /// <summary>One commander dealt at least 21 combat damage to this seat.</summary>
    CommanderDamage = -1,

    /// <summary>The seat reached ten poison counters.</summary>
    Poison,

    /// <summary>An opponent's drain reduced the seat's life to zero or less.</summary>
    Drain,

    /// <summary>The seat reduced its own life to zero or less.</summary>
    OwnLifePayment,

    /// <summary>The seat attempted to draw from an empty library.</summary>
    EmptyLibrary,

    /// <summary>An opponent completed a winning combo.</summary>
    Combo,

    /// <summary>The seat took lethal damage from its own source.</summary>
    SelfDamage,
}
