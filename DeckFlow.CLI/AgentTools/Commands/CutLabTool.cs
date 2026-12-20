using System.CommandLine;
using DeckFlow.CLI.AgentTools.Dto;
using DeckFlow.Core.Commander;
using DeckFlow.Core.CutLab;
using DeckFlow.Web.Models;
using DeckFlow.Web.Services.CutLab;
using Microsoft.Extensions.DependencyInjection;

namespace DeckFlow.CLI.AgentTools.Commands;

/// <summary>Runs a fresh Cut Lab analysis using the shared Web service.</summary>
internal static class CutLabTool
{
    /// <summary>Creates the cutlab command.</summary>
    public static Command Create(AgentToolCommandContext context)
    {
        var command = new Command("cutlab", "Analyze a deck's roles, floors, and initial cut proposals.");
        var deck = AgentToolOptions.Deck("--deck");
        var primaryPlan = new Option<string?>("--primary-plan", "Primary plan for the finished deck.");
        var secondaryPlan = new Option<string?>("--secondary-plan", "Secondary plan for the finished deck.");
        var bracket = new Option<int?>("--bracket", $"Commander bracket override: {AgentToolOptions.DescribeBracketRange(1, 5)}.");
        var playExperience = new Option<string?>("--play-experience", "Desired play experience.");
        var commander = new Option<string?>("--commander", "Commander name when selection is required.");
        var includeSideboard = new Option<bool>("--include-sideboard", "Include sideboard cards in the cut pool.");
        var includeMaybeboard = new Option<bool>("--include-maybeboard", "Include maybeboard cards in the cut pool.");
        command.AddOption(deck);
        command.AddOption(primaryPlan);
        command.AddOption(secondaryPlan);
        command.AddOption(bracket);
        command.AddOption(playExperience);
        command.AddOption(commander);
        command.AddOption(includeSideboard);
        command.AddOption(includeMaybeboard);
        AgentToolCommands.Configure(command, context, async (parsed, services, cancellationToken) =>
        {
            var selectedBracket = parsed.GetValueForOption(bracket);
            if (selectedBracket is < 1 or > 5)
            {
                throw new AgentToolInputException("Bracket must be between 1 and 5.");
            }

            var input = AgentDeckInput.Parse(parsed.GetValueForOption(deck)!, context.Stdin);
            var request = new CutLabRequest
            {
                DeckInputSource = input.Source,
                DeckUrl = input.Url,
                DeckText = input.Text,
                PrimaryPlan = parsed.GetValueForOption(primaryPlan) ?? string.Empty,
                SecondaryPlan = parsed.GetValueForOption(secondaryPlan) ?? string.Empty,
                Bracket = selectedBracket,
                PlayExperience = parsed.GetValueForOption(playExperience) ?? string.Empty,
                SelectedCommander = parsed.GetValueForOption(commander) ?? string.Empty,
                IncludeSideboard = parsed.GetValueForOption(includeSideboard),
                IncludeMaybeboard = parsed.GetValueForOption(includeMaybeboard),
            };
            var result = await services.GetRequiredService<ICutLabPageService>()
                .ProcessAsync(request, cancellationToken).ConfigureAwait(false);
            var ruleset = services.GetRequiredService<ICommanderRulesetProvider>().Ruleset;
            return Map(result, ruleset);
        });
        return command;
    }

    internal static AgentToolOutcome Map(CutLabProcessResult result, CommanderRuleset ruleset)
    {
        if (!string.IsNullOrWhiteSpace(result.ErrorMessage))
        {
            return new AgentToolOutcome(null, null, result.Warnings, result.ErrorMessage);
        }

        if (!result.HasResult && !result.CommanderSelectionRequired)
        {
            return new AgentToolOutcome(null, null, result.Warnings, "no analysis produced");
        }

        var data = new CutLabData(result.DeckName, result.CardCount, result.BoardCounts, result.IsLegal,
            result.BannedCardsPresent, result.CommanderSelectionRequired, result.CommanderChoices,
            result.RoleAssignmentsByCardName, result.ResolvedFloors, result.Findings, result.RoundPlan,
            result.InitialProposalDeltas, result.Warnings)
        {
            CommanderRulesetId = ruleset.RulesetId,
            CommanderRulesetDate = ruleset.EffectiveDate,
        };
        return new AgentToolOutcome(data, null, result.Warnings, null);
    }
}
