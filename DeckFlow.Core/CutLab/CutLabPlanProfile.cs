using System.Text.Json.Serialization;

namespace DeckFlow.Core.CutLab;

/// <summary>
/// Machine-readable plan profile driving Cut Lab's protect/reorder/floor/finding effects — checked
/// generic strategies and commander-specific EDHREC themes. A default-constructed instance (empty
/// lists, <see cref="CommanderThemesUnavailable"/> false) is the zero-checkbox no-op shape every
/// downstream consumer treats identically to a <see langword="null"/> <see cref="CutLabIntent.PlanProfile"/>.
/// </summary>
public sealed record CutLabPlanProfile
{
    /// <summary>Optional stable slug for the selected deck archetype.</summary>
    // Why: a hand-edited or stale state upload may carry a non-string archetype; drop it instead of rejecting the whole state.
    [JsonConverter(typeof(JsonLenientStringConverter))]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Archetype { get; init; }

    /// <summary>
    /// Checked generic strategy slugs, resolved against <c>DeckPlanStrategyCatalog</c>. Defaults to
    /// an empty list, which behaves as a no-op. Manual selections only: analysis must use
    /// <c>CutLabArchetypeCatalog.EffectiveStrategies</c> to include archetype preset strategies.
    /// </summary>
    public IReadOnlyList<string> GenericStrategies { get; init; } = [];

    /// <summary>
    /// Checked EDHREC commander themes. Defaults to an empty list, which behaves as a no-op.
    /// </summary>
    public IReadOnlyList<CutLabCommanderTheme> CommanderThemes { get; init; } = [];

    /// <summary>True when the EDHREC commander-theme lookup failed and the commander-theme section is unavailable.</summary>
    public bool CommanderThemesUnavailable { get; init; }
}
