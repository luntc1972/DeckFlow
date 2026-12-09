using DeckFlow.Web.Models;

namespace DeckFlow.CLI.AgentTools;

/// <summary>A public deck URL or pasted deck text.</summary>
/// <param name="Source">How the deck is supplied.</param>
/// <param name="Url">Public deck URL, or an empty string for text.</param>
/// <param name="Text">Deck text, or an empty string for a URL.</param>
public sealed record AgentDeckInput(DeckInputSource Source, string Url, string Text)
{
    /// <summary>Reads a public URL, standard input marker, or existing text file.</summary>
    /// <param name="value">URL, dash, or file path.</param>
    /// <param name="stdin">Standard input reader used for a dash.</param>
    /// <returns>The deck input.</returns>
    public static AgentDeckInput Parse(string value, TextReader stdin)
    {
        if (value.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || value.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return new AgentDeckInput(DeckInputSource.PublicUrl, value, string.Empty);
        }

        if (value == "-")
        {
            return new AgentDeckInput(DeckInputSource.PasteText, string.Empty, stdin.ReadToEnd());
        }

        if (File.Exists(value))
        {
            return new AgentDeckInput(DeckInputSource.PasteText, string.Empty, File.ReadAllText(value));
        }

        throw new AgentToolInputException("Deck input must be an http(s) URL, '-' for stdin, or an existing file.");
    }
}
