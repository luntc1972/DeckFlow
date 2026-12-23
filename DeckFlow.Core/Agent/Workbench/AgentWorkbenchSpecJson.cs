using System.Text.Json;
using System.Text.Json.Serialization;

namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Reads and writes run-spec and budget JSON for the agent CLI.</summary>
internal static class AgentWorkbenchSpecJson
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        NumberHandling = JsonNumberHandling.Strict,
        RespectNullableAnnotations = true,
        AllowDuplicateProperties = false,
        MaxDepth = 32,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };

    /// <summary>Reads a run spec from the CLI reply.</summary>
    internal static AgentWorkbenchRunSpec? ReadSpec(JsonElement spec)
    {
        var value = spec.Deserialize<AgentWorkbenchRunSpec>(Options);
        if (value is not null && (value.SchemaVersion != 1 ||
            value.Commanders.Any(commander => commander is null) ||
            value.InitialDeck.Any(card => card is null) ||
            value.ApprovedPool.Any(card => card is null) ||
            value.Constraints.LockedCards.Any(card => card is null) ||
            value.Constraints.LegalQuantityExceptions.Any(card => card is null)))
        {
            throw new JsonException("The run spec contains an unsupported version or a null commander or card.");
        }

        return value;
    }

    /// <summary>Serializes a run spec for the CLI input reader.</summary>
    internal static byte[] SerializeSpec(AgentWorkbenchRunSpec spec) =>
        JsonSerializer.SerializeToUtf8Bytes(spec, Options);

    /// <summary>Serializes a budget with its duration expressed in fractional minutes.</summary>
    internal static byte[] SerializeBudget(AgentBudget budget) =>
        JsonSerializer.SerializeToUtf8Bytes(new
        {
            budget.Observations,
            budget.Proposals,
            budget.AcceptedRevisions,
            DurationMinutes = budget.Duration.TotalMinutes
        }, Options);
}
