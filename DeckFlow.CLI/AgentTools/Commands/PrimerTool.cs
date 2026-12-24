using System.CommandLine;
using DeckFlow.CLI.AgentTools.Dto;
using DeckFlow.Core.Commander;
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
        var deck = AgentToolOptions.Deck("--deck");
        var bracket = new Option<string>("--bracket", "Target Commander bracket.") { IsRequired = true };
        var cedhIntent = new Option<bool>("--cedh-intent", "Set cEDH intent for tier 5.");
        var platform = AgentToolOptions.Platform();
        var format = new Option<string>("--format", () => "Commander", "Target Magic format.");
        var deckName = new Option<string?>("--deck-name", "Optional deck name.");
        var sections = new Option<string[]>("--sections", "Primer section ids, comma-separated or repeated (default: the bracket's preset).")
        {
            AllowMultipleArgumentsPerToken = true
        };
        command.AddOption(deck);
        command.AddOption(bracket);
        command.AddOption(cedhIntent);
        command.AddOption(platform);
        command.AddOption(format);
        command.AddOption(deckName);
        command.AddOption(sections);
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
                SelectedSectionIds = ResolveSectionIds(parsed.GetValueForOption(sections), selectedBracket.Value, hasCedhIntent),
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

    /// <summary>Validates and canonicalizes section IDs, using the bracket preset when none are supplied.</summary>
    private static List<string> ResolveSectionIds(string[]? tokens, string bracketValue, bool cedhIntent)
    {
        var ids = (tokens ?? Array.Empty<string>())
            .SelectMany(token => token.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (ids.Count == 0)
        {
            // Why: Without sections, the service builds a prompt with an empty SECTION DIRECTIVES block.
            return PrimerSectionCatalog.GetPresetForBracket(bracketValue, cedhIntent).ToList();
        }

        var catalogIds = PrimerSectionCatalog.AllSections.ToDictionary(section => section.Id, StringComparer.OrdinalIgnoreCase);
        var unknownIds = ids.Where(id => !catalogIds.ContainsKey(id)).ToList();
        if (unknownIds.Count > 0)
        {
            throw new AgentToolInputException($"Unknown primer section: {string.Join(", ", unknownIds)}. Valid values: {string.Join(", ", catalogIds.Keys)}.");
        }

        var requestedIds = ids.Select(id => catalogIds[id].Id).ToList();

        // Why: The service silently drops gated IDs, which can leave the prompt with no sections.
        var available = PrimerSectionCatalog.NormalizeSelections(requestedIds, bracketValue, cedhIntent);
        var unavailableIds = requestedIds.Except(available, StringComparer.OrdinalIgnoreCase).ToList();
        if (unavailableIds.Count > 0)
        {
            throw new AgentToolInputException(
                $"Primer section not available for this bracket: {string.Join(", ", unavailableIds)}. " +
                "cEDH-only sections need --bracket 5 --cedh-intent; casual-only sections are not available with --cedh-intent.");
        }

        return requestedIds;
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
