using System.CommandLine;
using System.CommandLine.Invocation;
using System.CommandLine.Parsing;
using DeckFlow.CLI.AgentTools.Commands;
using Microsoft.Extensions.DependencyInjection;

namespace DeckFlow.CLI.AgentTools;

/// <summary>Builds the agent tool command group and its common invocation options.</summary>
internal static class AgentToolCommands
{
    /// <summary>Creates the tool group with injected host and console dependencies.</summary>
    public static Command Build(
        Func<AgentToolHostOptions, ServiceProvider> hostFactory,
        Func<IServiceProvider, CancellationToken, Task> initializeFeatureFlags,
        Func<string, string?> getEnv,
        TextWriter stdout,
        TextWriter stderr,
        TextReader stdin)
    {
        var context = new AgentToolCommandContext(hostFactory, initializeFeatureFlags, getEnv, stdout, stderr, stdin);
        var command = new Command("tool", "Run agent tools and emit a single JSON envelope.");
        command.AddCommand(CommanderCategoriesTool.Create(context));
        command.AddCommand(CategorySuggestTool.Create(context));
        command.AddCommand(PrimerTool.Create(context));
        command.AddCommand(AnalysisTool.Create(context));
        command.AddCommand(CompareTool.Create(context));
        command.AddCommand(ManabaseTool.Create(context));
        command.AddCommand(DiffTool.Create(context));
        command.AddCommand(CutLabTool.Create(context));
        command.AddCommand(DiscoverTool.Create(context));
        command.AddCommand(DraftRunSpecTool.Create(context));
        command.AddCommand(BracketTool.Create(context));
        command.AddCommand(GoldfishTool.Create(context));
        command.AddCommand(SwapTestTool.Create(context));
        command.AddCommand(RulingSaveTool.Create(context));
        command.AddCommand(RulingListTool.Create(context));
        command.AddCommand(RulingRemoveTool.Create(context));
        return command;
    }

    internal static void Configure(
        Command command,
        AgentToolCommandContext context,
        Func<ParseResult, IServiceProvider, CancellationToken, Task<AgentToolOutcome>> execute,
        bool requiresKnowledge = true,
        bool localOnly = false)
    {
        var knowledgeSource = new Option<AgentKnowledgeSource>("--knowledge-source", "Category knowledge source: prod or local.")
        {
            IsRequired = true,
        }.FromAmong("prod", "local");
        var dataDir = new Option<string?>("--data-dir", "Local data directory; defaults to MTG_DATA_DIR.");
        var contentRoot = new Option<string>("--content-root", () => AgentToolInvocation.DefaultContentRoot, "Root containing shipped content and baselines.");
        var pretty = new Option<bool>("--pretty", "Indent the JSON envelope.");
        if (!localOnly)
        {
            command.AddOption(knowledgeSource);
        }

        command.AddOption(dataDir);
        command.AddOption(contentRoot);
        command.AddOption(pretty);
        command.SetHandler(async (InvocationContext invocation) =>
        {
            var parsed = invocation.ParseResult;
            var runner = new AgentToolRunner(context.HostFactory, context.InitializeFeatureFlags,
                context.GetEnv, context.Stdout, context.Stderr);
            invocation.ExitCode = await runner.RunAsync(
                new AgentToolInvocation(command.Name, localOnly ? AgentKnowledgeSource.Local : parsed.GetValueForOption(knowledgeSource),
                    parsed.GetValueForOption(dataDir), parsed.GetValueForOption(contentRoot), parsed.GetValueForOption(pretty))
                { RequiresKnowledge = requiresKnowledge },
                (services, cancellationToken) => execute(parsed, services, cancellationToken),
                invocation.GetCancellationToken()).ConfigureAwait(false);
        });
    }
}
