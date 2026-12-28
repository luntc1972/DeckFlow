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
        var builder = new CommandLineBuilder(rootCommand).UseDefaults();
        if ((args.Length > 0 && args[0] == "agent")
            || (args.Length > 1 && args[0] == "tool" && args[1] is "ruling-save" or "ruling-list" or "ruling-remove"))
        {
            // Why: Agent rationales and ruling free text (--reason, --card) can start with @ and must remain literal.
            builder.UseTokenReplacer(static (string _, out IReadOnlyList<string>? tokens, out string? error) =>
            {
                tokens = null;
                error = null;
                return false;
            });
        }

        var parser = builder.Build();
        // Why: FileInfo and DirectoryInfo options resolve paths during parsing.
        var parsed = parser.Parse(WslPathNormalizer.NormalizeArguments(args, OperatingSystem.IsWindows()));
        var isTool = false;
        for (var command = parsed.CommandResult; command is not null; command = command.Parent as CommandResult)
        {
            isTool |= command.Command.Name == "tool" && command.Parent is CommandResult parent && parent.Command == rootCommand;
        }

        var helpRequested = parsed.CommandResult.Children.OfType<OptionResult>()
            .Any(option => option.Option.HasAlias("--help") && !option.IsImplicit);
        if (parsed.CommandResult.Command is DeckFlow.CLI.Agent.AgentCommands group)
        {
            return group.UsageAsync(group.Name, helpRequested);
        }

        if (parsed.CommandResult.Parent is CommandResult { Command: DeckFlow.CLI.Agent.AgentCommands agent }
            && (parsed.Errors.Count > 0 || helpRequested))
        {
            return agent.UsageAsync(parsed.CommandResult.Command.Name, helpRequested);
        }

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
