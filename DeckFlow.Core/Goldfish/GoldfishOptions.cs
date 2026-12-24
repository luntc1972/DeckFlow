namespace DeckFlow.Core.Goldfish;

/// <summary>Inputs controlling which goldfish simulations run.</summary>
public sealed record GoldfishOptions
{
    /// <summary>Commander brackets to simulate.</summary>
    public IReadOnlyList<int> Brackets { get; init; } = Array.AsReadOnly<int>([3, 4, 5]);

    /// <summary>Games per scenario, between 100 and 20,000 inclusive.</summary>
    public int Games { get; init; } = 2_000;

    /// <summary>Seed for repeatable games and matched opening shuffles.</summary>
    public int Seed { get; init; } = 1;
}
