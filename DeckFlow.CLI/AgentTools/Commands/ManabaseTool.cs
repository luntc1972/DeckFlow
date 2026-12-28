using System.CommandLine;
using System.Globalization;
using System.Text;
using DeckFlow.CLI.AgentTools.Dto;
using DeckFlow.Core.Commander;
using DeckFlow.Core.Manabase;
using DeckFlow.Core.Models;
using DeckFlow.Web.Models;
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
        var commanderByTurn = new Option<int?>("--commander-by-turn", "Estimate the first commander cast by this turn.");
        var holdAnswer = new Option<string?>("--hold-answer", "Estimate keeping this instant available after the first commander cast.");
        command.AddOption(deck);
        command.AddOption(mode);
        command.AddOption(bracket);
        command.AddOption(commander);
        command.AddOption(deckName);
        command.AddOption(commanderByTurn);
        command.AddOption(holdAnswer);
        AgentToolCommands.Configure(command, context, async (parsed, services, cancellationToken) =>
        {
            var runService = services.GetRequiredService<IManabaseRunService>();
            var selectedBracket = parsed.GetValueForOption(bracket);
            if (selectedBracket is int chosenBracket && !runService.IsValidBracket(chosenBracket))
            {
                throw new AgentToolInputException("Bracket must be between 2 and 5.");
            }

            var deadline = parsed.GetValueForOption(commanderByTurn);
            if (deadline is <= 0)
            {
                throw new AgentToolInputException("Commander cast deadline must be a positive turn.");
            }

            var answerName = parsed.GetValueForOption(holdAnswer);
            if (answerName is not null && (deadline is null || string.IsNullOrWhiteSpace(answerName)))
            {
                throw new AgentToolInputException("--hold-answer requires an instant name and --commander-by-turn.");
            }

            var input = AgentDeckInput.Parse(parsed.GetValueForOption(deck)!, context.Stdin);
            var request = new ManabaseRunRequest
            {
                DeckSource = input.Source == DeckInputSource.PublicUrl ? input.Url : input.Text,
                Mode = Enum.Parse<ManabaseMode>(parsed.GetValueForOption(mode)!, ignoreCase: true),
                Bracket = selectedBracket,
                SelectedCommander = parsed.GetValueForOption(commander) ?? string.Empty,
                DeckName = parsed.GetValueForOption(deckName) ?? string.Empty,
                CommanderByTurn = deadline,
                HoldAnswerName = answerName,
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
        if (analysis.Report?.CommanderDeadlines is { } deadlines)
        {
            packet = AppendCommanderDeadlines(packet, deadlines);
        }

        return new AgentToolOutcome(data, packet, warnings, null);
    }

    private static string AppendCommanderDeadlines(string? packet, IReadOnlyList<CommanderDeadlineResult> deadlines)
    {
        var text = new StringBuilder(packet);
        if (text.Length > 0)
        {
            text.AppendLine().AppendLine();
        }

        text.AppendLine("## First commander cast deadline");
        if (deadlines.Count == 0)
        {
            return text.Append("No commander with a modeled casting cost was resolved.").ToString();
        }

        foreach (CommanderDeadlineResult goal in deadlines)
        {
            text.AppendLine(CultureInfo.InvariantCulture,
                $"- **{goal.CommanderName} by turn {goal.DeadlineTurn}** — {goal.PlayablePercent:F1}% playable ({goal.CastTrials}/{goal.Trials} trials with mulligans).");
            text.AppendLine(CultureInfo.InvariantCulture,
                $"  - On the last attempt, {goal.ManaShortTrials} failed trials were short of mana and {goal.ColorShortTrials} were short of required pips.");
            text.AppendLine(CultureInfo.InvariantCulture,
                $"  - The {goal.LibraryCards}-card modeled library contains {goal.ModeledLandCards} lands, {goal.ModeledRampCards} recurring ramp cards and {goal.ModeledRitualCards} rituals.");
            text.AppendLine(CultureInfo.InvariantCulture,
                $"  - Without mulligans, there is a {goal.NaturalSourceDrawPercent:F1}% chance to see at least one of {goal.CompatibleSourceCards} compatible recurring sources in {goal.NaturalCardsSeen} cards, before timing and activation.");
            if (goal.AnswerHold is { } answer)
            {
                text.AppendLine(CultureInfo.InvariantCulture,
                    $"  - **Hold {answer.AnswerName}** — {answer.HeldTrials}/{answer.Trials} verified holds ({answer.PlayableLowerBoundPercent:F1}% to {answer.PlayableUpperBoundPercent:F1}% across all trials).");
                text.AppendLine(CultureInfo.InvariantCulture,
                    $"    - {answer.CommanderNotCastTrials} commander misses, {answer.AnswerMissingTrials} missing answers, {answer.InsufficientUntappedManaTrials} insufficient untapped mana, {answer.UnsupportedPaymentTrials} unsupported payments and {answer.SearchBudgetTrials} search limits.");
                if (answer.UnsupportedReason is not null)
                {
                    text.Append("    - ").AppendLine(answer.UnsupportedReason);
                }
            }
        }

        return text.ToString().TrimEnd();
    }
}
