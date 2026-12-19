using System.CommandLine;
using DeckFlow.CLI.AgentTools.Dto;
using DeckFlow.Core.Commander;
using DeckFlow.Core.Manabase;
using DeckFlow.Web.Models;
using DeckFlow.Web.Services.Manabase;
using Microsoft.Extensions.DependencyInjection;

namespace DeckFlow.CLI.AgentTools.Commands;

/// <summary>Runs mana-base analysis for agents using the shared Web service.</summary>
internal static class ManabaseTool
{
    /// <summary>Creates the manabase command.</summary>
    public static Command Create(AgentToolCommandContext context)
    {
        var command = new Command("manabase", "Analyze a deck's mana base and build a land-swap prompt packet.");
        var deck = AgentToolOptions.Deck("--deck");
        var mode = new Option<string>("--mode", () => "casual", "Analysis mode: casual, focused, or cedh.")
            .FromAmong("casual", "focused", "cedh");
        var bracket = new Option<int?>("--bracket", $"Commander bracket override: {AgentToolOptions.DescribeBracketRange(2, 5)} (otherwise auto-classified when enabled).");
        var commander = new Option<string?>("--commander", "Commander name when selection is required.");
        var deckName = new Option<string?>("--deck-name", "Deck name.");
        command.AddOption(deck);
        command.AddOption(mode);
        command.AddOption(bracket);
        command.AddOption(commander);
        command.AddOption(deckName);
        AgentToolCommands.Configure(command, context, async (parsed, services, cancellationToken) =>
        {
            var runService = services.GetRequiredService<IManabaseRunService>();
            var selectedBracket = parsed.GetValueForOption(bracket);
            if (selectedBracket is int chosenBracket && !runService.IsValidBracket(chosenBracket))
            {
                throw new AgentToolInputException("Bracket must be between 2 and 5.");
            }

            var input = AgentDeckInput.Parse(parsed.GetValueForOption(deck)!, context.Stdin);
            var request = new ManabaseRequest
            {
                DeckInputSource = input.Source,
                DeckUrl = input.Url,
                DeckText = input.Text,
                Mode = Enum.Parse<ManabaseMode>(parsed.GetValueForOption(mode)!, ignoreCase: true),
                Bracket = selectedBracket,
                SelectedCommander = parsed.GetValueForOption(commander) ?? string.Empty,
                DeckName = parsed.GetValueForOption(deckName) ?? string.Empty,
            };
            var requestedMode = request.Mode;
            var result = await runService
                .RunAsync(request, null, cancellationToken).ConfigureAwait(false);
            var ruleset = services.GetRequiredService<ICommanderRulesetProvider>().Ruleset;
            return Map(result, requestedMode, ruleset);
        });
        return command;
    }

    internal static AgentToolOutcome Map(ManabaseRunResult result, ManabaseMode requestedMode, CommanderRuleset ruleset)
    {
        var analysis = result.Analysis;
        var data = new ManabaseData(analysis.Report, analysis.Verdict, analysis.Budget, analysis.Suggestions,
            analysis.Unresolved, analysis.ImportWarning, analysis.CommanderSelectionRequired, analysis.CommanderChoices,
            result.NotAppliedOverrides, result.RequestedBracket, result.RequestedBracketSource,
            result.EffectiveMode.ToString().ToLowerInvariant())
        {
            CommanderRulesetId = ruleset.RulesetId,
            CommanderRulesetDate = ruleset.EffectiveDate,
        };
        IReadOnlyList<string> warnings = AgentToolOutcome.WarningsFrom(analysis.ImportWarning);
        if (requestedMode == ManabaseMode.Focused && !result.FocusedTierEnabled)
        {
            warnings = [.. warnings, "Focused mode is disabled; Casual mode ran instead."];
        }

        var packet = string.IsNullOrWhiteSpace(analysis.PromptSwapPrompt) ? null : analysis.PromptSwapPrompt;
        return new AgentToolOutcome(data, packet, warnings, null);
    }
}
