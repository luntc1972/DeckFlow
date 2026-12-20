namespace DeckFlow.Core.CutLab;

/// <summary>A single structural finding with its lead sentence and supporting evidence.</summary>
/// <param name="Kind">Finding type.</param>
/// <param name="Heading">UI heading, fixed by the Cut Lab UI specification.</param>
/// <param name="Lead">Lead sentence describing the measured issue.</param>
/// <param name="Evidence">Supporting card-level evidence.</param>
/// <param name="Roles">
/// Structured role display labels for findings that enumerate roles (Slot Congestion), so
/// presenters and views can render every shared role without parsing <see cref="Lead"/>.
/// Defaults to an empty collection for findings that carry no role data, and so that existing
/// four-argument construction sites keep compiling unchanged.
/// </param>
public sealed record CutLabFinding(
    CutLabFindingKind Kind,
    string Heading,
    string Lead,
    IReadOnlyList<CutLabFindingEvidence> Evidence,
    IReadOnlyList<string>? Roles = null)
{
    /// <summary>Structured role display labels; see the primary-constructor parameter doc.</summary>
    public IReadOnlyList<string> Roles { get; init; } = Roles ?? [];
}
