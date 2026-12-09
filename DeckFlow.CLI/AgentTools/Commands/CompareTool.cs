using System.CommandLine;
using DeckFlow.CLI.AgentTools.Dto;
using DeckFlow.Web.Models;
using DeckFlow.Web.Services;
using Microsoft.Extensions.DependencyInjection;

namespace DeckFlow.CLI.AgentTools.Commands;

/// <summary>Builds deck-comparison packets for agents using the shared Web service.</summary>
internal static class CompareTool
{
    /// <summary>Creates the compare command.</summary>
    public static Command Create(AgentToolCommandContext context)
    {
        var command = new Command("compare", "Build a deck-comparison prompt packet.");
        var deckA = new Option<string>("--deck-a", "Public deck URL, text file, or '-' for stdin.") { IsRequired = true };
        var deckB = new Option<string>("--deck-b", "Public deck URL, text file, or '-' for stdin.") { IsRequired = true };
        var bracketA = new Option<string>("--bracket-a", "Deck A Commander bracket.") { IsRequired = true };
        var bracketB = new Option<string>("--bracket-b", "Deck B Commander bracket.") { IsRequired = true };
        var nameA = new Option<string?>("--deck-a-name", "Deck A name.");
        var nameB = new Option<string?>("--deck-b-name", "Deck B name.");
        var platform = new Option<string>("--ai-platform", () => "claude", "Prompt platform: chatgpt or claude.")
            .FromAmong("chatgpt", "claude");
        command.AddOption(deckA);
        command.AddOption(deckB);
        command.AddOption(bracketA);
        command.AddOption(bracketB);
        command.AddOption(nameA);
        command.AddOption(nameB);
        command.AddOption(platform);
        AgentToolCommands.Configure(command, context, async (parsed, services, cancellationToken) =>
        {
            var selectedBracketA = CommanderBracketCatalog.Find(parsed.GetValueForOption(bracketA))
                ?? throw new AgentToolInputException($"Unknown bracket. Valid values: {string.Join(", ", CommanderBracketCatalog.Options.Select(option => option.Value))}.");
            var selectedBracketB = CommanderBracketCatalog.Find(parsed.GetValueForOption(bracketB))
                ?? throw new AgentToolInputException($"Unknown bracket. Valid values: {string.Join(", ", CommanderBracketCatalog.Options.Select(option => option.Value))}.");
            var valueA = parsed.GetValueForOption(deckA)!;
            var valueB = parsed.GetValueForOption(deckB)!;
            if (valueA == "-" && valueB == "-")
            {
                throw new AgentToolInputException("Only one of --deck-a and --deck-b may read stdin ('-').");
            }

            var inputA = AgentDeckInput.Parse(valueA, context.Stdin);
            var inputB = AgentDeckInput.Parse(valueB, context.Stdin);
            var platformKey = AiPlatform.Normalize(parsed.GetValueForOption(platform) == "chatgpt" ? "ChatGPT" : "Claude").Key;
            var request = new DeckComparisonRequest
            {
                DeckAInputSource = inputA.Source,
                DeckAUrl = inputA.Url ?? string.Empty,
                DeckAText = inputA.Text ?? string.Empty,
                DeckBInputSource = inputB.Source,
                DeckBUrl = inputB.Url ?? string.Empty,
                DeckBText = inputB.Text ?? string.Empty,
                DeckABracket = selectedBracketA.Value,
                DeckBBracket = selectedBracketB.Value,
                DeckAName = parsed.GetValueForOption(nameA) ?? string.Empty,
                DeckBName = parsed.GetValueForOption(nameB) ?? string.Empty,
                TargetAiPlatform = platformKey,
            };
            request.NormalizeDeckSources();
            var result = await services.GetRequiredService<IDeckComparisonService>()
                .BuildAsync(request, cancellationToken).ConfigureAwait(false);
            return Map(result);
        });
        return command;
    }

    internal static AgentToolOutcome Map(DeckComparisonResult result)
    {
        var data = new CompareData(result.DeckAListText, result.DeckBListText,
            result.DeckAComboText, result.DeckBComboText, result.ResolvedDeckACommander, result.ResolvedDeckBCommander,
            result.ComparisonContextText, result.ComparisonSchemaJson, result.FollowUpPromptText);
        return new AgentToolOutcome(data, result.ComparisonPromptText, [], null);
    }
}
