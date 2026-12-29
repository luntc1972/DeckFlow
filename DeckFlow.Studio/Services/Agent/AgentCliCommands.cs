using System.Text;
using DeckFlow.Core.Agent.Workbench;

namespace DeckFlow.Studio.Services.Agent;

/// <summary>Builds typed CLI invocations.</summary>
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

        RequireOperationId(operationId);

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
        RequireAbsolutePath(specPath, "The init spec path must be absolute.", nameof(specPath));

        RequireAbsolutePath(budgetPath, "The init budget path must be absolute.", nameof(budgetPath));

        RequireOperationId(operationId);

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
        RequireAbsolutePath(outputPath, "The draft output path must be absolute.", nameof(outputPath));

        RequireOperationId(operationId);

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

    /// <summary>Builds the mutating invocation that applies the specified preview content.</summary>
    public static AgentCliInvocation Apply(Guid runId, string previewId, string previewHash, Guid operationId)
    {
        RequireDecisionInputs(runId, previewId, previewHash, operationId);

        return new AgentCliInvocation(
            ["agent", "apply", runId.ToString("D"), previewId, "--expected-preview-hash", previewHash],
            AgentCliCallKind.Mutating,
            AgentCliEnvelopeFamily.Agent,
            "apply",
            runId,
            operationId,
            Stdin: null,
            Timeout: null);
    }

    /// <summary>Builds the mutating invocation that rejects the specified preview content with a literal reason.</summary>
    public static AgentCliInvocation Reject(Guid runId, string previewId, string previewHash, string reason, Guid operationId)
    {
        RequireDecisionInputs(runId, previewId, previewHash, operationId);

        return new AgentCliInvocation(
            ["agent", "reject", runId.ToString("D"), previewId, "--expected-preview-hash", previewHash, "--", reason],
            AgentCliCallKind.Mutating,
            AgentCliEnvelopeFamily.Agent,
            "reject",
            runId,
            operationId,
            Stdin: null,
            Timeout: null);
    }

    private static void RequireDecisionInputs(Guid runId, string previewId, string previewHash, Guid operationId)
    {
        if (runId == Guid.Empty)
        {
            throw new ArgumentException("The run ID must not be empty.", nameof(runId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(previewId);
        ArgumentException.ThrowIfNullOrWhiteSpace(previewHash);
        RequireOperationId(operationId);
    }

    private static void RequireOperationId(Guid operationId)
    {
        if (operationId == Guid.Empty)
        {
            throw new ArgumentException("The operation ID must not be empty.", nameof(operationId));
        }
    }

    private static void RequireAbsolutePath(string path, string message, string paramName)
    {
        if (!Path.IsPathFullyQualified(path))
        {
            throw new ArgumentException(message, paramName);
        }
    }
}
