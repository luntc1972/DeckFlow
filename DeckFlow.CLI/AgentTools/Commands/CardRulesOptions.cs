using System.CommandLine;
using DeckFlow.Core.Goldfish;

namespace DeckFlow.CLI.AgentTools.Commands;

/// <summary>Loads one immutable selection for the entire command, including all seats and swap variants.</summary>
internal static class CardRulesOptions
{
    public static Option<string?> Create() =>
        new("--card-rules", "Folder of local card rule JSON files to layer over the embedded rules.");

    public static GoldfishCardRules Load(string? folder)
    {
        try
        {
            return folder is null ? GoldfishCardRules.Default : GoldfishCardRules.Load(folder);
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            throw new AgentToolInputException(exception.Message);
        }
    }

    public static IReadOnlyList<string> Describe(GoldfishCardRules rules, IEnumerable<GoldfishDeck> decks, TextWriter? diagnostics)
    {
        var details = decks.SelectMany(rules.Describe).Distinct().ToArray();
        if (diagnostics is not null)
        {
            diagnostics.WriteLine($"Card rules {rules.Hash}");
            foreach (var line in details)
            {
                diagnostics.WriteLine(line);
            }
        }

        return details;
    }
}
