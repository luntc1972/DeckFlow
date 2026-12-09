using System.CommandLine;
using DeckFlow.CLI.AgentTools.Dto;
using DeckFlow.Web.Models;
using DeckFlow.Web.Services;
using Microsoft.Extensions.DependencyInjection;

namespace DeckFlow.CLI.AgentTools.Commands;

/// <summary>Builds deck-analysis packets for agents using the shared Web service.</summary>
internal static class AnalysisTool
{
    /// <summary>Creates the analysis command.</summary>
    public static Command Create(AgentToolCommandContext context)
    {
        var command = new Command("analysis", "Build a deck-analysis prompt packet.");
        var deck = new Option<string>("--deck", "Public deck URL, text file, or '-' for stdin.") { IsRequired = true };
        var bracket = new Option<string>("--bracket", "Target Commander bracket.") { IsRequired = true };
        var questions = new Option<string[]>("--question", "Analysis question identifiers.") { IsRequired = true };
        var cards = new Option<string[]>("--card", "Card names for card-specific questions.");
        var budget = new Option<string?>("--budget", "Budget upgrade amount.");
        var exportFormat = new Option<string?>("--export-format", "Decklist export format.");
        var strategyNotes = new Option<string?>("--strategy-notes", "Deck strategy notes.");
        var metaNotes = new Option<string?>("--meta-notes", "Local metagame notes.");
        var platform = new Option<string>("--ai-platform", () => "claude", "Prompt platform: chatgpt or claude.")
            .FromAmong("chatgpt", "claude");
        command.AddOption(deck);
        command.AddOption(bracket);
        command.AddOption(questions);
        command.AddOption(cards);
        command.AddOption(budget);
        command.AddOption(exportFormat);
        command.AddOption(strategyNotes);
        command.AddOption(metaNotes);
        command.AddOption(platform);
        AgentToolCommands.Configure(command, context, async (parsed, services, cancellationToken) =>
        {
            var selectedBracket = CommanderBracketCatalog.Find(parsed.GetValueForOption(bracket))
                ?? throw new AgentToolInputException($"Unknown bracket. Valid values: {string.Join(", ", CommanderBracketCatalog.Options.Select(option => option.Value))}.");
            var suppliedQuestions = parsed.GetValueForOption(questions) ?? [];
            var selectedQuestions = AnalysisQuestionCatalog.NormalizeSelections(suppliedQuestions);
            var unknownQuestions = suppliedQuestions.Select(question => question.Trim())
                .Except(selectedQuestions, StringComparer.OrdinalIgnoreCase).ToArray();
            if (unknownQuestions.Length > 0)
            {
                throw new AgentToolInputException($"Unknown question ids: {string.Join(", ", unknownQuestions)}.");
            }

            // Normalize expects the case-sensitive keys used by packet services.
            var platformKey = AiPlatform.Normalize(parsed.GetValueForOption(platform) == "chatgpt" ? "ChatGPT" : "Claude").Key;
            var input = AgentDeckInput.Parse(parsed.GetValueForOption(deck)!, context.Stdin);
            var request = new DeckAnalysisRequest
            {
                WorkflowStep = 2,
                DeckInputSource = input.Source,
                DeckUrl = input.Url ?? string.Empty,
                DeckText = input.Text ?? string.Empty,
                TargetCommanderBracket = selectedBracket.Value,
                TargetAiPlatform = platformKey,
                SelectedAnalysisQuestions = selectedQuestions.ToList(),
                CardSpecificQuestionCardNames = (parsed.GetValueForOption(cards) ?? []).ToList(),
                BudgetUpgradeAmount = parsed.GetValueForOption(budget) ?? string.Empty,
                DecklistExportFormat = parsed.GetValueForOption(exportFormat) ?? string.Empty,
                StrategyNotes = parsed.GetValueForOption(strategyNotes) ?? string.Empty,
                MetaNotes = parsed.GetValueForOption(metaNotes) ?? string.Empty,
            };
            var result = await services.GetRequiredService<IDeckAnalysisPacketService>()
                .BuildAsync(request, cancellationToken).ConfigureAwait(false);
            return Map(result);
        });
        return command;
    }

    internal static AgentToolOutcome Map(DeckAnalysisPacketResult result)
    {
        var data = new AnalysisData(result.ResolvedCommanderName, result.DecklistText ?? string.Empty,
            result.ReferenceText ?? string.Empty, result.DeckProfileSchemaJson, result.InputSummary, result.ImportWarning);
        IReadOnlyList<string> warnings = string.IsNullOrWhiteSpace(result.ImportWarning) ? [] : [result.ImportWarning];
        if (warnings.Count > 0 && string.IsNullOrWhiteSpace(result.DecklistText))
        {
            return new AgentToolOutcome(data, null, warnings, result.ImportWarning);
        }

        return new AgentToolOutcome(data, result.AnalysisPromptText, warnings, null);
    }
}
