using System.CommandLine;
using DeckFlow.CLI.AgentTools.Dto;
using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Models;
using DeckFlow.Web.Services.Goldfish;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DeckFlow.CLI.AgentTools.Commands;

/// <summary>Handles the CLI’s solo and multiplayer simulation requests.</summary>
internal static class GoldfishTool
{
    /// <summary>Creates the Commander goldfish command.</summary>
    public static Command Create(AgentToolCommandContext context)
    {
        var defaults = new GoldfishOptions();
        var command = new Command("goldfish", "Simulate one Commander deck against bracket opponents, or try experimental play with four Commander decks.");
        var deck = new Option<string[]>("--deck", "Public deck URL, text file, or '-' for stdin. Give one deck or repeat for four.");
        var bracket = new Option<int[]>("--bracket", "One deck only. Bracket 3, 4, or 5. Repeat to compare brackets (default: all three).");
        var games = new Option<int>("--games", () => defaults.Games, "Games per bracket, or per table (100–20,000).");
        var seed = new Option<int>("--seed", () => defaults.Seed, "Seed for repeatable runs.");
        var rivalDelay = new Option<int?>("--rival-delay", "One deck only. Delay rival win attempts by 0–8 turns. Omit to compare delays of 0, 2 and 4.")
        {
            ArgumentHelpName = "0-8",
        };
        var pod = new Option<string?>("--pod", "One deck only. Three comma-separated opponent types: aggro, midrange, combo, control.");
        var commander = new Option<string?>("--commander", "One deck only. Override the commander with the name of a card in the deck.");
        var aiBrief = new Option<bool>("--ai-brief", "Print the AI card reading brief without playing games.");
        var aiCards = new Option<string?>("--ai-cards", "Validate and use readings from this JSON file, then save them.");
        var cardRules = CardRulesOptions.Create();
        var noAiCards = new Option<bool>("--no-ai-cards", "Ignore saved AI card readings.");
        var threats = new Option<bool>("--threats",
            "Four decks only. Also list the opposing cards that cost each deck the most wins. Plays about a million more games and can take several minutes.");
        var learn = new Option<bool>("--learn",
            "One deck only. Practice different choices and compare with today's play. Can take several minutes.");
        command.AddOption(threats);
        command.AddOption(learn);
        command.AddOption(aiBrief);
        command.AddOption(aiCards);
        command.AddOption(cardRules);
        command.AddOption(noAiCards);
        command.AddOption(deck);
        command.AddOption(bracket);
        command.AddOption(games);
        command.AddOption(seed);
        command.AddOption(rivalDelay);
        command.AddOption(commander);
        command.AddOption(pod);

        AgentToolCommands.Configure(command, context, async (parsed, services, cancellationToken) =>
        {
            string[] decks = parsed.GetValueForOption(deck) ?? [];
            if (decks.Length is not (1 or TableSimulator.SeatCount))
            {
                throw new AgentToolInputException("--deck requires one or four decks.");
            }

            if (decks.Count(value => value == "-") > 1)
            {
                throw new AgentToolInputException("--deck accepts at most one deck from stdin.");
            }

            if (decks.Length == TableSimulator.SeatCount)
            {
                (Option Option, string Name)[] unsupported =
                [
                    (bracket, "--bracket"),
                    (commander, "--commander"),
                    (rivalDelay, "--rival-delay"),
                    (pod, "--pod"),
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
            bool analyzeThreats = parsed.GetValueForOption(threats);
            bool learnPlay = parsed.GetValueForOption(learn);
            if (learnPlay && decks.Length != 1)
            {
                throw new AgentToolInputException("--learn applies to one-deck mode only.");
            }

            if (learnPlay && brief)
            {
                throw new AgentToolInputException("--learn cannot be used with --ai-brief.");
            }

            if (analyzeThreats && decks.Length == 1)
            {
                throw new AgentToolInputException("--threats applies to four-deck mode only.");
            }

            if (analyzeThreats && brief)
            {
                throw new AgentToolInputException("--threats cannot be used with --ai-brief.");
            }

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
            if (gameCount is < GoldfishOptions.MinimumGames or > GoldfishOptions.MaximumGames)
            {
                throw new AgentToolInputException(decks.Length == TableSimulator.SeatCount
                    ? "--games must be between 100 and 20,000."
                    : "Goldfish games must be between 100 and 20,000.");
            }

            int? delay = parsed.GetValueForOption(rivalDelay);
            if (delay is < 0 or > 8)
            {
                throw new AgentToolInputException("Goldfish rival delay must be between 0 and 8.");
            }

            string? folder = parsed.GetValueForOption(cardRules);
            var rules = CardRulesOptions.Load(folder);
            TextWriter? diagnostics = folder is null ? null : context.Stderr;
            var options = new GoldfishOptions
            {
                Brackets = brackets.Length == 0 ? defaults.Brackets : brackets.Distinct().ToArray(),
                Games = gameCount,
                Seed = parsed.GetValueForOption(seed),
                RivalDelay = delay,
                Health = decks.Length == 1,
                Learn = learnPlay,
                Pod = ParsePod(parsed.GetValueForOption(pod)),
            };
            if (decks.Length == TableSimulator.SeatCount)
            {
                var table = new TableOptions { Games = options.Games, Seed = options.Seed, Threats = analyzeThreats };
                return await RunTableAsync(decks, table, services, context.Stdin, brief, importPath, ignoreSaved,
                    rules, diagnostics, cancellationToken)
                    .ConfigureAwait(false);
            }

            string deckSource = ReadDeckSource(decks[0], context.Stdin);
            var goldfish = services.GetRequiredService<IGoldfishPodService>();
            GoldfishPreparedDeck prepared;
            try
            {
                prepared = await goldfish.PrepareAsync(deckSource, parsed.GetValueForOption(commander), cancellationToken, rules)
                    .ConfigureAwait(false);
            }
            catch (InvalidDataException exception)
            {
                throw new AgentToolInputException(exception.Message);
            }

            var details = CardRulesOptions.Describe(rules, [prepared.Deck], diagnostics);
            if (brief)
            {
                string packet = await BuildBriefAsync([prepared.Deck], services, cancellationToken).ConfigureAwait(false);
                return new AgentToolOutcome(null, packet, prepared.Warnings, null);
            }

            var warnings = new List<string>();
            var (result, readingsHash) = await RunWithReadingsAsync([prepared.Deck], services, importPath, ignoreSaved, warnings,
                selection => goldfish.RunAsync(prepared, options, cancellationToken, selection?.Readings[0]), cancellationToken).ConfigureAwait(false);

            var data = new GoldfishData(result.Report, result.SkippedCombos)
            {
                Seed = options.Seed,
                CardRulesDetails = details,
                ReadingsHash = readingsHash,
            };
            return new AgentToolOutcome(data,
                GoldfishReportText.Format(result.Report, result.SkippedCombos), result.Warnings.Concat(warnings).ToArray(), null);
        }, requiresKnowledge: false);
        return command;
    }

    /// <summary>Parses the requested pod configuration into deck inputs.</summary>
    private static IReadOnlyList<PodArchetype>? ParsePod(string? value)
    {
        if (value is null)
        {
            return null;
        }

        string[] names = value.Split(',', StringSplitOptions.TrimEntries);
        const string error = "--pod requires three of: aggro, midrange, combo, control.";
        if (names.Length != TableSimulator.SeatCount - 1)
        {
            throw new AgentToolInputException(error);
        }

        var archetypes = new PodArchetype[names.Length];
        for (int i = 0; i < names.Length; i++)
        {
            // Why: The second name check rejects numbers such as "2", which Enum.TryParse accepts.
            if (!Enum.TryParse(names[i], ignoreCase: true, out archetypes[i])
                || !string.Equals(names[i], Enum.GetName(archetypes[i]), StringComparison.OrdinalIgnoreCase))
            {
                throw new AgentToolInputException(error);
            }
        }

        return archetypes;
    }

    /// <summary>Extracts the deck source from a command argument.</summary>
    internal static string ReadDeckSource(string deck, TextReader stdin)
    {
        var input = AgentDeckInput.Parse(deck, stdin);
        return input.Source == DeckInputSource.PublicUrl ? input.Url : input.Text;
    }

    /// <summary>Prepares the deck brief for the requested simulation.</summary>
    private static Task<string> BuildBriefAsync(IReadOnlyList<GoldfishDeck> decks, IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var logger = services.GetService<ILoggerFactory>()?.CreateLogger(typeof(GoldfishBrief)) ?? NullLogger.Instance;
        return GoldfishBrief.BuildAsync(decks, services.GetRequiredService<IMechanicLookupService>(), logger, cancellationToken);
    }

    /// <summary>Runs a simulation with the selected card readings applied.</summary>
    private static async Task<(T Result, string? ReadingsHash)> RunWithReadingsAsync<T>(IReadOnlyList<GoldfishDeck> decks, IServiceProvider services,
        string? importPath, bool ignoreSaved, List<string> warnings, Func<GoldfishReadingFiles.Selection?, Task<T>> run,
        CancellationToken cancellationToken)
    {
        GoldfishReadingFiles? files = ignoreSaved ? null : new(services.GetRequiredService<AgentToolHostOptions>().DataDir);
        var selection = files is null ? null :
            await files.SelectAsync(decks, importPath, warnings, cancellationToken).ConfigureAwait(false);
        T result = await run(selection).ConfigureAwait(false);
        if (files is not null && selection is not null)
        {
            await files.SaveAsync(selection, warnings, cancellationToken).ConfigureAwait(false);
        }

        // A saved "cannot be expressed" note does not contribute to this simulation.
        bool inForce = selection?.Readings.Any(seat =>
            seat.Readings.Any(reading => reading.Outcome != GoldfishReadingOutcome.CannotBeExpressed)) == true;
        return (result, inForce ? selection?.ReadingsHash : null);
    }

    /// <summary>Simulates the supplied decks together at one table.</summary>
    private static async Task<AgentToolOutcome> RunTableAsync(string[] decks, TableOptions options, IServiceProvider services,
        TextReader stdin, bool brief, string? importPath, bool ignoreSaved, GoldfishCardRules rules, TextWriter? diagnostics,
        CancellationToken cancellationToken)
    {
        string[] positions = ["first", "second", "third", "fourth"];
        var sources = new string[decks.Length];
        for (int seat = 0; seat < decks.Length; seat++)
        {
            try
            {
                sources[seat] = ReadDeckSource(decks[seat], stdin);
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
            prepared = await goldfish.PrepareTableAsync(sources, cancellationToken, rules).ConfigureAwait(false);
        }
        catch (InvalidOperationException exception)
        {
            throw new AgentToolInputException(exception.Message);
        }

        var preparedDecks = prepared.Select(deck => deck.Deck).ToArray();
        if (diagnostics is not null)
        {
            CardRulesOptions.Describe(rules, preparedDecks, diagnostics);
        }

        if (brief)
        {
            string packet = await BuildBriefAsync(preparedDecks, services, cancellationToken).ConfigureAwait(false);
            return new AgentToolOutcome(null, packet, prepared.SelectMany(deck => deck.Warnings).Distinct().ToArray(), null);
        }

        var warnings = new List<string>();
        var (result, readingsHash) = await RunWithReadingsAsync(preparedDecks, services, importPath, ignoreSaved, warnings,
            selection => goldfish.RunTableAsync(prepared, options, cancellationToken, selection?.Readings), cancellationToken).ConfigureAwait(false);

        return new AgentToolOutcome(result.Report with { ReadingsHash = readingsHash }, GoldfishTableReportText.Format(result.Report), result.Warnings.Concat(warnings).ToArray(), null);
    }
}
