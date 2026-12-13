using DeckFlow.Core.Agent;

namespace DeckFlow.CLI.Agent;

internal sealed class AgentCommandException(string message, AgentErrorCode? code = null) : Exception(message)
{
    internal AgentErrorCode? Code { get; } = code;

    internal static T Require<T>(AgentRunStoreResult<T> result)
    {
        if (result.Error is { } error)
        {
            throw new AgentCommandException(result.Diagnostic ?? error.ToString(), error);
        }

        return result.Value!;
    }
}
