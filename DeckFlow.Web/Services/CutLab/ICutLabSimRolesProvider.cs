using DeckFlow.Core.CutLab;
using DeckFlow.Core.Manabase;
using DeckFlow.Web.Models.CutLab;

namespace DeckFlow.Web.Services.CutLab;

/// <summary>Builds final simulator roles for a specified Cut Lab card list.</summary>
public interface ICutLabSimRolesProvider
{
    /// <summary>Analyzes the list and applies the session's role overrides.</summary>
    Task<CutLabSimRoles> BuildAsync(
        IReadOnlyList<CutLabPoolCard> list,
        string playExperience,
        IReadOnlyList<string> commanderNames,
        IReadOnlyList<CutLabRoleOverride> roleOverrides,
        IReadOnlyList<ScryfallCardData>? preResolvedCards = null,
        string? poolKey = null,
        CancellationToken cancellationToken = default);
}
