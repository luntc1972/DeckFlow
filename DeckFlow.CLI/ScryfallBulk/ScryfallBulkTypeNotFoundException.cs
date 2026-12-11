namespace DeckFlow.CLI.ScryfallBulk;

/// <summary>The bulk metadata did not contain the requested data type.</summary>
public sealed class ScryfallBulkTypeNotFoundException(string type)
    : Exception($"Unknown Scryfall bulk data type: {type}")
{
}
