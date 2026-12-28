using System.CommandLine;
using DeckFlow.CLI.AgentTools.Dto;
using DeckFlow.CLI.AgentTools.Rulings;
using DeckFlow.Core.Integration;
using Microsoft.Extensions.DependencyInjection;

namespace DeckFlow.CLI.AgentTools.Commands;

internal static class RulingSaveTool
{
    /// <summary>Creates the local ruling-save command.</summary>
    public static Command Create(AgentToolCommandContext context)
    {
        var command = new Command("ruling-save", "Save a deck ruling or suggest a ruling for every deck.");
        var card = new Option<string>("--card", "Card name.") { IsRequired = true };
        var add = new Option<string[]>("--add", "Role to add. Repeat for additional roles.");
        var remove = new Option<string[]>("--remove", "Role to remove. Repeat for additional roles.");
        var reason = new Option<string>("--reason", "One-line reason for the ruling.") { IsRequired = true };
        var scope = new Option<string>("--scope", "Ruling scope: deck or all.") { IsRequired = true };
        var deckName = new Option<string?>("--deck-name", "Deck to receive the ruling.");
        var rulingsDir = new Option<string?>("--rulings-dir", "Existing rulings folder.");
        command.AddOption(card);
        command.AddOption(add);
        command.AddOption(remove);
        command.AddOption(reason);
        command.AddOption(scope);
        command.AddOption(deckName);
        command.AddOption(rulingsDir);

        AgentToolCommands.Configure(command, context, (parsed, services, cancellationToken) => SaveAsync(
            RulingsFolderResolver.Resolve(parsed.GetValueForOption(rulingsDir), context.GetEnv),
            parsed.GetValueForOption(card)!, parsed.GetValueForOption(add) ?? [], parsed.GetValueForOption(remove) ?? [],
            parsed.GetValueForOption(reason)!, parsed.GetValueForOption(scope)!, parsed.GetValueForOption(deckName),
            services, cancellationToken), requiresKnowledge: false, localOnly: true);
        return command;
    }

    private static async Task<AgentToolOutcome> SaveAsync(string rulingsFolder, string typedName,
        IReadOnlyList<string> add, IReadOnlyList<string> remove, string reason, string scope, string? deckName,
        IServiceProvider services, CancellationToken cancellationToken = default)
    {
        RulingRules.RequireValidRuling(typedName, add, remove, reason, RulingRules.SaveFailed);

        bool saveToWaitingList = scope switch
        {
            "all" => true,
            "deck" => false,
            _ => throw new AgentToolInputException($"{RulingRules.InvalidScope} {RulingRules.SaveFailed}")
        };
        deckName = RulingRules.DeckNameForSave(deckName, saveToWaitingList, RulingRules.SaveFailed);

        typedName = typedName.Trim();
        var warnings = new List<string>();
        var resolver = services.GetRequiredService<ICanonicalCardNameResolver>();
        IReadOnlyDictionary<string, string>? resolvedNames = null;
        try
        {
            resolvedNames = await resolver.ResolveCanonicalNamesAsync([typedName], cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Why: An unavailable name check should still let the user save a ruling.
            warnings.Add("Scryfall could not be reached, so the card name was not checked.");
        }

        string name = typedName;
        bool nameChecked = resolvedNames is not null;
        if (resolvedNames is not null)
        {
            // Why: An authoritative miss cannot safely be saved as a card ruling.
            if (!resolvedNames.TryGetValue(typedName, out string? canonicalName))
            {
                throw new AgentToolInputException($"No card named '{typedName}' was found on Scryfall. {RulingRules.SaveFailed}");
            }

            name = canonicalName.Trim();
        }

        var ruling = RulingRules.NormalizeRuling(new RulingException
        {
            Name = name,
            Add = add,
            Remove = remove,
            Reason = reason
        });
        cancellationToken.ThrowIfCancellationRequested();
        var store = new RulingsStore(rulingsFolder, TimeProvider.System);
        var saved = store.Save(ruling, saveToWaitingList, deckName, nameChecked);

        if (saved.DecksWithEarlierCopy.Count > 0)
        {
            warnings.Add($"These decks still hold the earlier version of this ruling: {string.Join(", ", saved.DecksWithEarlierCopy)}. Save it again with --deck-name to update a deck.");
        }
        else if (deckName is null)
        {
            warnings.Add("No deck name was given, so this ruling will not affect any deck until it is made live.");
        }

        if (saveToWaitingList && RulingRules.CanRestoreRole(add, remove))
        {
            warnings.Add("Once live, Cut Lab can add this role back in decks where its whole-deck checks apply, so the live result can differ from what this deck shows now.");
        }

        var data = new RulingSaveData(ruling.Name, nameChecked, ruling.Add, ruling.Remove, ruling.Reason, scope, deckName,
            rulingsFolder, saveToWaitingList, deckName is not null, saved.ReplacedWaitingEntry, saved.ReplacedDeckRuling,
            saved.FirstRulingForDeck, saved.DecksWithEarlierCopy);
        return new AgentToolOutcome(data, null, warnings, null);
    }
}
