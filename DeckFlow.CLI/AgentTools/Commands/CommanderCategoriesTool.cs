using System.CommandLine;
using DeckFlow.CLI.AgentTools.Dto;
using DeckFlow.Web.Services;
using Microsoft.Extensions.DependencyInjection;

namespace DeckFlow.CLI.AgentTools.Commands;

/// <summary>Exposes commander category knowledge as structured agent output.</summary>
internal static class CommanderCategoriesTool
{
    /// <summary>Creates the commander-categories command.</summary>
    public static Command Create(AgentToolCommandContext context)
    {
        var command = new Command("commander-categories", "Look up category knowledge for a commander.");
        var commander = new Option<string>("--commander", "Commander name.") { IsRequired = true };
        command.AddOption(commander);
        AgentToolCommands.Configure(command, context, async (parsed, services, cancellationToken) =>
        {
            var result = await services.GetRequiredService<ICommanderCategoryService>()
                .LookupAsync(parsed.GetValueForOption(commander)!, cancellationToken).ConfigureAwait(false);
            return Map(result);
        });
        return command;
    }

    internal static AgentToolOutcome Map(CommanderCategoryResult result) => new(
        new CommanderCategoriesData(result.CommanderName,
            result.Rows.Select(row => new CategoryKnowledgeRowData(row.Category, row.CardName, row.Count, row.DeckCount)).ToArray(),
            result.Summaries.Select(row => new CommanderCategorySummaryData(row.Category, row.Count, row.DeckCount, row.DeckShare)).ToArray(),
            result.HarvestedDeckCount, CardDeckTotalsData.From(result.CardDeckTotals)),
        null, [], null);
}
