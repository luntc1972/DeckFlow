namespace DeckFlow.Studio.Services.Agent;

/// <summary>Describes a single typed CLI invocation.</summary>
/// <param name="Arguments">The ordered arguments passed directly to the CLI.</param>
/// <param name="Kind">The timeout classification.</param>
/// <param name="Family">The expected response envelope family.</param>
/// <param name="ExpectedCommand">The command name expected in the response.</param>
/// <param name="RunId">The associated run, if any.</param>
/// <param name="OperationId">The identifier for this operation.</param>
/// <param name="Stdin">The bytes to write to standard input, if any.</param>
/// <param name="Timeout">The deadline interval, if any.</param>
internal sealed record AgentCliInvocation(
    IReadOnlyList<string> Arguments,
    AgentCliCallKind Kind,
    AgentCliEnvelopeFamily Family,
    string ExpectedCommand,
    Guid? RunId,
    Guid OperationId,
    byte[]? Stdin,
    TimeSpan? Timeout)
{
    /// <summary>Whether init is expected to assign the run ID in its reply.</summary>
    public bool ExpectsAssignedRunId { get; init; }

    /// <summary>Gets the optional key file path for CLI init.</summary>
    public string? ApiKeyFile { get; init; }

    /// <summary>Whether a separate argument marks the start of owner text.</summary>
    internal bool HasOwnerText => Arguments.Contains("--");
}
