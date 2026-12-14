using System.Text.Json;
using System.Text.RegularExpressions;
using DeckFlow.Core.Normalization;

namespace DeckFlow.Core.Knowledge;

/// <summary>Builds the non-deck card lists from local Scryfall oracle card data.</summary>
public static partial class NonDeckCardListGenerator
{
    /// <summary>Streams a Scryfall oracle_cards JSON array and returns both lists in ordinal order.</summary>
    public static async Task<(string[] Names, string[] RealCollisions)> GenerateAsync(
        Stream bulk, CancellationToken cancellationToken = default)
    {
        var nonDeckNames = new HashSet<string>(StringComparer.Ordinal);
        var realNames = new HashSet<string>(StringComparer.Ordinal);
        await foreach (var card in JsonSerializer.DeserializeAsyncEnumerable<JsonElement>(
            bulk, cancellationToken: cancellationToken))
        {
            IEnumerable<JsonElement> faces = card.TryGetProperty("card_faces", out var faceArray)
                && faceArray.ValueKind == JsonValueKind.Array
                ? faceArray.EnumerateArray()
                : [];
            var isNonDeck = GetString(card, "layout") is "token" or "double_faced_token" or "emblem" or "art_series"
                || HasTokenType(card) || faces.Any(HasTokenType);
            if (!isNonDeck && GetString(card, "set_type") == "memorabilia")
            {
                continue;
            }

            var names = isNonDeck ? nonDeckNames : realNames;
            AddName(card, names);
            foreach (var face in faces)
            {
                AddName(face, names);
            }
        }

        var realNamesForMatching = realNames.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var namesToList = nonDeckNames.Where(name => !realNamesForMatching.Contains(name))
            .Order(StringComparer.Ordinal).ToArray();
        var nonDeckKeys = namesToList.Select(CardNormalizer.Normalize).ToHashSet(StringComparer.Ordinal);
        var realCollisions = realNames.Where(name => nonDeckKeys.Contains(CardNormalizer.Normalize(name)))
            .Order(StringComparer.Ordinal).ToArray();
        return (namesToList, realCollisions);
    }

    private static void AddName(JsonElement card, HashSet<string> names)
    {
        if (GetString(card, "name") is { Length: > 0 } name)
        {
            names.Add(name);
        }
    }

    private static bool HasTokenType(JsonElement card) =>
        GetString(card, "type_line") is { } typeLine && TokenWordRegex().IsMatch(typeLine);

    private static string? GetString(JsonElement card, string propertyName) =>
        card.TryGetProperty(propertyName, out var property) && property.ValueKind == JsonValueKind.String
            ? property.GetString()
            : null;

    [GeneratedRegex(@"\bToken\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TokenWordRegex();
}
