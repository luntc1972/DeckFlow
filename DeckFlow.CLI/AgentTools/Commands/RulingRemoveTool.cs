using System.CommandLine;
using DeckFlow.CLI.AgentTools.Dto;
using DeckFlow.CLI.AgentTools.Rulings;

namespace DeckFlow.CLI.AgentTools.Commands;

internal static class RulingRemoveTool
{
    /// <summary>Creates the local ruling-remove command.</summary>
    public static Command Create(AgentToolCommandContext context)
    {
        var command = new Command("ruling-remove", "Remove a deck ruling or a waiting ruling and its deck copies.");
        var card = new Option<string>("--card", "Card name.") { IsRequired = true };
        var scope = new Option<string>("--scope", "Removal scope: deck or all.") { IsRequired = true };
        var deckName = new Option<string?>("--deck-name", "Deck whose ruling to remove.");
        var rulingsDir = new Option<string?>("--rulings-dir", "Existing rulings folder.");
        command.AddOption(card);
        command.AddOption(scope);
        command.AddOption(deckName);
        command.AddOption(rulingsDir);

        AgentToolCommands.Configure(command, context, (parsed, _, _) => Task.FromResult(Remove(
            RulingsFolderResolver.Resolve(parsed.GetValueForOption(rulingsDir), context.GetEnv),
            parsed.GetValueForOption(card)!, parsed.GetValueForOption(scope)!, parsed.GetValueForOption(deckName))),
            requiresKnowledge: false, localOnly: true);
        return command;
    }

    private static AgentToolOutcome Remove(string rulingsFolder, string card, string scope, string? deckName)
    {
        // Why: The store treats a null deck name as an all-deck removal.
        switch (scope)
        {
            case "deck" when deckName is null:
                throw new AgentToolInputException($"{RulingRules.DeckNameRequired} {RulingRules.ChangeFailed}");
            case "all" when deckName is not null:
                throw new AgentToolInputException($"A deck name is not allowed with --scope all. {RulingRules.ChangeFailed}");
            case not ("deck" or "all"):
                throw new AgentToolInputException($"{RulingRules.InvalidScope} {RulingRules.ChangeFailed}");
        }

        var removed = new RulingsStore(rulingsFolder, TimeProvider.System).Remove(card, deckName);
        string? warning = removed.WaitingEntryExists && removed.RemovedDeckRulings.Values.Any(ruling => ruling.FromEveryDeckRuling)
            ? "The every-deck ruling for this card is still on the waiting list."
            : null;
        var data = new RulingRemoveData(rulingsFolder, removed.RemovedWaitingEntry,
            removed.RemovedDeckRulings.Keys.Order(StringComparer.Ordinal).ToArray());
        return new AgentToolOutcome(data, null, AgentToolOutcome.WarningsFrom(warning), null);
    }
}
