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
        /// <summary>Gets the maximum number of observations.</summary>
        public required int Observations { get; init; }
        /// <summary>Gets the maximum number of proposals.</summary>
        public required int Proposals { get; init; }
        /// <summary>Gets the maximum number of accepted revisions.</summary>
        public required int AcceptedRevisions { get; init; }
        /// <summary>Gets the run duration in minutes.</summary>
        public required double DurationMinutes { get; init; }
    }
}
