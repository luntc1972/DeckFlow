using System.Text.Json.Serialization;

namespace DeckFlow.Core.Agent;

/// <summary>A reported or proposed route through a combo package.</summary>
public sealed record AgentComboPath
{
    /// <summary>Provider or sealed package ID, or an observation-local route ID.</summary>
    public string Id { get; init; } = string.Empty;

    /// <summary>Explicit Spellbook combo group IDs linking related concrete variants.</summary>
    public IReadOnlyList<string> Groups { get; init; } = [];

    /// <summary>Explicit component combo IDs reported by Spellbook.</summary>
    public IReadOnlyList<string> Dependencies { get; init; } = [];

    /// <summary>Observed variant IDs that share a provider group and the same result types.</summary>
    public IReadOnlyList<string> AlternativePathIds { get; init; } = [];

    /// <summary>Card dependencies on this route.</summary>
    public IReadOnlyList<AgentComboPiece> Pieces { get; init; } = [];

    /// <summary>Card dependencies reported missing.</summary>
    public IReadOnlyList<AgentComboPiece> MissingPieces => Pieces.Where(piece => piece.IsMissing).ToArray();

    /// <summary>Reported result types.</summary>
    public IReadOnlyList<string> Results { get; init; } = [];

    private readonly IReadOnlyList<string> _userConfirmedConditions = [];

    /// <summary>Plain-text display of conditions. Use the typed properties for evidence and serialization.</summary>
    [JsonIgnore]
    public IReadOnlyList<string> Conditions
    {
        get => UntrustedPrerequisites.Count == 0
            ? UserConfirmedConditions
            : UntrustedPrerequisites.Select(prerequisite => prerequisite.Text).ToArray();
        init => _userConfirmedConditions = value;
    }

    /// <summary>Conditions sealed by the user.</summary>
    [JsonPropertyName("conditions")]
    public IReadOnlyList<string> UserConfirmedConditions
    {
        get => Authority == AgentAuthority.User ? _userConfirmedConditions : [];
        init => _userConfirmedConditions = value;
    }

    /// <summary>Bounded, untrusted prerequisite prose from the provider.</summary>
    public IReadOnlyList<AgentUntrustedText> UntrustedPrerequisites { get; init; } = [];

    /// <summary>Reported mana requirement, when supplied.</summary>
    public string? ManaNeeded { get; init; }

    /// <summary>Reported numeric mana requirement, when supplied.</summary>
    public int? ManaValueNeeded { get; init; }

    /// <summary>Provider names or IDs for required card templates.</summary>
    public IReadOnlyList<string> RequiredTemplates { get; init; } = [];

    /// <summary>Whether any dependency is an unresolved card template.</summary>
    public bool HasTemplateDependencies { get; init; }

    /// <summary>Authority for the path claim.</summary>
    public AgentAuthority Authority { get; init; }

    /// <summary>Whether the evidence confirms presence of the package.</summary>
    public bool IsVerified { get; init; }

    /// <summary>What the evidence says the results can accomplish.</summary>
    public AgentComboOutcome Outcome { get; init; }

    /// <summary>Reported result text that qualifies as a win outlet.</summary>
    public IReadOnlyList<string> WinOutlets { get; init; } = [];

    /// <summary>Whether the current game state satisfies all execution conditions. Null means unknown.</summary>
    public bool? ExecutionVerified => null;
}
