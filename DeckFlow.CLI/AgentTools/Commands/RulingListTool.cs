using System.CommandLine;
using DeckFlow.CLI.AgentTools.Dto;
using DeckFlow.CLI.AgentTools.Rulings;

namespace DeckFlow.CLI.AgentTools.Commands;

internal static class RulingListTool
{
    /// <summary>Creates the local ruling-list command.</summary>
    public static Command Create(AgentToolCommandContext context)
    {
        var command = new Command("ruling-list", "List waiting rulings and decks with saved rulings.");
        var deckName = new Option<string?>("--deck-name", "Deck whose rulings to include.");
        var rulingsDir = new Option<string?>("--rulings-dir", "Existing rulings folder.");
        command.AddOption(deckName);
        command.AddOption(rulingsDir);

        AgentToolCommands.Configure(command, context, (parsed, _, _) => Task.FromResult(List(
            RulingsFolderResolver.Resolve(parsed.GetValueForOption(rulingsDir), context.GetEnv),
            parsed.GetValueForOption(deckName))), requiresKnowledge: false, localOnly: true);
        return command;
    }

    private static AgentToolOutcome List(string rulingsFolder, string? deckName)
    {
        string? deckKey = deckName is null ? null : RulingRules.NormalizeDeckName(deckName, RulingRules.ChangeFailed);
        var snapshot = new RulingsStore(rulingsFolder, TimeProvider.System).Read();
        IReadOnlyList<DeckRuling>? deckRulings = null;
        string? warning = null;

        // Why: An explicit deck request includes an empty list when the deck has no rulings.
        if (deckKey is not null && !snapshot.Decks.TryGetValue(deckKey, out deckRulings))
        {
            deckRulings = [];
            warning = $"No rulings are saved for deck '{deckName}'.";
        }

        var data = new RulingListData(rulingsFolder, snapshot.Suggestions,
            snapshot.Decks.Keys.Order(StringComparer.Ordinal).ToArray(), deckRulings);
        return new AgentToolOutcome(data, null, AgentToolOutcome.WarningsFrom(warning), null);
    }
}
