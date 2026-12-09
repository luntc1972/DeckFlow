using System.CommandLine;
using DeckFlow.CLI.AgentTools.Dto;
using DeckFlow.Core.Models;
using DeckFlow.Web.Models;
using DeckFlow.Web.Services;
using Microsoft.Extensions.DependencyInjection;

namespace DeckFlow.CLI.AgentTools.Commands;

/// <summary>Compares deck inputs and builds sync artifacts using the shared Web service.</summary>
internal static class DiffTool
{
    /// <summary>Creates the diff command.</summary>
    public static Command Create(AgentToolCommandContext context)
    {
        var command = new Command("diff", "Compare decks and emit sync data and text artifacts.");
        var moxfield = new Option<string>("--moxfield", "Public deck URL, text file, or '-' for stdin.") { IsRequired = true };
        var archidekt = new Option<string>("--archidekt", "Public deck URL, text file, or '-' for stdin.") { IsRequired = true };
        var defaults = new DeckDiffRequest();
        var direction = new Option<SyncDirection>("--direction", () => defaults.Direction, "Source and target deck systems.");
        var mode = new Option<MatchMode>("--mode", () => defaults.Mode, "Card matching mode.");
        var categorySyncMode = new Option<CategorySyncMode>("--category-sync-mode", () => defaults.CategorySyncMode, "Categories used for the full import text.");
        command.AddOption(moxfield);
        command.AddOption(archidekt);
        command.AddOption(direction);
        command.AddOption(mode);
        command.AddOption(categorySyncMode);
        AgentToolCommands.Configure(command, context, async (parsed, services, cancellationToken) =>
        {
            var moxfieldValue = parsed.GetValueForOption(moxfield)!;
            var archidektValue = parsed.GetValueForOption(archidekt)!;
            if (moxfieldValue == "-" && archidektValue == "-")
            {
                throw new AgentToolInputException("Only one of --moxfield and --archidekt may read stdin ('-').");
            }

            var moxfieldInput = AgentDeckInput.Parse(moxfieldValue, context.Stdin);
            var archidektInput = AgentDeckInput.Parse(archidektValue, context.Stdin);
            var request = new DeckDiffRequest
            {
                MoxfieldInputSource = moxfieldInput.Source,
                MoxfieldUrl = moxfieldInput.Url,
                MoxfieldText = moxfieldInput.Text,
                ArchidektInputSource = archidektInput.Source,
                ArchidektUrl = archidektInput.Url,
                ArchidektText = archidektInput.Text,
                Direction = parsed.GetValueForOption(direction),
                Mode = parsed.GetValueForOption(mode),
                CategorySyncMode = parsed.GetValueForOption(categorySyncMode),
            };
            var result = await services.GetRequiredService<IDeckSyncService>()
                .CompareDecksAsync(request, cancellationToken).ConfigureAwait(false);
            return Map(request, result);
        });
        return command;
    }

    internal static AgentToolOutcome Map(DeckDiffRequest request, DeckSyncResult result)
    {
        var outputs = DeckSyncOutputBuilder.Build(request, result);
        var diff = result.Diff;
        var data = new DiffData(diff.ToAdd, diff.CountMismatch, diff.OnlyInArchidekt, diff.PrintingConflicts,
            outputs.DeltaText, outputs.FullImportText, outputs.ReportText, outputs.InstructionsText);
        return new AgentToolOutcome(data, null, [], null);
    }
}
