namespace DeckFlow.Core.Commander;

/// <summary>Provides the process-wide Commander ruleset embedded in Core.</summary>
public sealed class EmbeddedCommanderRulesetProvider : ICommanderRulesetProvider
{
    /// <inheritdoc />
    public CommanderRuleset Ruleset => CommanderRuleset.LoadEmbedded();
}
