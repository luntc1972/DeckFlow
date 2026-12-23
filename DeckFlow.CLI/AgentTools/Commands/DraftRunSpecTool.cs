using System.CommandLine;
using DeckFlow.CLI.Agent;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Loading;
using DeckFlow.Core.Models;
using Microsoft.Extensions.DependencyInjection;
using Polly.Registry;

namespace DeckFlow.CLI.AgentTools.Commands;

/// <summary>Drafts a run spec from a deck without opening a run.</summary>
internal static class DraftRunSpecTool
{
    internal static Command Create(AgentToolCommandContext context)
    {
        var command = new Command("draft-run-spec", "Draft an agent run spec from a deck source.");
        var deck = AgentToolOptions.Deck();
        var output = new Option<string>("--output", "Path for the new run-spec JSON file.") { IsRequired = true };
        var includeSpec = new Option<bool>("--include-spec", "Include the run spec in the JSON reply.");
        command.AddOption(deck);
        command.AddOption(output);
        command.AddOption(includeSpec);
        AgentToolCommands.Configure(command, context, (parsed, services, cancellationToken) => DraftAsync(
            parsed.GetValueForOption(deck)!, parsed.GetValueForOption(output)!, parsed.GetValueForOption(includeSpec),
            context.Stdin, services, cancellationToken),
            requiresKnowledge: false, localOnly: true);
        return command;
    }

    private static async Task<AgentToolOutcome> DraftAsync(string deck, string output, bool includeSpec, TextReader stdin, IServiceProvider services,
        CancellationToken cancellationToken = default)
    {
        var path = Path.GetFullPath(output);
        if (File.Exists(path))
        {
            throw new AgentToolInputException($"Output file already exists at '{path}'.");
        }

        if (Directory.Exists(path))
        {
            throw new AgentToolInputException($"Output path is an existing directory at '{path}'.");
        }

        if (!Directory.Exists(Path.GetDirectoryName(path)))
        {
            throw new AgentToolInputException($"Output directory does not exist for '{path}'.");
        }

        var input = AgentDeckInput.Parse(deck, stdin);
        var isUrl = input.Source != DeckInputSource.PasteText;
        var source = isUrl ? input.Url : input.Text;
        var service = new AgentRunSpecDraftService(
            services.GetRequiredService<IDeckEntryLoader>(),
            services.GetRequiredService<IScryfallRestClientFactory>(),
            services.GetRequiredService<ResiliencePipelineProvider<string>>());
        var result = await service.DraftAsync(source, isUrl, cancellationToken);
        if (result.Spec is not { } spec)
        {
            return new AgentToolOutcome(null, null, result.Warnings, result.Error);
        }

        await WriteDraftAsync(path, AgentCommandJson.SerializeDraft(spec), cancellationToken);
        var data = new
        {
            Path = path,
            CandidateBoards = (spec.CandidateBoards ?? Array.Empty<AgentCandidateBoard>()).Select(board => new { Kind = board.Kind.ToString(), Count = board.CardIds.Count }).ToArray(),
            OwnerSettings = new[]
            {
                "Review mode (Analyze) and knowledge source (Local).",
                $"You may change {AgentRunSpecDraftService.AnalyzeMaxLineageDepth} (default {AgentRunSpecDraftService.DefaultLineageDepth}), and must remove it when changing the mode from Analyze.",
                "Set goals, constraints, tool settings (including bracket), pool mode, and any provider permissions.",
                "An omitted pool mode seals OriginalOnly, so candidates is refused with UnsupportedPool.",
                "With a pool that allows additions, the EDHREC source reports NotAuthorized unless you grant Edhrec permission."
            }
        };
        return new AgentToolOutcome(includeSpec
            ? new { data.Path, data.CandidateBoards, data.OwnerSettings, Spec = spec }
            : data, null, result.Warnings, null);
    }

    private static async Task WriteDraftAsync(string path, byte[] bytes, CancellationToken cancellationToken = default)
    {
        // Stage beside the destination so a failed write cannot leave a partial run spec.
        var temporary = Path.Combine(Path.GetDirectoryName(path)!, Path.GetRandomFileName());
        var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            await using (stream)
            {
                await stream.WriteAsync(bytes, cancellationToken);
            }

            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporary, path);
        }
        catch
        {
            File.Delete(temporary);
            throw;
        }
    }
}
