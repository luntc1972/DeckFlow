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
        var deckA = AgentToolOptions.Deck("--deck-a");
        var deckB = AgentToolOptions.Deck("--deck-b");
        var bracketA = new Option<string>("--bracket-a", "Deck A Commander bracket.") { IsRequired = true };
        var bracketB = new Option<string>("--bracket-b", "Deck B Commander bracket.") { IsRequired = true };
        var nameA = new Option<string?>("--deck-a-name", "Deck A name.");
        var nameB = new Option<string?>("--deck-b-name", "Deck B name.");
        var platform = AgentToolOptions.Platform();
        command.AddOption(deckA);
        command.AddOption(deckB);
        command.AddOption(bracketA);
        command.AddOption(bracketB);
        command.AddOption(nameA);
        command.AddOption(nameB);
        command.AddOption(platform);
        AgentToolCommands.Configure(command, context, async (parsed, services, cancellationToken) =>
        {
            var selectedBracketA = AgentToolOptions.RequireBracket(parsed.GetValueForOption(bracketA));
            var selectedBracketB = AgentToolOptions.RequireBracket(parsed.GetValueForOption(bracketB));
            var valueA = parsed.GetValueForOption(deckA)!;
            var valueB = parsed.GetValueForOption(deckB)!;
            var (inputA, inputB) = AgentToolOptions.ParseDeckPair(valueA, valueB, context.Stdin, "--deck-a", "--deck-b");
            var platformKey = AgentToolOptions.PlatformKey(parsed.GetValueForOption(platform));
            var request = new DeckComparisonRequest
            {
                DeckAInputSource = inputA.Source,
                DeckAUrl = inputA.Url,
                DeckAText = inputA.Text,
                DeckBInputSource = inputB.Source,
                DeckBUrl = inputB.Url,
                DeckBText = inputB.Text,
                DeckABracket = selectedBracketA.Value,
                DeckBBracket = selectedBracketB.Value,
                DeckABracketTier = selectedBracketA.Number,
                DeckBBracketTier = selectedBracketB.Number,
                CommanderRulesetId = AgentToolOptions.Ruleset.RulesetId,
                DeckAName = parsed.GetValueForOption(nameA) ?? string.Empty,
                DeckBName = parsed.GetValueForOption(nameB) ?? string.Empty,
                TargetAiPlatform = platformKey,
            };
            request.NormalizeDeckSources();
            var result = await services.GetRequiredService<IDeckComparisonService>()
                .BuildAsync(request, cancellationToken).ConfigureAwait(false);
            return Map(result);
        }, requiresKnowledge: false);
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
