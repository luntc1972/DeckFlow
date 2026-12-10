using System.CommandLine;
using System.CommandLine.Builder;
using System.CommandLine.IO;
using System.CommandLine.Parsing;

namespace DeckFlow.CLI.AgentTools;

/// <summary>Preserves empty agent stdout for usage errors while retaining normal help behavior.</summary>
internal static class AgentToolCommandLine
{
    /// <summary>Invokes the CLI with tool usage diagnostics routed to stderr.</summary>
    public static Task<int> InvokeAsync(RootCommand rootCommand, string[] args)
    {
        var parser = new CommandLineBuilder(rootCommand).UseDefaults().Build();
        var parsed = parser.Parse(args);
        var isTool = false;
        for (var command = parsed.CommandResult; command is not null; command = command.Parent as CommandResult)
        {
            isTool |= command.Command.Name == "tool" && command.Parent is CommandResult parent && parent.Command == rootCommand;
        }

        var helpRequested = parsed.CommandResult.Children.OfType<OptionResult>()
            .Any(option => option.Option.HasAlias("--help") && !option.IsImplicit);
        IConsole console = new SystemConsole();
        if (isTool && parsed.Errors.Count > 0 && !helpRequested)
        {
            console = new UsageErrorConsole(console);
        }

        return parsed.InvokeAsync(console);
    }

    private sealed class UsageErrorConsole(IConsole console) : IConsole
    {
        public IStandardStreamWriter Out => console.Error;
        public IStandardStreamWriter Error => console.Error;
        public bool IsOutputRedirected => console.IsErrorRedirected;
        public bool IsErrorRedirected => console.IsErrorRedirected;
        public bool IsInputRedirected => console.IsInputRedirected;
    }
}
