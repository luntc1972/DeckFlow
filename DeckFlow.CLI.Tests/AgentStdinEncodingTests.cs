using System.Text;
using System.Text.RegularExpressions;
using Xunit;

namespace DeckFlow.CLI.Tests;

/// <summary>Tests the redirected stdin reader and when the CLI installs it.</summary>
public sealed class AgentStdinEncodingTests
{
    /// <summary>Redirected UTF-8 input preserves non-ASCII card names.</summary>
    [Fact]
    public void Apply_RedirectedUtf8Input_PreservesText()
    {
        const string text = "Jötun Lim-Dûl — 日本";
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(text));
        TextReader? reader = null;

        AgentStdinEncoding.Apply(true, () => stream, input => reader = input);

        using var installed = Assert.IsAssignableFrom<TextReader>(reader);
        Assert.Equal(text, installed.ReadToEnd());
    }

    /// <summary>The installed reader consumes a UTF-8 byte order mark.</summary>
    [Fact]
    public void Apply_RedirectedUtf8Bom_StripsBom()
    {
        const string text = "Jötun Lim-Dûl — 日本";
        using var stream = new MemoryStream([.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes(text)]);
        TextReader? reader = null;

        AgentStdinEncoding.Apply(true, () => stream, input => reader = input);

        using var installed = Assert.IsAssignableFrom<TextReader>(reader);
        Assert.Equal(text, installed.ReadToEnd());
    }

    /// <summary>Interactive input leaves the existing reader in place.</summary>
    [Fact]
    public void Apply_InteractiveInput_DoesNotReplaceReader()
    {
        using var stream = new MemoryStream();
        TextReader? reader = null;

        AgentStdinEncoding.Apply(false, () => stream, input => reader = input);

        Assert.Null(reader);
    }

    /// <summary>Startup installs the reader before either agent command group reads it.</summary>
    [Fact]
    public void Apply_ProgramStartup_PrecedesFirstConsoleInRead()
    {
        var lines = File.ReadAllLines(Path.Combine(GetRepoRoot(), "DeckFlow.CLI", "Program.cs"));
        var applyLine = Array.FindIndex(lines, line => line.Contains("AgentStdinEncoding.Apply", StringComparison.Ordinal));
        var consoleInLine = Array.FindIndex(lines, line => Regex.IsMatch(line, @"\bConsole\.In\b"));

        Assert.True(applyLine >= 0 && consoleInLine > applyLine,
            $"Expected AgentStdinEncoding.Apply before the first Console.In read (line {applyLine + 1} and line {consoleInLine + 1}).");
    }

    internal static string GetRepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "DeckFlow.sln")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Could not locate DeckFlow.sln from the current test base directory.");
    }
}
