using System.Text.Json;
using System.Text.Json.Serialization;
using DeckFlow.Core.Modular;

namespace DeckFlow.Core.Agent;

/// <summary>Facts and canonical name for a card in an agent run catalog.</summary>
public sealed record AgentRunCatalogCard
{
    /// <summary>Gets the canonical name used for lookup and export.</summary>
    public required string Name { get; init; }

    /// <summary>Whether a card lookup verified the name, or null when provenance was not recorded.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? NameVerified { get; init; }
    /// <summary>Gets the facts used to validate a commander.</summary>
    public AgentCommanderFacts? CommanderFacts { get; init; }
    /// <summary>Gets the facts used to validate card legality.</summary>
    public ModularCardLegalityFacts? Legality { get; init; }

    /// <summary>Gets the full type line, or null if it was unavailable.</summary>
    // Omitting unavailable details preserves the bytes and hash of legacy catalog blobs.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [JsonConverter(typeof(OptionalStringConverter))]
    public string? TypeLine { get; init; }
    /// <summary>Gets the printed mana cost, or null if it was unavailable. An empty string indicates no cost.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [JsonConverter(typeof(OptionalStringConverter))]
    public string? ManaCost { get; init; }
    /// <summary>Gets the card roles, or null if role data was unavailable.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [JsonConverter(typeof(OptionalLabelsConverter))]
    public IReadOnlyList<string>? Roles { get; init; }
    /// <summary>Gets the owner's categories, or null if none were supplied for this card.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [JsonConverter(typeof(OptionalLabelsConverter))]
    public IReadOnlyList<string>? Categories { get; init; }

    private sealed class OptionalStringConverter : JsonConverter<string>
    {
        public OptionalStringConverter()
        {
        }

        public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.String)
            {
                return reader.GetString();
            }

            reader.Skip();
            return null;
        }

        public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value);
    }

    private sealed class OptionalLabelsConverter : JsonConverter<IReadOnlyList<string>>
    {
        public OptionalLabelsConverter()
        {
        }

        public override IReadOnlyList<string>? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            using var value = JsonDocument.ParseValue(ref reader);
            if (value.RootElement.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            var labels = new List<string>();
            foreach (var item in value.RootElement.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Null)
                {
                    continue;
                }

                if (item.ValueKind != JsonValueKind.String)
                {
                    return null;
                }

                var label = item.GetString();
                if (!string.IsNullOrWhiteSpace(label))
                {
                    labels.Add(label);
                }
            }

            return labels;
        }

        public override void Write(Utf8JsonWriter writer, IReadOnlyList<string> value, JsonSerializerOptions options) =>
            JsonSerializer.Serialize(writer, value, options);
    }
}
