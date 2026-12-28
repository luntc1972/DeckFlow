namespace DeckFlow.Core.Goldfish;

/// <summary>Inputs for a four-seat goldfish simulation.</summary>
public sealed record TableOptions
{
    /// <summary>Games to simulate, between 100 and 20,000 inclusive.</summary>
    public int Games { get; init; } = 2_000;

    /// <summary>Seed for seat order, library shuffles and choices.</summary>
    public int Seed { get; init; } = 1;

    /// <summary>Analyze opposing cards in additional games.</summary>
    public bool Threats { get; init; }

    /// <summary>Try the board-only Argothian Elder, Staff of Domination and Goblin Sharpshooter finish in experimental table runs.</summary>
    public bool EnableRepeatableUntapFinish { get; init; }
}
