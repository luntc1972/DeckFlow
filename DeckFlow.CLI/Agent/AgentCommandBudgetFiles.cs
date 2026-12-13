using System.Security.Cryptography;
using DeckFlow.Core.Agent;

namespace DeckFlow.CLI.Agent;

internal sealed class AgentCommandBudgetFiles : IAgentUserBudgetFiles
{
    /// <inheritdoc />
    public AgentUserBudgetFile? Read(string path)
    {
        byte[] bytes;
        try
        {
            bytes = AgentCommandJson.ReadFile(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException
            or NotSupportedException)
        {
            return null;
        }

        var budget = AgentCommandJson.Parse<BudgetFile>(bytes);
        if (!double.IsFinite(budget.DurationMinutes) || Math.Abs(budget.DurationMinutes) >= TimeSpan.MaxValue.TotalMinutes)
        {
            throw new AgentCommandException("Budget durationMinutes is outside the supported range.", AgentErrorCode.InvalidUserBudget);
        }

        return new AgentUserBudgetFile
        {
            Limits = new AgentBudget
            {
                Observations = budget.Observations,
                Proposals = budget.Proposals,
                AcceptedRevisions = budget.AcceptedRevisions,
                Duration = TimeSpan.FromMinutes(budget.DurationMinutes)
            },
            ContentHash = Convert.ToHexStringLower(SHA256.HashData(bytes))
        };
    }

    private sealed record BudgetFile
    {
        public required int Observations { get; init; }
        public required int Proposals { get; init; }
        public required int AcceptedRevisions { get; init; }
        public required double DurationMinutes { get; init; }
    }
}
