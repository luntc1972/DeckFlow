using System.Text;
using DeckFlow.Core.Agent.Workbench;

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

    /// <summary>Builds the mutating invocation that creates a run from its input files.</summary>
    public static AgentCliInvocation Init(
        string specPath, string budgetPath, Guid operationId, AgentCliLimits limits, string? apiKeyFile = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(specPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(budgetPath);
        if (!Path.IsPathFullyQualified(specPath))
        {
            throw new ArgumentException("The init spec path must be absolute.", nameof(specPath));
        }

        if (!Path.IsPathFullyQualified(budgetPath))
        {
            throw new ArgumentException("The init budget path must be absolute.", nameof(budgetPath));
        }

        if (operationId == Guid.Empty)
        {
            throw new ArgumentException("The operation ID must not be empty.", nameof(operationId));
        }

        return new AgentCliInvocation(
            ["agent", "init", specPath, budgetPath],
            AgentCliCallKind.Mutating,
            AgentCliEnvelopeFamily.Agent,
            "init",
            RunId: null,
            operationId,
            Stdin: null,
            Timeout: null)
        {
            ExpectsAssignedRunId = true,
            ApiKeyFile = apiKeyFile
        };
    }

    /// <summary>Builds a read-only draft invocation for a validated deck source.</summary>
    public static AgentCliInvocation DraftRunSpec(
        AgentDraftRunSpecRequest request, string outputPath, Guid operationId, AgentCliLimits limits)
    {
        if (request.Validate() is { } problem)
        {
            throw new ArgumentException(problem, nameof(request));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        if (!Path.IsPathFullyQualified(outputPath))
        {
            throw new ArgumentException("The draft output path must be absolute.", nameof(outputPath));
        }

        if (operationId == Guid.Empty)
        {
            throw new ArgumentException("The operation ID must not be empty.", nameof(operationId));
        }

        var isUrl = request.SourceKind == AgentDraftDeckSourceKind.Url;
        return new AgentCliInvocation(
            ["tool", "draft-run-spec", "--deck", isUrl ? request.Source : "-", "--output", outputPath, "--include-spec"],
            AgentCliCallKind.ReadOnly,
            AgentCliEnvelopeFamily.Tool,
            "draft-run-spec",
            RunId: null,
            operationId,
            Stdin: isUrl ? null : Encoding.UTF8.GetBytes(request.Source),
            Timeout: limits.DraftTimeout);
    }
}
