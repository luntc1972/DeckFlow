using System.Text;

namespace DeckFlow.CLI;

/// <summary>Configures the text reader for redirected CLI input.</summary>
internal static class AgentStdinEncoding
{
    /// <summary>Installs a UTF-8 reader for redirected input and preserves the interactive reader.</summary>
    internal static void Apply(bool isInputRedirected, Func<Stream> openStandardInput, Action<TextReader> setIn)
    {
        if (isInputRedirected)
        {
            // Why: A redirected Windows child uses the console input code page (437 in spike S2),
            // which corrupts UTF-8 card names. Injected delegates make the reader swap testable,
            // and Console.SetIn affects only this process. StreamReader reads lazily, so agent
            // import can still open raw stdin when its reader is Console.In and hash the wire bytes.
            setIn(new StreamReader(openStandardInput(), new UTF8Encoding(false), detectEncodingFromByteOrderMarks: true));
        }
    }
}
