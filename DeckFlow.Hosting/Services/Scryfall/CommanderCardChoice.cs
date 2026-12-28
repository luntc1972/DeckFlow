namespace DeckFlow.Web.Services;

/// <summary>A card choice backed by a Scryfall printing.</summary>
/// <param name="CardId">The Scryfall printing ID.</param>
/// <param name="Name">The canonical card name.</param>
public sealed record CommanderCardChoice(Guid CardId, string Name);
