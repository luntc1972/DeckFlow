using System.CommandLine;
using DeckFlow.CLI.AgentTools.Dto;
using DeckFlow.Core.Goldfish;
using DeckFlow.Web.Models;
using DeckFlow.Web.Services;
using DeckFlow.Web.Services.Goldfish;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DeckFlow.CLI.AgentTools.Commands;

internal static class GoldfishTool
{
    /// <summary>Creates the Commander goldfish command.</summary>
    public static Command Create(AgentToolCommandContext context)
    {
        var defaults = new GoldfishOptions();
        var command = new Command("goldfish", "Simulate one Commander deck against bracket opponents, or four Commander decks against each other.");
        var deck = new Option<string[]>("--deck", "Public deck URL, text file, or '-' for stdin. Give one deck or repeat for four.");
        var bracket = new Option<int[]>("--bracket", "One deck only. Bracket 3, 4, or 5. Repeat to compare brackets (default: all three).");
        var games = new Option<int>("--games", () => defaults.Games, "Games per bracket, or per table (100–20,000).");
        var seed = new Option<int>("--seed", () => defaults.Seed, "Seed for repeatable runs.");
        var rivalDelay = new Option<int?>("--rival-delay", "One deck only. Delay rival win attempts by 0–8 turns. Omit to compare delays of 0, 2 and 4.")
        {
            ArgumentHelpName = "0-8",
        };
        var commander = new Option<string?>("--commander", "One deck only. Override the commander with the name of a card in the deck.");
        var aiBrief = new Option<bool>("--ai-brief", "Print the AI card reading brief without playing games.");
        var aiCards = new Option<string?>("--ai-cards", "Validate and use readings from this JSON file, then save them.");
        var noAiCards = new Option<bool>("--no-ai-cards", "Ignore saved AI card readings.");
        command.AddOption(aiBrief);
        command.AddOption(aiCards);
        command.AddOption(noAiCards);
        command.AddOption(deck);
        command.AddOption(bracket);
        command.AddOption(games);
        command.AddOption(seed);
        command.AddOption(rivalDelay);
        command.AddOption(commander);

        AgentToolCommands.Configure(command, context, async (parsed, services, cancellationToken) =>
        {
            string[] decks = parsed.GetValueForOption(deck) ?? [];
            if (decks.Length is not (1 or 4))
            {
                throw new AgentToolInputException("--deck requires one or four decks.");
            }

            if (decks.Count(value => value == "-") > 1)
            {
                throw new AgentToolInputException("--deck accepts at most one deck from stdin.");
            }

            if (decks.Length == 4)
            {
                (Option Option, string Name)[] unsupported =
                [
                    (bracket, "--bracket"),
                    (commander, "--commander"),
                    (rivalDelay, "--rival-delay"),
                ];
                foreach (var (option, name) in unsupported)
                {
                    if (parsed.FindResultFor(option) is not null)
                    {
                        throw new AgentToolInputException($"{name} applies to one-deck mode only.");
                    }
                }
            }

            bool brief = parsed.GetValueForOption(aiBrief);
            string? importPath = parsed.GetValueForOption(aiCards);
            bool ignoreSaved = parsed.GetValueForOption(noAiCards);
            if ((brief && (ignoreSaved || importPath is not null)) || (ignoreSaved && importPath is not null))
            {
                throw new AgentToolInputException("--ai-brief, --ai-cards, and --no-ai-cards are mutually exclusive.");
            }

            int[] brackets = parsed.GetValueForOption(bracket) ?? [];
            if (brackets.Any(value => value is < 3 or > 5))
            {
                throw new AgentToolInputException("Goldfish brackets must be between 3 and 5.");
            }

            int gameCount = parsed.GetValueForOption(games);
            if (gameCount is < 100 or > 20_000)
            {
                throw new AgentToolInputException(decks.Length == 4
                    ? "--games must be between 100 and 20,000."
                    : "Goldfish games must be between 100 and 20,000.");
            }

            int? delay = parsed.GetValueForOption(rivalDelay);
            if (delay is < 0 or > 8)
            {
                throw new AgentToolInputException("Goldfish rival delay must be between 0 and 8.");
            }

            var options = new GoldfishOptions
            {
                Brackets = brackets.Length == 0 ? defaults.Brackets : brackets.Distinct().ToArray(),
                Games = gameCount,
                Seed = parsed.GetValueForOption(seed),
                RivalDelay = delay,
            };
            if (decks.Length == 4)
            {
                var table = new TableOptions { Games = options.Games, Seed = options.Seed };
                return await RunTableAsync(decks, table, services, context.Stdin, brief, importPath, ignoreSaved, cancellationToken)
                    .ConfigureAwait(false);
            }

            var input = AgentDeckInput.Parse(decks[0], context.Stdin);
            var deckSource = input.Source == DeckInputSource.PublicUrl ? input.Url : input.Text;
            var goldfish = services.GetRequiredService<IGoldfishPodService>();
            var prepared = await goldfish.PrepareAsync(deckSource, parsed.GetValueForOption(commander), cancellationToken).ConfigureAwait(false);
            if (brief)
            {
                var logger = services.GetService<ILoggerFactory>()?.CreateLogger(typeof(GoldfishBrief)) ?? NullLogger.Instance;
                string packet = await GoldfishBrief.BuildAsync(prepared.Deck, services.GetRequiredService<IMechanicLookupService>(),
                    logger, cancellationToken).ConfigureAwait(false);
                return new AgentToolOutcome(null, packet, prepared.Warnings, null);
            }

            var warnings = new List<string>();
            GoldfishReadingFiles? files = ignoreSaved ? null : new(services.GetRequiredService<AgentToolHostOptions>().DataDir);
            var selection = files is null ? null :
                await files.SelectAsync([prepared.Deck], importPath, warnings, cancellationToken).ConfigureAwait(false);
            var result = await goldfish.RunAsync(prepared, options, cancellationToken, selection?.Readings[0]).ConfigureAwait(false);
            if (files is not null && selection is not null)
            {
                await files.SaveAsync(selection, warnings, cancellationToken).ConfigureAwait(false);
            }

            return new AgentToolOutcome(new GoldfishData(result.Report, result.SkippedCombos),
                GoldfishReportText.Format(result.Report, result.SkippedCombos), result.Warnings.Concat(warnings).ToArray(), null);
        }, requiresKnowledge: false);
        return command;
    }

