using System.CommandLine;
using DeckFlow.Core.Commander;
using DeckFlow.Web.Models;

namespace DeckFlow.CLI.AgentTools;

/// <summary>Shared option definitions and parsing for agent tools.</summary>
internal static class AgentToolOptions
{
    internal static CommanderRuleset Ruleset { get; } = CommanderRuleset.LoadEmbedded();

    private static readonly CommanderTierReferenceParser TierReferenceParser = new(Ruleset);

    internal static Option<string> Deck(string name = "--deck") =>
        new(name, "Public deck URL, text file, or '-' for stdin.") { IsRequired = true };

    internal static Option<string> Platform() =>
        new Option<string>("--ai-platform", () => "claude", "Prompt platform: chatgpt or claude.")
            .FromAmong("chatgpt", "claude");

    internal static string PlatformKey(string? value) =>
        value == "chatgpt" ? AiPlatform.ChatGpt.Key : AiPlatform.Claude.Key;

    internal static string DescribeBracketRange(int firstTier, int lastTier) =>
        string.Join(", ", Ruleset.Tiers.Where(tier => tier.Number >= firstTier && tier.Number <= lastTier)
            .Select(tier => $"{tier.Number} ({tier.Name})"));

    internal static CommanderBracketOption RequireBracket(string? value)
    {
        if (TierReferenceParser.TryParse(value, out var tier, out var form))
        {
            if (form == CommanderTierReferenceForm.LegacyName)
            {
                throw new AgentToolInputException(TierReferenceParser.DescribeRetiredName(value!, tier));
            }

            return CommanderBracketCatalog.FindByNumber(tier.Number)!;
        }

        throw new AgentToolInputException($"Unknown bracket. Valid values: {DescribeBracketRange(1, CommanderRuleset.CedhTierNumber)}.");
    }

    internal static (AgentDeckInput A, AgentDeckInput B) ParseDeckPair(
        string a, string b, TextReader stdin, string nameA = "--deck-a", string nameB = "--deck-b")
    {
        if (a == "-" && b == "-")
        {
            throw new AgentToolInputException($"Only one of {nameA} and {nameB} may read stdin ('-').");
        }

        return (AgentDeckInput.Parse(a, stdin), AgentDeckInput.Parse(b, stdin));
    }
}
