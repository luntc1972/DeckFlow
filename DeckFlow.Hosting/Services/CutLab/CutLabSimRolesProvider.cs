using DeckFlow.Core.CutLab;
using DeckFlow.Core.Manabase;
using DeckFlow.Web.Models.CutLab;

namespace DeckFlow.Web.Services.CutLab;

internal sealed class CutLabSimRolesProvider(ICutLabAnalysisContextBuilder builder) : ICutLabSimRolesProvider
{
    public async Task<CutLabSimRoles> BuildAsync(
        IReadOnlyList<CutLabPoolCard> list,
        string playExperience,
        IReadOnlyList<string> commanderNames,
        IReadOnlyList<CutLabRoleOverride> roleOverrides,
        IReadOnlyList<ScryfallCardData>? preResolvedCards = null,
        string? poolKey = null,
        CancellationToken cancellationToken = default)
    {
        CutLabAnalysisContext context = await builder.BuildAsync(
            list, playExperience, commanderNames, preResolvedCards, poolKey, cancellationToken).ConfigureAwait(false);
        return CutLabSimRoles.From(CutLabRoleOverrideApplier.Apply(context, roleOverrides));
    }
}
