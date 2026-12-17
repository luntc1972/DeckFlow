namespace DeckFlow.Core.Content;

/// <summary>Identifies a content item with legacy bracket tags.</summary>
/// <param name="KeyType">The content source type of the natural key.</param>
/// <param name="Key">The YouTube video identifier or podcast RSS GUID.</param>
/// <param name="BracketTags">The item's current bracket tags with their stored casing.</param>
public sealed record LegacyBracketTaggedItem(string KeyType, string Key, IReadOnlyList<string> BracketTags);
