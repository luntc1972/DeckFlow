namespace DeckFlow.Studio.Services.Agent;

/// <summary>Builds typed CLI invocations.</summary>
/// <remarks>
/// Add command builders here in later phases. The reject builder must put "--" before the
/// rationale, as verified in research spike S3.
/// </remarks>
internal static class AgentCliCommands
{
    /// <summary>Builds the read-only invocation for the specified run's status.</summary>
    /// <exception cref="ArgumentException">The run ID or operation ID is empty.</exception>
    public static AgentCliInvocation Status(Guid runId, Guid operationId, AgentCliLimits limits)
    {
        if (runId == Guid.Empty)
        {
            throw new ArgumentException("The run ID must not be empty.", nameof(runId));
        }

        if (operationId == Guid.Empty)
        {
            throw new ArgumentException("The operation ID must not be empty.", nameof(operationId));
        }

        return new AgentCliInvocation(
            ["agent", "status", runId.ToString("D")],
            AgentCliCallKind.ReadOnly,
            AgentCliEnvelopeFamily.Agent,
            "status",
            runId,
            operationId,
            Stdin: null,
            Timeout: limits.ReadOnlyTimeout);
    }
}
