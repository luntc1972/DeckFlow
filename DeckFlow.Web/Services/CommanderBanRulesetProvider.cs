using DeckFlow.Core.Commander;

namespace DeckFlow.Web.Services;

/// <summary>Exposes the named and companion-only entries in a Commander ban ruleset.</summary>
/// <param name="ruleset">The authoritative Commander ruleset.</param>
public sealed class CommanderBanRulesetProvider(CommanderBanRuleset ruleset)
{
    internal static CommanderBanRulesetProvider Default { get; } = new(CommanderBanRuleset.LoadEmbedded());

    /// <summary>Gets the names of cards banned in Commander.</summary>
    public IReadOnlyList<string> NamedBans => ruleset.NamedBans;

    /// <summary>Gets the names of cards banned only when played as companions.</summary>
    public IReadOnlyList<string> CompanionOnly => ruleset.CompanionOnly;
}
