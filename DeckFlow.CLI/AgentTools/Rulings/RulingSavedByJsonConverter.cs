using System.Text.Json;
using System.Text.Json.Serialization;

namespace DeckFlow.CLI.AgentTools.Rulings;

/// <summary>Reads and writes the exact saved-by values accepted in a rulings file.</summary>
internal sealed class RulingSavedByJsonConverter : JsonConverter<RulingSavedBy>
{
    /// <inheritdoc />
    public override RulingSavedBy Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        (reader.TokenType == JsonTokenType.String ? reader.GetString() : null) switch
        {
            "owner" => RulingSavedBy.Owner,
            "agent" => RulingSavedBy.Agent,
            _ => throw new JsonException("savedBy must be 'owner' or 'agent'.")
        };

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, RulingSavedBy value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value switch
        {
            RulingSavedBy.Owner => "owner",
            RulingSavedBy.Agent => "agent",
            _ => throw new JsonException("savedBy must be 'owner' or 'agent'.")
        });
}
