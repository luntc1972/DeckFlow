namespace DeckFlow.Core.Commander;

/// <summary>Identifies the policy that produced a ban.</summary>
public enum CommanderBanSource
{
    /// <summary>The official Commander ruleset snapshot.</summary>
    Official,

    /// <summary>The upstream Commander legality status.</summary>
    Upstream,
}
