using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DeckFlow.Core.CutLab;

/// <summary>Loads and validates Cut Lab's card-specific role exceptions.</summary>
internal static class CutLabRoleExceptions
{
    private const string ResourceName = "DeckFlow.Core.CutLab.RoleExceptions.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    private static readonly Lazy<IReadOnlyDictionary<string, CutLabRoleException>> Entries = new(Load);

    internal static bool TryGet(string name, [NotNullWhen(true)] out CutLabRoleException? entry)
        => Entries.Value.TryGetValue(CutLabCardNames.Normalize(name), out entry);

    private static JsonDocument ParseDocument(string json)
    {
        try
        {
            return JsonDocument.Parse(json);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException("The Cut Lab role exceptions list contains invalid JSON.", exception);
        }
    }

    internal static IReadOnlyDictionary<string, CutLabRoleException> Parse(string json)
    {
        using JsonDocument document = ParseDocument(json);
        if (document.RootElement.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException("The Cut Lab role exceptions list must be a JSON array.");
        }

        Dictionary<string, CutLabRoleException> entries = new(CutLabCardNames.Comparer);

        foreach (JsonElement element in document.RootElement.EnumerateArray())
        {
            string? name = element.ValueKind == JsonValueKind.Object
                && element.TryGetProperty("name", out JsonElement nameProperty)
                && nameProperty.ValueKind == JsonValueKind.String
                ? nameProperty.GetString()
                : null;
            string label = string.IsNullOrWhiteSpace(name) ? "<missing name>" : name;

            CutLabRoleException? entry;
            try
            {
                entry = element.Deserialize<CutLabRoleException>(JsonOptions);
            }
            catch (JsonException exception)
            {
                throw new InvalidDataException($"Cut Lab role exception for '{label}': {exception.Message}", exception);
            }

            if (entry is null || string.IsNullOrWhiteSpace(entry.Name) || string.IsNullOrWhiteSpace(entry.Reason))
            {
                throw new InvalidDataException($"Cut Lab role exception for '{label}' requires a name and reason.");
            }

            if (entry.Add is null || entry.Remove is null || entry.Add.Length + entry.Remove.Length == 0)
            {
                throw new InvalidDataException($"Cut Lab role exception for '{label}' requires at least one role change.");
            }

            foreach (string role in entry.Add.Concat(entry.Remove))
            {
                if (!CutLabRoleOverrideRules.EditableRoleKeys.Contains(role))
                {
                    throw new InvalidDataException($"Cut Lab role exception for '{label}' has invalid role '{role}'.");
                }
            }

            if (entry.Add.Intersect(entry.Remove, StringComparer.Ordinal).Any())
            {
                throw new InvalidDataException($"Cut Lab role exception for '{label}' adds and removes the same role.");
            }

            if (!entries.TryAdd(CutLabCardNames.Normalize(entry.Name), entry))
            {
                throw new InvalidDataException($"Cut Lab role exception for '{label}' has a duplicate card name.");
            }
        }

        return entries;
    }

    private static IReadOnlyDictionary<string, CutLabRoleException> Load()
    {
        using Stream stream = typeof(CutLabRoleExceptions).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidDataException($"Missing embedded resource '{ResourceName}'.");
        using StreamReader reader = new(stream);
        return Parse(reader.ReadToEnd());
    }
}
