using System.Text.Json;
using System.Text.Json.Serialization;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;

namespace DeckFlow.Studio.Services.Agent;

internal static class AgentStatusEnvelopeReader
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new NamedEnumConverterFactory() }
    };

    internal static AgentRunStatus? ReadStatus(AgentCliEnvelope envelope, AgentPoolMode pool, AgentProvider knowledgeSource)
    {
        if (envelope.RunId is not { } runId || envelope.Data is not { } data ||
            envelope.Status is not { } status || ReadStatusSummary(status) is not { } summary)
        {
            return null;
        }

        try
        {
            var goldfish = Field(data, "goldfish");
            Field(goldfish, "isValid");
            Field(goldfish, "rejection");

            return new AgentRunStatus
            {
                RunId = runId,
                Mode = Read<AgentMode>(Field(data, "mode")),
                Pool = pool,
                KnowledgeSource = knowledgeSource,
                Goals = ReadArray<AgentRunGoalSummary>(Field(data, "goals"), "goalIndex", "kind"),
                DecklistRevisionId = Read<Guid>(Field(data, "decklistRevisionId")),
                Decklist = ReadArray<AgentRunDeckEntry>(Field(data, "decklist"), "cardId", "name", "quantity", "zone"),
                Goldfish = Read<AgentRunGoldfishStatus>(goldfish),
                Status = summary
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    internal static AgentRunStatusSummary? ReadStatusSummary(JsonElement status)
    {
        try
        {
            var stateName = Read<string>(Field(status, "state"));
            if (!Enum.TryParse<AgentWorkbenchRunState>(stateName, out var state) || state.ToString() != stateName ||
                !Enum.IsDefined(state))
            {
                return null;
            }

            var evidence = Field(status, "evidence");
            var gates = Field(status, "unverifiedGates");
            return new AgentRunStatusSummary
            {
                State = state,
                CurrentRevisionId = Read<Guid>(Field(status, "currentRevisionId")),
                SelectedRevisionId = Field(status, "selectedRevisionId").Deserialize<Guid?>(Options),
                Deadline = Read<DateTimeOffset>(Field(status, "deadline")),
                Budget = ReadBudget(Field(status, "budget")),
                EnabledFlags = ReadArray<string>(Field(status, "enabledFlags")),
                CachedObservationCount = Read<int>(Field(evidence, "cachedObservations")),
                ObservationHealth = ReadArray<AgentWorkbenchObservationHealth>(Field(evidence, "observationHealth"),
                    "tool", "source", "status", "observedAt"),
                UnmetRequirements = ReadArray<AgentUnmetRequirement>(Field(status, "unmetRequirements"),
                    "goalIndex", "kind", "status", "reason"),
                UnverifiedGates = gates.ValueKind == JsonValueKind.Null ? null : ReadArray<AgentEvaluationGate>(gates)
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static AgentBudgetSnapshot ReadBudget(JsonElement budget)
    {
        var limits = Field(budget, "limits");
        var used = Field(budget, "used");
        var remaining = Field(budget, "remaining");
        var exhausted = ReadArray<string>(Field(budget, "exhaustedCounters"));

        AgentBudgetCounterSnapshot Counter(string field, string name) => new()
        {
            Limit = Read<int>(Field(limits, field)),
            Used = Read<int>(Field(used, field)),
            Remaining = Read<int>(Field(remaining, field)),
            Exhausted = exhausted.Contains(name)
        };

        return new AgentBudgetSnapshot
        {
            Observations = Counter("observations", nameof(AgentBudget.Observations)),
            Proposals = Counter("proposals", nameof(AgentBudget.Proposals)),
            AcceptedRevisions = Counter("acceptedRevisions", nameof(AgentBudget.AcceptedRevisions)),
            DurationLimit = Read<TimeSpan>(Field(limits, "duration")),
            DurationUsed = Read<TimeSpan>(Field(used, "duration")),
            DurationRemaining = Read<TimeSpan>(Field(remaining, "duration"))
        };
    }

    private static JsonElement Field(JsonElement value, string name) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out var field)
            ? field
            : throw new JsonException($"Missing status field '{name}'.");

    private static T Read<T>(JsonElement value) =>
        value.Deserialize<T>(Options) ?? throw new JsonException("Expected a non-null status value.");

    private static T[] ReadArray<T>(JsonElement value, params string[] requiredFields)
    {
        if (value.ValueKind != JsonValueKind.Array)
        {
            throw new JsonException("Expected a status array.");
        }

        var entries = new T[value.GetArrayLength()];
        var index = 0;
        foreach (var entry in value.EnumerateArray())
        {
            foreach (var field in requiredFields)
            {
                Field(entry, field);
            }

            entries[index++] = Read<T>(entry);
        }

        return entries;
    }

    private sealed class NamedEnumConverterFactory : JsonConverterFactory
    {
        /// <inheritdoc />
        public override bool CanConvert(Type typeToConvert) => typeToConvert.IsEnum;

        /// <inheritdoc />
        public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) =>
            (JsonConverter)Activator.CreateInstance(typeof(NamedEnumConverter<>).MakeGenericType(typeToConvert), nonPublic: true)!;
    }

    private sealed class NamedEnumConverter<T> : JsonConverter<T> where T : struct, Enum
    {
        /// <inheritdoc />
        public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.String &&
                reader.GetString()?.Trim() is { } name &&
                Enum.GetNames<T>().Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                return Enum.Parse<T>(name, ignoreCase: true);
            }

            throw new JsonException($"Expected a named {typeof(T).Name} value.");
        }

        /// <inheritdoc />
        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.ToString());
    }
}
