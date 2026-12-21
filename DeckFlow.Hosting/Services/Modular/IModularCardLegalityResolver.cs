using DeckFlow.Core.Modular;

namespace DeckFlow.Web.Services.Modular;

/// <summary>Resolves legality facts into a compilation-scoped catalog.</summary>
public interface IModularCardLegalityResolver
{
    /// <summary>Returns a snapshot of available facts for the submitted card names.</summary>
    Task<IModularCardLegalityCatalog> ResolveAsync(IReadOnlyList<string> cardNames, CancellationToken cancellationToken = default);
}
