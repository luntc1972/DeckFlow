namespace DeckFlow.Web.Services.Goldfish;

/// <summary>Describes the deck and alternate sets of swaps to prepare.</summary>
/// <param name="DeckSource">Deck URL or pasted deck list.</param>
/// <param name="Commander">Optional commander selected from the deck list.</param>
/// <param name="Variants">Independent sets of swaps applied to the current deck.</param>
/// <param name="Keep">Cards that must stay in the deck.</param>
public sealed record SwapRequest(string DeckSource, string? Commander, IReadOnlyList<IReadOnlyList<CardSwap>> Variants,
    IReadOnlyList<string> Keep);
