using System.Text.Json;
using DeckFlow.Core.Agent;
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
                    LegalityWarnings = ReadLegalityWarnings(data),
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

    private static IReadOnlyList<AgentDraftLegalityNotice> ReadLegalityWarnings(JsonElement data)
    {
        if (!data.TryGetProperty("legalityWarnings", out var warnings) || warnings.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var notices = new List<AgentDraftLegalityNotice>();
        foreach (var warning in warnings.EnumerateArray())
        {
            try
            {
                if (ReadLegalityWarning(warning) is { } notice)
                {
                    notices.Add(notice);
                }
            }
            catch (InvalidOperationException)
            {
                // An invalid JSON string must not discard the draft or its other notices.
            }
        }

        return notices.AsReadOnly();
    }

    private static AgentDraftLegalityNotice? ReadLegalityWarning(JsonElement warning)
    {
        if (warning.ValueKind != JsonValueKind.Object ||
            !warning.TryGetProperty("code", out var codeValue) || codeValue.ValueKind != JsonValueKind.String ||
            codeValue.GetString() is not { } code || string.IsNullOrWhiteSpace(code) ||
            !warning.TryGetProperty("cards", out var cards) || cards.ValueKind != JsonValueKind.Array ||
            !warning.TryGetProperty("count", out var countValue) || countValue.ValueKind != JsonValueKind.Number ||
            !countValue.TryGetInt32(out var count) || count < cards.GetArrayLength() ||
            cards.EnumerateArray().Any(card => card.ValueKind != JsonValueKind.String ||
                string.IsNullOrWhiteSpace(card.GetString())))
        {
            return null;
        }

        long? total = null;
        if (warning.TryGetProperty("total", out var totalValue))
        {
            if (totalValue.ValueKind != JsonValueKind.Number || !totalValue.TryGetInt64(out var size) || size < 0)
            {
                return null;
            }

            total = size;
        }

        if ((code == AgentDraftLegalityCodes.DeckSize && total is null) ||
            (code == AgentDraftLegalityCodes.CommanderPairNotLegal && cards.GetArrayLength() != 2) ||
            (cards.GetArrayLength() == 0 && code is AgentDraftLegalityCodes.CommanderNotEligible or AgentDraftLegalityCodes.BannedInCommander
                or AgentDraftLegalityCodes.NotLegalInCommander or AgentDraftLegalityCodes.OutsideColourIdentity or AgentDraftLegalityCodes.DuplicateCards or AgentDraftLegalityCodes.LegalityUnchecked))
        {
            return null;
        }

        return new AgentDraftLegalityNotice
        {
            Code = code,
            Cards = Array.AsReadOnly(cards.EnumerateArray().Select(card => card.GetString()!).ToArray()),
            Count = count,
            Total = total
        };
    }
}
