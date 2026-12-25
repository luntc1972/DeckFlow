using System.Text;
using System.Text.Json;

namespace DeckFlow.Studio.Services.Agent;

/// <summary>Validates and reads CLI replies for Studio invocations.</summary>
internal static class AgentCliEnvelopeParser
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>Reads the expected envelope from a completed CLI invocation.</summary>
    internal static AgentCliEnvelopeParseResult Parse(AgentCliRunResult result, AgentCliInvocation invocation)
    {
        var completionProblem = result.Completion switch
        {
            AgentCliCompletion.Exited => AgentCliEnvelopeProblem.None,
            AgentCliCompletion.TimedOut => AgentCliEnvelopeProblem.TimedOut,
            AgentCliCompletion.StillRunning => AgentCliEnvelopeProblem.StillRunning,
            AgentCliCompletion.AlreadyRunning => AgentCliEnvelopeProblem.AlreadyRunning,
            _ => AgentCliEnvelopeProblem.FailedToStart
        };
        if (completionProblem != AgentCliEnvelopeProblem.None)
        {
            return new(null, completionProblem, null);
        }

        if (result.StdoutTruncated)
        {
            return new(null, AgentCliEnvelopeProblem.Truncated, null);
        }

        ReadOnlyMemory<byte> stdout = result.Stdout;
        if (stdout.Span.StartsWith(Encoding.UTF8.Preamble))
        {
            stdout = stdout[Encoding.UTF8.Preamble.Length..];
        }

        try
        {
            if (string.IsNullOrWhiteSpace(StrictUtf8.GetString(stdout.Span)))
            {
                return new(null, AgentCliEnvelopeProblem.NoOutput, "none");
            }

            using var document = JsonDocument.Parse(stdout, new JsonDocumentOptions { AllowDuplicateProperties = false });
            return ParseObject(document.RootElement, invocation);
        }
        // A JSON string with an unmatched escaped surrogate can fail during extraction.
        catch (Exception exception) when (exception is JsonException or DecoderFallbackException or InvalidOperationException)
        {
            return new(null, AgentCliEnvelopeProblem.NotJson, null);
        }
    }

    private static AgentCliEnvelopeParseResult ParseObject(JsonElement root, AgentCliInvocation invocation)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return new(null, AgentCliEnvelopeProblem.NotJson, null);
        }

        var schema = Property(root, "schemaVersion");
        if (schema.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
        {
            return new(null, AgentCliEnvelopeProblem.MissingSchemaVersion, "none");
        }

        if (schema.ValueKind != JsonValueKind.Number || !schema.TryGetInt32(out var version) || version != 1)
        {
            var raw = schema.GetRawText();
            return new(null, AgentCliEnvelopeProblem.UnsupportedSchemaVersion, raw[..Math.Min(raw.Length, 32)]);
        }

        var agent = invocation.Family == AgentCliEnvelopeFamily.Agent;
        var command = ReadString(Property(root, agent ? "command" : "tool"));
        if (command is null || !string.Equals(command, invocation.ExpectedCommand, StringComparison.Ordinal))
        {
            return new(null, AgentCliEnvelopeProblem.WrongCommand, null);
        }

        var ok = Property(root, "ok").ValueKind;
        var expectsAssignedRunId = agent && command == "init" && invocation.ExpectsAssignedRunId;
        if (expectsAssignedRunId && ok is not (JsonValueKind.True or JsonValueKind.False))
        {
            return new(null, AgentCliEnvelopeProblem.NotJson, null);
        }

        var data = Property(root, "data");
        Guid? runId = null;
        if (agent)
        {
            // The S3 spike found that “agent reject <run> <preview> -h” exits 0 with ok true
            // while rejecting nothing. Help uses an empty request and omits the run ID.
            if (Property(data, "usage").ValueKind != JsonValueKind.Undefined)
            {
                return new(null, AgentCliEnvelopeProblem.UsageResponse, null);
            }

            var run = Property(root, "runId");
            if (run.ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Null))
            {
                if (run.ValueKind != JsonValueKind.String || !run.TryGetGuid(out var id))
                {
                    return new(null, AgentCliEnvelopeProblem.WrongRunId, null);
                }

                runId = id;
            }

            if (expectsAssignedRunId
                ? ok == JsonValueKind.True && (runId is null || runId == Guid.Empty)
                : runId != invocation.RunId)
            {
                return new(null, AgentCliEnvelopeProblem.WrongRunId, null);
            }
        }

        var error = Property(root, "error");
        var warnings = Property(root, "warnings");
        var unresolvedCards = Property(error, "unresolvedCards");
        var envelope = new AgentCliEnvelope(
            invocation.Family,
            version,
            command,
            ok == JsonValueKind.True,
            runId,
            ReadString(Property(root, "previewId")),
            CloneValue(data),
            CloneValue(Property(root, "status")),
            ReadString(Property(error, "code")),
            ReadString(Property(error, "message")),
            warnings.ValueKind == JsonValueKind.Array
                ? warnings.EnumerateArray().Select(ReadString).OfType<string>().ToArray()
                : [])
        {
            UnresolvedCards = unresolvedCards.ValueKind == JsonValueKind.Array
                ? unresolvedCards.EnumerateArray().Select(ReadString).OfType<string>().ToArray()
                : []
        };
        return new(envelope, AgentCliEnvelopeProblem.None, null);
    }

    private static JsonElement Property(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) ? value : default;

    private static string? ReadString(JsonElement element) =>
        element.ValueKind == JsonValueKind.String ? element.GetString() : null;

    private static JsonElement? CloneValue(JsonElement element) =>
        element.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null ? null : element.Clone();
}
