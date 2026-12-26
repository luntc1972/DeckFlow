using System.Text.Json;

namespace DeckFlow.CLI.Agent;

internal static class AgentCommandJsonErrors
{
    private const int MaximumPathLength = 120;

    internal static AgentCommandException Size(string? inputName) =>
        new(inputName is null ? "JSON input exceeds 256 KiB." : $"The {inputName} exceeds 256 KiB.");

    internal static AgentCommandException ObjectRequired(string? inputName) =>
        new(inputName is null ? "A JSON object is required." : $"Invalid {inputName}: a JSON object is required.");

    internal static AgentCommandException Describe<T>(string inputName, ReadOnlySpan<byte> bytes,
        JsonException exception, JsonSerializerOptions options)
    {
        var location = DescribePath(exception.Path);
        if (exception.LineNumber is long line)
        {
            location += $" on line {line + 1}";
        }

        var prefix = $"Invalid {inputName}{location}: ";
        try
        {
            using var document = JsonDocument.Parse(bytes.ToArray(), new JsonDocumentOptions { MaxDepth = options.MaxDepth });
            var root = document.RootElement;
            return new AgentCommandException(prefix + (root.ValueKind == JsonValueKind.Object
                ? "a field is unknown, missing, repeated or has the wrong kind of value." + MissingFields<T>(root, options)
                : "a JSON object is required."));
        }
        catch (JsonException)
        {
            return new AgentCommandException(prefix + "not valid JSON.");
        }
    }

    private static string DescribePath(string? path)
    {
        if (string.IsNullOrEmpty(path) || path == "$")
        {
            return "";
        }

        var place = path.TrimStart('$').TrimStart('.');
        if (place.Length > MaximumPathLength)
        {
            place = place[..(MaximumPathLength - 3)] + "...";
        }

        var sanitized = new string(place.Select(character => char.IsControl(character) ? '?' : character).ToArray());
        return $" at {sanitized}";
    }

    private static string MissingFields<T>(JsonElement root, JsonSerializerOptions options)
    {
        try
        {
            var missing = options.GetTypeInfo(typeof(T)).Properties
                .Where(property => property.IsRequired && !root.TryGetProperty(property.Name, out _))
                .Select(property => property.Name).ToArray();
            return missing.Length == 0 ? "" : $" Missing required root fields: {string.Join(", ", missing)}.";
        }
        catch (Exception)
        {
            // Why: Optional metadata diagnostics must not replace the original input error.
            return "";
        }
    }
}