    private static async Task<AgentToolOutcome> RunTableAsync(string[] decks, TableOptions options, IServiceProvider services,
        TextReader stdin, bool brief, string? importPath, bool ignoreSaved, CancellationToken cancellationToken)
    {
        string[] positions = ["first", "second", "third", "fourth"];
        var sources = new string[decks.Length];
        for (int seat = 0; seat < decks.Length; seat++)
        {
            try
            {
                var input = AgentDeckInput.Parse(decks[seat], stdin);
                sources[seat] = input.Source == DeckInputSource.PublicUrl ? input.Url : input.Text;
            }
            catch (Exception exception) when (exception is AgentToolInputException or IOException or UnauthorizedAccessException)
            {
                throw new AgentToolInputException($"Could not read --deck for the {positions[seat]} deck: {exception.Message}");
            }
        }

        var goldfish = services.GetRequiredService<IGoldfishPodService>();
        IReadOnlyList<GoldfishPreparedDeck> prepared;
        try
        {
            prepared = await goldfish.PrepareTableAsync(sources, cancellationToken).ConfigureAwait(false);
        }
        catch (InvalidOperationException exception)
        {
            throw new AgentToolInputException(exception.Message);
        }

        var preparedDecks = prepared.Select(deck => deck.Deck).ToArray();
        if (brief)
        {
            var logger = services.GetService<ILoggerFactory>()?.CreateLogger(typeof(GoldfishBrief)) ?? NullLogger.Instance;
            string packet = await GoldfishBrief.BuildAsync(preparedDecks, services.GetRequiredService<IMechanicLookupService>(),
                logger, cancellationToken).ConfigureAwait(false);
            return new AgentToolOutcome(null, packet, prepared.SelectMany(deck => deck.Warnings).Distinct().ToArray(), null);
        }

        var warnings = new List<string>();
        GoldfishReadingFiles? files = ignoreSaved ? null : new(services.GetRequiredService<AgentToolHostOptions>().DataDir);
        var selection = files is null ? null :
            await files.SelectAsync(preparedDecks, importPath, warnings, cancellationToken).ConfigureAwait(false);
        var result = await goldfish.RunTableAsync(prepared, options, cancellationToken, selection?.Readings).ConfigureAwait(false);
        if (files is not null && selection is not null)
        {
            await files.SaveAsync(selection, warnings, cancellationToken).ConfigureAwait(false);
        }

        return new AgentToolOutcome(result.Report, GoldfishTableReportText.Format(result.Report), result.Warnings.Concat(warnings).ToArray(), null);
    }
}
