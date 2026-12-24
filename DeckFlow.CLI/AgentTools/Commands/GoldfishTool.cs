using System.CommandLine;
using DeckFlow.CLI.AgentTools.Dto;
using DeckFlow.Core.Goldfish;
using DeckFlow.Web.Models;
using DeckFlow.Web.Services.Goldfish;
using Microsoft.Extensions.DependencyInjection;

namespace DeckFlow.CLI.AgentTools.Commands;

internal static class GoldfishTool
{
    /// <summary>Creates the Commander goldfish command.</summary>
    public static Command Create(AgentToolCommandContext context)
    {
        var defaults = new GoldfishOptions();
        var command = new Command("goldfish", "Simulate a Commander deck against three opponents at each requested bracket.");
        var deck = AgentToolOptions.Deck();
        var bracket = new Option<int[]>("--bracket", "Bracket 3, 4, or 5. Repeat to compare brackets (default: all three).");
        var games = new Option<int>("--games", () => defaults.Games, "Games per bracket (100–20,000).");
        var seed = new Option<int>("--seed", () => defaults.Seed, "Seed for repeatable runs.");
        var commander = new Option<string?>("--commander", "Override the commander with the name of a card in the deck.");
        command.AddOption(deck);
        command.AddOption(bracket);
        command.AddOption(games);
        command.AddOption(seed);
        command.AddOption(commander);

        AgentToolCommands.Configure(command, context, async (parsed, services, cancellationToken) =>
        {
            int[] brackets = parsed.GetValueForOption(bracket) ?? [];
            if (brackets.Any(value => value is < 3 or > 5))
            {
                throw new AgentToolInputException("Goldfish brackets must be between 3 and 5.");
            }

            int gameCount = parsed.GetValueForOption(games);
            if (gameCount is < 100 or > 20_000)
            {
                throw new AgentToolInputException("Goldfish games must be between 100 and 20,000.");
            }

            var options = new GoldfishOptions
            {
                Brackets = brackets.Length == 0 ? defaults.Brackets : brackets.Distinct().ToArray(),
                Games = gameCount,
                Seed = parsed.GetValueForOption(seed),
            };
            var input = AgentDeckInput.Parse(parsed.GetValueForOption(deck)!, context.Stdin);
            var deckSource = input.Source == DeckInputSource.PublicUrl ? input.Url : input.Text;
            var result = await services.GetRequiredService<IGoldfishPodService>()
                .RunAsync(deckSource, options, parsed.GetValueForOption(commander), cancellationToken)
                .ConfigureAwait(false);

            return new AgentToolOutcome(new GoldfishData(result.Report, result.SkippedCombos),
                GoldfishReportText.Format(result.Report, result.SkippedCombos), result.Warnings, null);
        }, requiresKnowledge: false);
        return command;
    }
}
