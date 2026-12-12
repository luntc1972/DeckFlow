using DeckFlow.Core.Bracket;

namespace DeckFlow.Web.Services.Bracket;

/// <summary>
/// Provides the Game Changer catalog together with the digest of its source bytes.
/// </summary>
public interface IGameChangerCatalogDigestSource
{
    /// <summary>
    /// Returns the catalog, its effective date, and its SHA-256 digest from the same cached load.
    /// </summary>
    /// <returns>The current Game Changer catalog snapshot.</returns>
    GameChangerCatalogSnapshot GetCatalogSnapshot();
}
