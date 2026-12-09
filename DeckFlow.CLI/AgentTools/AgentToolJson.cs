using System.Text.Json;
using System.Text.Json.Serialization;

namespace DeckFlow.CLI.AgentTools;

internal static class AgentToolJson
{
    public static JsonSerializerOptions Options(bool pretty) => new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = pretty,
        MaxDepth = 64,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        Converters = { new JsonStringEnumConverter() },
    };
}
