using System.CommandLine;
using DeckFlow.CLI.AgentTools.Dto;
using DeckFlow.Core.Commander;
using DeckFlow.Web.Models;
using DeckFlow.Web.Services;
using Microsoft.Extensions.DependencyInjection;
using DeckFlow.Core.Analysis.Primer;

namespace DeckFlow.CLI.AgentTools.Commands;

/// <summary>Builds deck-primer packets for agents using the shared Web service.</summary>
internal static class PrimerTool
{
    /// <summary>Creates the primer command.</summary>
    public static Command Create(AgentToolCommandContext context)
    {
        var command = new Command("primer", "Build a deck-primer prompt packet.");
        var deck = AgentToolOptions.Deck("--deck");
        var bracket = new Option<string>("--bracket", "Target Commander bracket.") { IsRequired = true };
        var cedhIntent = new Option<bool>("--cedh-intent", "Set cEDH intent for tier 5.");
        var platform = AgentToolOptions.Platform();
        var format = new Option<string>("--format", () => "Commander", "Target Magic format.");
        var deckName = new Option<string?>("--deck-name", "Optional deck name.");
        command.AddOption(deck);
        command.AddOption(bracket);
        command.AddOption(cedhIntent);
        command.AddOption(platform);
        command.AddOption(format);
        command.AddOption(deckName);
        AgentToolCommands.Configure(command, context, async (parsed, services, cancellationToken) =>
        {
            var selectedBracket = AgentToolOptions.RequireBracket(parsed.GetValueForOption(bracket));
            var hasCedhIntent = parsed.GetValueForOption(cedhIntent);
            if (hasCedhIntent && selectedBracket.Number != CommanderRuleset.CedhTierNumber)
            {
                throw new AgentToolInputException($"--cedh-intent is valid only with tier {CommanderRuleset.CedhTierNumber} ({AgentToolOptions.Ruleset.GetTier(CommanderRuleset.CedhTierNumber).Name}).");
            }

            var platformKey = AgentToolOptions.PlatformKey(parsed.GetValueForOption(platform));
            var input = AgentDeckInput.Parse(parsed.GetValueForOption(deck)!, context.Stdin);
            var request = new DeckPrimerRequest
            {
                WorkflowStep = 1,
                DeckInputSource = input.Source,
                DeckUrl = input.Url,
                DeckText = input.Text,
                TargetCommanderBracket = selectedBracket.Value,
                TargetCommanderBracketTier = selectedBracket.Number,
                CommanderRulesetId = AgentToolOptions.Ruleset.RulesetId,
                CedhIntent = hasCedhIntent,
                TargetAiPlatform = platformKey,
                Format = parsed.GetValueForOption(format)!,
                DeckName = parsed.GetValueForOption(deckName) ?? string.Empty,
            };
            var result = await services.GetRequiredService<IDeckPrimerPacketService>()
                .BuildAsync(request, cancellationToken).ConfigureAwait(false);
            return Map(result, platformKey);
        });
        return command;
    }

    internal static AgentToolOutcome Map(DeckPrimerPacketResult result, string platformKey)
    {
        var data = new PrimerData(result.ResolvedCommanderName, result.DecklistText ?? string.Empty,
            result.DeckMultisetHash ?? string.Empty, result.InputSummary, result.ImportWarning);
        IReadOnlyList<string> warnings = AgentToolOutcome.WarningsFrom(result.ImportWarning);
        if (AgentToolOutcome.ImportFailed(result.ImportWarning, result.DecklistText))
        {
            return new AgentToolOutcome(data, null, warnings, result.ImportWarning);
        }

        if (!result.PromptTextsByPlatform.TryGetValue(platformKey, out var packet))
        {
            return new AgentToolOutcome(data, null, warnings, "platform not enabled");
        }

        return new AgentToolOutcome(data, packet, warnings, null);
    }
}
