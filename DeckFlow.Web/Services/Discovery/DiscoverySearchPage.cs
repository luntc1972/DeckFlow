using DeckFlow.Core.Integration.Scryfall;

namespace DeckFlow.Web.Services.Discovery;

/// <summary>Cards fetched within the page budget and whether more cards remained.</summary>
public sealed record DiscoverySearchPage(IReadOnlyList<ScryfallCard> Cards, bool Truncated, string ScryfallQuery);
