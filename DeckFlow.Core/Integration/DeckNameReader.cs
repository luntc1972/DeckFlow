using System.Text.Json;

namespace DeckFlow.Core.Integration;

/// <summary>Reads a deck name from an import payload.</summary>
internal static class DeckNameReader
{
    /// <summary>Returns the original name, or null for missing, non-string, or whitespace-only names.</summary>
    internal static string? Read(JsonElement root)
    {
        var name = root.TryGetProperty("name", out var element) && element.ValueKind == JsonValueKind.String
            ? element.GetString()
            : null;
        return string.IsNullOrWhiteSpace(name) ? null : name;
    }
}
