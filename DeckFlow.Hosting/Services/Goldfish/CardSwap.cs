namespace DeckFlow.Web.Services.Goldfish;

/// <summary>Replaces one copy of a deck card with an incoming card.</summary>
/// <param name="Out">Card to remove.</param>
/// <param name="In">Card to add.</param>
public sealed record CardSwap(string Out, string In);
