using System.CommandLine;
using DeckFlow.CLI.AgentTools.Dto;
using DeckFlow.Core.Bracket;
using DeckFlow.Core.Models;
using DeckFlow.Web.Models;
using Microsoft.Extensions.DependencyInjection;

namespace DeckFlow.CLI.AgentTools.Commands;

/// <summary>Classifies Commander decks and builds a bracket prompt for agents.</summary>
internal static class BracketTool
{
    /// <summary>Creates the bracket command.</summary>
    public static Command Create(AgentToolCommandContext context)
    {
        var command = new Command("bracket", "Classify a Commander deck and build a bracket prompt.");
        var deck = AgentToolOptions.Deck();
        var deckName = new Option<string?>("--deck-name", "Optional deck name.");
        var platform = AgentToolOptions.Platform();
        var target = new Option<int?>("--target", "Target Commander bracket (1–5).");
        var declaredPlan = new Option<bool>("--declared-extra-turn-plan", "Declare a multi-extra-turn plan.");
        command.AddOption(deck);
        command.AddOption(deckName);
        command.AddOption(platform);
        command.AddOption(target);
        command.AddOption(declaredPlan);
        AgentToolCommands.Configure(command, context, async (parsed, services, cancellationToken) =>
        {
            var targetTier = parsed.GetValueForOption(target);
            if (targetTier is < 1 or > 5)
            {
                throw new AgentToolInputException("Target bracket must be between 1 and 5.");
            }

            var input = AgentDeckInput.Parse(parsed.GetValueForOption(deck)!, context.Stdin);
            var deckSource = input.Source == DeckInputSource.PublicUrl ? input.Url : input.Text;
            var result = await services.GetRequiredService<IBracketClassificationService>()
                .ClassifyAsync(deckSource, targetTier, AgentToolOptions.PlatformKey(parsed.GetValueForOption(platform)),
                    parsed.GetValueForOption(deckName), parsed.GetValueForOption(declaredPlan), cancellationToken)
                .ConfigureAwait(false);

            var assessment = result.Assessment;
            var data = new BracketData
            {
                RulesetId = assessment.RulesetId,
                EffectiveDate = assessment.EffectiveDate,
                Floor = assessment.Floor,
                IsProvisional = assessment.IsProvisional,
                FloorReasons = assessment.FloorReasons,
                TargetReasons = assessment.TargetReasons,
                TargetTier = assessment.TargetTier,
                BanFindings = assessment.BanFindings,
                ReviewExtraTurnCards = assessment.ReviewExtraTurnCards,
                ImportWarning = result.ImportWarning,
            };
            IReadOnlyList<string> warnings = AgentToolOutcome.WarningsFrom(result.ImportWarning);
            if (assessment.IsProvisional)
            {
                warnings = [.. warnings, "Combo lookup was unavailable, so the bracket floor may be higher."];
            }

            return new AgentToolOutcome(data, result.PromptArtifact, warnings, null);
        }, requiresKnowledge: false);
        return command;
    }
}
