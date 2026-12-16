using System.CommandLine;
using DeckFlow.Web.Models;

namespace DeckFlow.CLI.AgentTools;

/// <summary>Shared option definitions and parsing for agent tools.</summary>
internal static class AgentToolOptions
{
    internal static Option<string> Deck(string name = "--deck") =>
        new(name, "Public deck URL, text file, or '-' for stdin.") { IsRequired = true };

    internal static Option<string> Platform() =>
        new Option<string>("--ai-platform", () => "claude", "Prompt platform: chatgpt or claude.")
            .FromAmong("chatgpt", "claude");

    internal static string PlatformKey(string? value) =>
        value == "chatgpt" ? AiPlatform.ChatGpt.Key : AiPlatform.Claude.Key;

    internal static CommanderBracketOption RequireBracket(string? value)
    {
        var bracket = value is [>= '1' and <= '5']
            ? CommanderBracketCatalog.FindByNumber(value[0] - '0')
            : CommanderBracketCatalog.Find(value);
        return bracket ?? throw new AgentToolInputException($"Unknown bracket. Valid values: {string.Join(", ", CommanderBracketCatalog.Options.Select(option => $"{option.Number} ({option.Value})"))}.");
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
