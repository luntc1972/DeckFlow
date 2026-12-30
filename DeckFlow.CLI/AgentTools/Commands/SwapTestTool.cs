using System.CommandLine;
using DeckFlow.Web.Services.Goldfish;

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
        var cardRules = CardRulesOptions.Create();
        var noAiCards = new Option<bool>("--no-ai-cards", "Ignore saved AI card readings.");
        foreach (var option in new Option[] { deck, commander, swap, swapsFile, keep, bracket, seed, noAiCards, cardRules })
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

            string? folder = parsed.GetValueForOption(cardRules);
            var rules = CardRulesOptions.Load(folder);
            string source = GoldfishTool.ReadDeckSource(decks[0], context.Stdin);
            var (data, warnings, _) = await SwapTestPipeline.RunAsync(new(source, commanderName, pairs, keepNames),
                selectedBracket, parsed.GetValueForOption(seed), file, !parsed.GetValueForOption(noAiCards), services,
                check: null, cancellationToken, rules, folder is null ? null : context.Stderr).ConfigureAwait(false);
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
}
