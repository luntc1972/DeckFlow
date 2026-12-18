using DeckFlow.Core.Manabase;

namespace DeckFlow.Web.Services.CutLab;

/// <summary>Cards resolved for a Cut Lab pool and the aliases used to resolve them.</summary>
/// <param name="Cards">Resolved Scryfall card payloads in pool order.</param>
/// <param name="OracleNamesByRequest">Oracle names keyed by normalized request names that differ from them.</param>
public sealed record CutLabPoolResolution(
    IReadOnlyList<ScryfallCardData> Cards,
    IReadOnlyDictionary<string, string> OracleNamesByRequest);
