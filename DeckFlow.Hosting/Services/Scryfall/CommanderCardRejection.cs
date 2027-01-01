namespace DeckFlow.Web.Services;

/// <summary>A typed card name that could not be selected.</summary>
/// <param name="Name">The name supplied by the caller.</param>
/// <param name="Reason">The reason the name could not be selected.</param>
public sealed record CommanderCardRejection(string Name, string Reason);
