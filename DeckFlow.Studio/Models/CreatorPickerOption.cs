namespace DeckFlow.Studio.Models;

/// <summary>A saved creator's display label and normalized canonical slug.</summary>
/// <param name="DisplayName">Creator name shown in the picker.</param>
/// <param name="Slug">Normalized canonical slug used for profile storage.</param>
public sealed record CreatorPickerOption(string DisplayName, string Slug);
