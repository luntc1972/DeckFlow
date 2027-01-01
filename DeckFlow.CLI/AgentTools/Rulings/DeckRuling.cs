using System.Text.Json.Serialization;

namespace DeckFlow.CLI.AgentTools.Rulings;

internal sealed record DeckRuling
{
    /// <summary>Gets the card name.</summary>
    public required string Name { get; init; }

    /// <summary>Gets the roles to add.</summary>
    public required IReadOnlyList<string> Add { get; init; }

    /// <summary>Gets the roles to remove.</summary>
    public required IReadOnlyList<string> Remove { get; init; }

    /// <summary>Gets the reason for the override.</summary>
    public required string Reason { get; init; }

    /// <summary>Gets the save time in UTC.</summary>
    public required DateTimeOffset SavedAtUtc { get; init; }

    /// <summary>Gets who saved the ruling. Older entries default to the owner.</summary>
    [JsonConverter(typeof(RulingSavedByJsonConverter))]
    public RulingSavedBy SavedBy { get; init; }

    /// <summary>Gets whether the card name was checked.</summary>
    public required bool NameChecked { get; init; }

    /// <summary>Gets whether this ruling is a copy of an every-deck ruling.</summary>
    public required bool FromEveryDeckRuling { get; init; }
}
