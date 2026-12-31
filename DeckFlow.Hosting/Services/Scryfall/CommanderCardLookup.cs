namespace DeckFlow.Web.Services;

/// <summary>The outcome of resolving a list of typed card names.</summary>
/// <param name="Found">The eligible cards in first-use order.</param>
/// <param name="Rejected">The rejected names in first-use order.</param>
public sealed record CommanderCardLookup(
    IReadOnlyList<CommanderCardChoice> Found, IReadOnlyList<CommanderCardRejection> Rejected);
