using System.CommandLine;
using DeckFlow.CLI.AgentTools.Dto;
using DeckFlow.Web.Models;
using DeckFlow.Web.Services;
using Microsoft.Extensions.DependencyInjection;

namespace DeckFlow.CLI.AgentTools.Commands;

/// <summary>Builds deck-primer packets for agents using the shared Web service.</summary>
internal static class PrimerTool
{
    /// <summary>Creates the primer command.</summary>
    public static Command Create(AgentToolCommandContext context)
    {
        var command = new Command("primer", "Build a deck-primer prompt packet.");
        var deck = new Option<string>("--deck", "Public deck URL, text file, or '-' for stdin.") { IsRequired = true };
        var bracket = new Option<string>("--bracket", "Target Commander bracket.") { IsRequired = true };
        var platform = new Option<string>("--ai-platform", () => "claude", "Prompt platform: chatgpt or claude.")
            .FromAmong("chatgpt", "claude");
        var format = new Option<string>("--format", () => "Commander", "Target Magic format.");
        var deckName = new Option<string?>("--deck-name", "Optional deck name.");
        command.AddOption(deck);
        command.AddOption(bracket);
        command.AddOption(platform);
        command.AddOption(format);
        command.AddOption(deckName);
        AgentToolCommands.Configure(command, context, async (parsed, services, cancellationToken) =>
        {
            var selectedBracket = CommanderBracketCatalog.Find(parsed.GetValueForOption(bracket))
                ?? throw new AgentToolInputException($"Unknown bracket. Valid values: {string.Join(", ", CommanderBracketCatalog.Options.Select(option => option.Value))}.");
            // Normalize expects the case-sensitive keys used by packet dictionaries.
            var platformKey = AiPlatform.Normalize(parsed.GetValueForOption(platform) == "chatgpt" ? "ChatGPT" : "Claude").Key;
            var input = AgentDeckInput.Parse(parsed.GetValueForOption(deck)!, context.Stdin);
            var request = new DeckPrimerRequest
            {
                WorkflowStep = 1,
                DeckInputSource = input.Source,
                DeckUrl = input.Url ?? string.Empty,
                DeckText = input.Text ?? string.Empty,
                TargetCommanderBracket = selectedBracket.Value,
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
        IReadOnlyList<string> warnings = string.IsNullOrWhiteSpace(result.ImportWarning) ? [] : [result.ImportWarning];
        if (warnings.Count > 0 && string.IsNullOrWhiteSpace(result.DecklistText))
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
