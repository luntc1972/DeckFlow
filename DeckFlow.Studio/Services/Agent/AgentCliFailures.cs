using System.Text.RegularExpressions;
using DeckFlow.Core.Agent;

namespace DeckFlow.Studio.Services.Agent;

/// <summary>Maps CLI diagnostics to failure details suitable for display in Studio.</summary>
internal static class AgentCliFailures
{
    private static readonly Regex ErrorCodePattern = new(
        @"\A[A-Za-z][A-Za-z0-9-]{0,63}\z", RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromMilliseconds(200));

    /// <summary>Creates a failure from a run and its parsed and mapped outcomes.</summary>
    internal static AgentCliFailure Create(
        AgentCliInvocation invocation,
        AgentCliRunResult run,
        AgentCliEnvelopeParseResult parse,
        AgentCliMappedOutcome outcome,
        string? runRoot)
    {
        var receivedSchemaVersion = parse.ReceivedSchemaVersion;
        // The parser retains at most 32 characters, which can cut through a key file path.
        if ((invocation.HasOwnerText && parse.Problem == AgentCliEnvelopeProblem.UnsupportedSchemaVersion &&
                receivedSchemaVersion is not null) ||
            (!string.IsNullOrWhiteSpace(invocation.ApiKeyFile) && receivedSchemaVersion is { Length: >= 32 }))
        {
            receivedSchemaVersion = "<redacted>";
        }

        var sentence = (run.Completion, parse.Problem) switch
        {
            (AgentCliCompletion.FailedToStart, _) => run.StartProblem ?? "Studio could not start the DeckFlow CLI.",
            (AgentCliCompletion.TimedOut, _) => "The agent request timed out.",
            (AgentCliCompletion.StillRunning, _) when invocation.ExpectedCommand == "init"
                => "Studio is still initializing a run.",
            (AgentCliCompletion.AlreadyRunning, _) when invocation.ExpectedCommand == "init"
                => "Studio is already initializing a run.",
            (AgentCliCompletion.StillRunning, _) => "The agent operation is still running.",
            (AgentCliCompletion.AlreadyRunning, _) => "An agent operation is already running for this run.",
            (_, AgentCliEnvelopeProblem.MissingSchemaVersion or AgentCliEnvelopeProblem.UnsupportedSchemaVersion or
                AgentCliEnvelopeProblem.NoOutput or AgentCliEnvelopeProblem.NotJson) =>
                AgentCliErrorText.SchemaMismatch(receivedSchemaVersion is { } received
                    ? AgentCliErrorText.Scrub(received, runRoot, invocation.ApiKeyFile)
                    : null, run.CliPath),
            (_, AgentCliEnvelopeProblem.Truncated) => "The agent CLI response was too large to read.",
            (_, AgentCliEnvelopeProblem.WrongCommand or AgentCliEnvelopeProblem.WrongRunId or
                AgentCliEnvelopeProblem.UsageResponse) => "The agent CLI answered a different request; nothing was assumed.",
            _ => AgentCliErrorText.Sentence(outcome.Outcome, outcome.ErrorCode)
        };

        var envelope = parse.Envelope;
        sentence = AgentCliErrorText.RedactKeyFile(sentence, invocation.ApiKeyFile);
        var errorCode = CliErrorCodeOf(parse, invocation);
        var message = invocation.HasOwnerText ? string.Empty :
            AgentCliErrorText.Scrub(envelope?.ErrorMessage, runRoot, invocation.ApiKeyFile);
        return new AgentCliFailure(sentence, errorCode, invocation.OperationId,
        [
            Detail("Command", invocation.ExpectedCommand),
            Detail("Completion", run.Completion.ToString()),
            Detail("Exit code", run.ExitCode?.ToString()),
            Detail("Schema version", envelope?.SchemaVersion.ToString() ?? receivedSchemaVersion),
            new("Error code", AgentCliErrorText.Scrub(errorCode, runRoot)),
            new("Message", message == sentence ? string.Empty : message),
            Detail("Warnings", invocation.HasOwnerText || envelope is null ? null : string.Join("\n", envelope.Warnings))
        ])
        {
            UnresolvedCards = !invocation.HasOwnerText && outcome.ErrorCode == AgentErrorCode.UnresolvedCards && envelope is not null
                ? envelope.UnresolvedCards.Select(name => AgentCliErrorText.Scrub(name, runRoot, invocation.ApiKeyFile)).ToArray()
                : []
        };

        AgentCliFailureDetail Detail(string label, string? value) =>
            new(label, AgentCliErrorText.Scrub(value, runRoot, invocation.ApiKeyFile));
    }

    /// <summary>Returns the envelope code if it matches the display and logging contract.</summary>
    internal static string CliErrorCodeOf(AgentCliEnvelopeParseResult parse, AgentCliInvocation invocation) =>
        parse.Envelope?.ErrorCode is { Length: > 0 and <= 64 } code &&
        !AgentCliErrorText.ContainsKeyFile(code, invocation.ApiKeyFile) &&
        ErrorCodePattern.IsMatch(code) &&
        (!invocation.HasOwnerText || code is "MalformedInput" or "ExecutionFailure" ||
            Enum.IsDefined(typeof(AgentErrorCode), code)) ? code : "none";
}
