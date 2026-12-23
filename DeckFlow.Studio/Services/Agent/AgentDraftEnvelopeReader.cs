using System.Text.Json;
using DeckFlow.Core.Agent.Workbench;

namespace DeckFlow.Studio.Services.Agent;

/// <summary>Reads a run-spec draft from the CLI reply data.</summary>
internal static class AgentDraftEnvelopeReader
{
    /// <summary>Returns the draft if the reply contains a readable spec.</summary>
    internal static AgentRunSpecDraft? Read(AgentCliEnvelope envelope, out bool missingSpec)
    {
        missingSpec = true;
        if (envelope.Data is not { ValueKind: JsonValueKind.Object } data ||
            !data.TryGetProperty("spec", out var spec))
        {
            return null;
        }

        missingSpec = false;
        try
        {
            return AgentWorkbenchSpecJson.ReadSpec(spec) is { } value
                ? new AgentRunSpecDraft
                {
                    Spec = value,
                    Warnings = envelope.Warnings,
                    OwnerSettings = data.TryGetProperty("ownerSettings", out var settings) &&
                        settings.ValueKind == JsonValueKind.Array
                        ? settings.EnumerateArray().Where(item => item.ValueKind == JsonValueKind.String)
                            .Select(item => item.GetString()!).ToArray()
                        : []
                }
                : null;
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            return null;
        }
    }
}
