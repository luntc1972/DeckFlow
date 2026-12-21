namespace DeckFlow.Core.Knowledge.Discovery;

/// <summary>Specifies commander or deck context and filters for a card discovery search.</summary>
public sealed record CardDiscoveryRequest
{
    /// <summary>Commander names when no deck source is supplied.</summary>
    public IReadOnlyList<string> CommanderNames { get; init; } = [];

    /// <summary>Deck source when commander names are not supplied.</summary>
    public string? DeckSource { get; init; }

    /// <summary>Required Cut Lab role of each candidate.</summary>
    public required string RoleKey { get; init; }

    /// <summary>Inclusive minimum mana value.</summary>
    public double? MinManaValue { get; init; }

    /// <summary>Inclusive maximum mana value.</summary>
    public double? MaxManaValue { get; init; }

    /// <summary>Optional card type filter.</summary>
    public string? TypeLine { get; init; }

    /// <summary>Optional oracle text search.</summary>
    public string? OracleText { get; init; }

    /// <summary>Additional card names to omit.</summary>
    public IReadOnlyList<string> Exclude { get; init; } = [];

    /// <summary>Play experience used to select classifier mode.</summary>
    public string? PlayExperience { get; init; }

    /// <summary>Maximum number of ranked candidates to return.</summary>
    public int Limit { get; init; } = DiscoveryLimits.DefaultLimit;
}
