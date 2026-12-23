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
        if (value is not null && (value.SchemaVersion != 1 || HasNullEntries(value)))
        {
            throw new JsonException("The run spec contains an unsupported version or a null in a non-nullable member.");
        }

        return value;
    }

    private static bool HasNullEntries(AgentWorkbenchRunSpec spec)
    {
        static bool HasNull<T>(IEnumerable<T> entries, Func<T, bool>? hasNullChildren = null) where T : class =>
            entries.Any(entry => entry is null || hasNullChildren?.Invoke(entry) == true);

        return HasNull(spec.Commanders)
            || HasNull(spec.InitialDeck)
            || HasNull(spec.ApprovedPool)
            || HasNull(spec.Goals)
            || HasNull(spec.CardIntents, intent => HasNull(intent.Roles))
            || HasNull(spec.Providers, provider => HasNull(provider.ApprovedLocalPaths))
            || HasNull(spec.CandidateBoards ?? [])
            || HasNull(spec.Constraints.LockedCards)
            || HasNull(spec.Constraints.LegalQuantityExceptions)
            || HasNull(spec.Constraints.RequiredPackages, package =>
                HasNull(package.Cards) || HasNull(package.RequiredConditions))
            || HasNull(spec.CanonicalCards.Values, card => HasNull(card.Categories ?? []))
            || HasNull(spec.ToolSettings.Parameters.Values);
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
