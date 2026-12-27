using System.CommandLine;
using System.Globalization;
using DeckFlow.CLI.AgentTools.Dto;
using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Goldfish.Swaps;
using DeckFlow.Core.Normalization;
using DeckFlow.Web.Services.Goldfish;
using Microsoft.Extensions.DependencyInjection;

namespace DeckFlow.CLI.AgentTools.Commands;

internal static class SwapTestTool
{
    public static Command Create(AgentToolCommandContext context)
    {
        var command = new Command("swap-test", "Compare proposed Commander deck swaps.");
        var deck = new Option<string[]>("--deck", "Public deck URL, text file, or '-' for stdin.") { IsRequired = true };
        var commander = new Option<string?>("--commander", "Override the commander with a card from the deck.");
        var swap = new Option<string[]>("--swap", "One variant, as 'Out > In; Out2 > In2'. Repeat for alternatives.");
        var swapsFile = new Option<string?>("--swaps-file", "JSON file with swaps, keep cards, interaction corrections, and tutor targets.");
        var keep = new Option<string[]>("--keep", "Card that must stay in the deck. Repeat for additional cards.");
        var bracket = new Option<int>("--bracket", () => 4, "Bracket 3, 4, or 5.");
        var seed = new Option<int>("--seed", () => 1, "Seed for repeatable comparisons.");
        var noAiCards = new Option<bool>("--no-ai-cards", "Ignore saved AI card readings.");
        foreach (var option in new Option[] { deck, commander, swap, swapsFile, keep, bracket, seed, noAiCards })
        {
            command.AddOption(option);
        }

        AgentToolCommands.Configure(command, context, async (parsed, services, cancellationToken) =>
        {
            string[] decks = parsed.GetValueForOption(deck) ?? [];
            if (decks.Length != 1 || string.IsNullOrWhiteSpace(decks[0]))
            {
                throw new AgentToolInputException("--deck requires one deck.");
            }

            int selectedBracket = parsed.GetValueForOption(bracket);
            if (selectedBracket is < 3 or > 5)
            {
                throw new AgentToolInputException("--bracket must be 3, 4, or 5.");
            }

            var file = SwapTestFile.Read(parsed.GetValueForOption(swapsFile));
            string[] variants = (parsed.GetValueForOption(swap) ?? []).Concat(file.Swaps).ToArray();
            if (variants.Length is < 1 or > 40)
            {
                throw new AgentToolInputException("Supply 1 to 40 variants with --swap or --swaps-file.");
            }

            var pairs = variants.Select(ParseVariant).ToArray();
            string[] keepNames = (parsed.GetValueForOption(keep) ?? []).Concat(file.Keep).ToArray();
            string? commanderName = parsed.GetValueForOption(commander);
            if (keepNames.Any(string.IsNullOrWhiteSpace) || (commanderName is not null && string.IsNullOrWhiteSpace(commanderName)))
            {
                throw new AgentToolInputException("--keep and --commander require non-blank card names.");
            }

            string source = GoldfishTool.ReadDeckSource(decks[0], context.Stdin);
            var service = services.GetRequiredService<IGoldfishSwapService>();
            PreparedSwapTest prepared;
            try
            {
                prepared = await service.PrepareAsync(new(source, commanderName, pairs, keepNames), cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (InvalidOperationException ex)
            {
                throw new AgentToolInputException(ex.Message);
            }

            var names = prepared.Current.Entries.Concat(prepared.Variants.SelectMany(variant => variant.Entries))
                .Select(entry => entry.Card.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            var corrections = ResolveCorrections(names, file);
            var tutorTargets = ResolveTutorTargets(names, file);
            var warnings = prepared.Warnings.ToList();
            if (!parsed.GetValueForOption(noAiCards))
            {
                prepared = await ApplyReadingsAsync(prepared, services, warnings, cancellationToken).ConfigureAwait(false);
            }

            int selectedSeed = parsed.GetValueForOption(seed);
            var report = services.GetRequiredService<ISwapTestRunner>()
                .Run(prepared, selectedBracket, selectedSeed, corrections, tutorTargets, cancellationToken);
            var data = new SwapTestData(prepared, report, selectedBracket, selectedSeed);
            return new AgentToolOutcome(data, SwapTestText.Format(data), warnings, null);
        }, requiresKnowledge: false);

        return command;
    }

    private static IReadOnlyList<CardSwap> ParseVariant(string variant)
    {
        return variant.Split(';').Select(pair =>
        {
            // Include overlapping separators so a blank middle name cannot hide a second separator.
            int separator = pair.IndexOf(" > ", StringComparison.Ordinal);
            if (separator < 0 || separator != pair.LastIndexOf(" > ", StringComparison.Ordinal))
            {
                throw new AgentToolInputException($"Swap '{pair}' must contain exactly one ' > ' separator.");
            }

            string outgoing = pair[..separator].Trim();
            string incoming = pair[(separator + 3)..].Trim();
            if (outgoing.Length == 0 || incoming.Length == 0)
            {
                throw new AgentToolInputException($"Swap '{pair}' requires two non-blank card names.");
            }

            return new CardSwap(outgoing, incoming);
        }).ToArray();
    }

    private static Dictionary<string, (InteractionJob Jobs, InteractionTarget Hits)> ResolveCorrections(
        IReadOnlyList<string> names, SwapTestFile file)
    {
        var resolved = new Dictionary<string, (InteractionJob, InteractionTarget)>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, correction) in file.Interaction)
        {
            string match = ResolveName(names, name, "Interaction card");

            if (!resolved.TryAdd(match, correction))
            {
                throw new AgentToolInputException($"More than one interaction correction resolves to '{match}'.");
            }
        }

        return resolved;
    }

    private static Dictionary<string, IReadOnlyList<string>> ResolveTutorTargets(IReadOnlyList<string> names, SwapTestFile file)
    {
        var resolved = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, targets) in file.Tutors)
        {
            string match = ResolveName(names, name, "Tutor card");
            if (!resolved.TryAdd(match, targets.Select(target => ResolveName(names, target, "Tutor target")).ToArray()))
            {
                throw new AgentToolInputException($"More than one tutor resolves to '{match}'.");
            }
        }

        return resolved;
    }

    private static string ResolveName(IReadOnlyList<string> names, string name, string label)
    {
        string normalized = CardNormalizer.Normalize(name);
        var comparer = CultureInfo.InvariantCulture.CompareInfo;
        return names.FirstOrDefault(card => comparer.Compare(normalized, CardNormalizer.Normalize(card),
                CompareOptions.IgnoreNonSpace) == 0)
            ?? throw new AgentToolInputException($"{label} '{name}' is in neither the current deck nor any variant.");
    }

    private static async Task<PreparedSwapTest> ApplyReadingsAsync(PreparedSwapTest prepared, IServiceProvider services,
        List<string> warnings, CancellationToken cancellationToken)
    {
        var decks = prepared.Variants.Select(variant => variant.Deck).Prepend(prepared.Current.Deck).ToArray();
        var files = new GoldfishReadingFiles(services.GetRequiredService<AgentToolHostOptions>().DataDir);
        var selection = await files.SelectAsync(decks, null, warnings, cancellationToken).ConfigureAwait(false);
        var applied = decks.Select((deck, index) => GoldfishReadingApplicator.Apply(deck, selection.Readings[index])).ToArray();
        warnings.AddRange(applied.SelectMany(result => result.Warnings).Distinct());
        return prepared with
        {
            Current = prepared.Current with { Deck = applied[0].Deck },
            Variants = prepared.Variants.Select((variant, index) => variant with { Deck = applied[index + 1].Deck }).ToArray(),
        };
    }
}
