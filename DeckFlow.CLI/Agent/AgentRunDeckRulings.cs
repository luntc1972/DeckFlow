using DeckFlow.CLI.AgentTools.Rulings;
using DeckFlow.Core.Agent;

namespace DeckFlow.CLI.Agent;

/// <summary>Reads the saved card rulings that apply to a run's deck.</summary>
/// <param name="deckName">The run's deck name, if set.</param>
/// <param name="getEnvironment">Reads the rulings folder setting.</param>
/// <param name="rootProbe">Checks the configured folder's volume.</param>
/// <param name="createRulingsStore">Creates a store for a validated folder.</param>
internal sealed class AgentRunDeckRulings(
    string? deckName,
    Func<string, string?> getEnvironment,
    IAgentRunRootProbe rootProbe,
    Func<string, RulingsStore> createRulingsStore)
{
    /// <summary>Reads the named deck's rulings or returns the reason they are unavailable.</summary>
    internal AgentRunDeckRulingsResult Read()
    {
        // Why: Rulings apply by deck name, so unnamed runs need no folder or store access.
        if (deckName is null)
        {
            return AgentRunDeckRulingsResult.NotNamed;
        }

        var (folder, problem) = AgentRunDeckRulingsRules.ResolveFolder(getEnvironment, rootProbe);
        if (folder is null)
        {
            return AgentRunDeckRulingsResult.Unavailable(problem!.Value);
        }

        try
        {
            var snapshot = createRulingsStore(folder).Read();
            // Why: The waiting list and other decks are shared with runs outside this session.
            return AgentRunDeckRulingsResult.Read(snapshot.Decks.GetValueOrDefault(deckName) ?? []);
        }
        catch (Exception exception) when (AgentRunDeckRulingsRules.IsRulingsStoreFailure(exception))
        {
            return AgentRunDeckRulingsResult.Unavailable(AgentRunDeckRulingsProblem.FileCouldNotBeRead);
        }
    }
}
