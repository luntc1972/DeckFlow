namespace DeckFlow.Core.Commander;

/// <summary>Resolves Commander bans against a ruleset snapshot and the upstream Commander status.</summary>
public sealed class CommanderBanResolver
{
    private static readonly Lazy<CommanderBanResolver> Embedded = new(() => new CommanderBanResolver());
    private static readonly CommanderBanResult OfficialBan = new(CommanderBanStatus.Banned, CommanderBanSource.Official);
    private static readonly CommanderBanResult UpstreamBan = new(CommanderBanStatus.Banned, CommanderBanSource.Upstream);
    private static readonly CommanderBanResult Legal = new(CommanderBanStatus.Legal);
    private static readonly CommanderBanResult Defer = new(CommanderBanStatus.Defer);

    private readonly CommanderBanRuleset _ruleset;

    /// <summary>Gets the shared resolver for the embedded snapshot.</summary>
    public static CommanderBanResolver Default => Embedded.Value;

    /// <summary>Creates a resolver for the embedded snapshot.</summary>
    public CommanderBanResolver() : this(CommanderBanRuleset.LoadEmbedded())
    {
    }

    /// <summary>Creates a resolver for a supplied, validated snapshot.</summary>
    /// <param name="ruleset">The ban ruleset to apply.</param>
    public CommanderBanResolver(CommanderBanRuleset ruleset)
    {
        ArgumentNullException.ThrowIfNull(ruleset);
        _ruleset = ruleset;
    }

    /// <summary>Resolves a card's ban status and identifies the source of any ban.</summary>
    /// <param name="cardName">The card name to look up.</param>
    /// <param name="placement">The card's placement, when known.</param>
    /// <param name="upstreamCommanderStatus">The raw upstream Commander status, when known.</param>
    /// <returns>The ban decision, an explicit legal override, or a decision to defer to the caller.</returns>
    public CommanderBanResult Resolve(string cardName, CommanderCardPlacement? placement = null,
        string? upstreamCommanderStatus = null)
    {
        var upstreamBanned = string.Equals(upstreamCommanderStatus, CommanderLegalityStatus.Banned, StringComparison.OrdinalIgnoreCase);

        return _ruleset.FindEntry(cardName) switch
        {
            CommanderBanRuleset.BanEntry.CompanionOnly when placement == CommanderCardPlacement.Companion => OfficialBan,
            CommanderBanRuleset.BanEntry.CompanionOnly => upstreamBanned ? Legal : Defer,
            CommanderBanRuleset.BanEntry.NamedBan => OfficialBan,
            CommanderBanRuleset.BanEntry.UnbanOverride => upstreamBanned ? Legal : Defer,
            _ => upstreamBanned ? UpstreamBan : Defer,
        };
    }
}
