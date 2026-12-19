namespace DeckFlow.Core.Commander;

/// <summary>Provides the Commander ruleset snapshot to a caller.</summary>
public interface ICommanderRulesetProvider
{
    /// <summary>Gets the active ruleset snapshot.</summary>
    CommanderRuleset Ruleset { get; }
}
