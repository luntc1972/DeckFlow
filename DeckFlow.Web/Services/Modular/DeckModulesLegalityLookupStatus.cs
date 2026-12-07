namespace DeckFlow.Web.Services.Modular;

/// <summary>The resolved state of the lookup kill switch for this process.</summary>
/// <param name="LookupEnabled">True when a compile resolves legality through Scryfall.</param>
public sealed record DeckModulesLegalityLookupStatus(bool LookupEnabled);
