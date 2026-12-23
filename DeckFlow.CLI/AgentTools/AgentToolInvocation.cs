namespace DeckFlow.CLI.AgentTools;

/// <summary>Common options for one agent tool invocation.</summary>
/// <param name="Tool">Tool name.</param>
/// <param name="KnowledgeSource">Explicit category knowledge source.</param>
/// <param name="DataDirOption">Optional data directory override.</param>
/// <param name="ContentRootOption">Optional content root override.</param>
/// <param name="Pretty">Whether to indent JSON output.</param>
public sealed record AgentToolInvocation(string Tool, AgentKnowledgeSource KnowledgeSource, string? DataDirOption, string? ContentRootOption, bool Pretty)
{
    internal Action<Microsoft.Extensions.DependencyInjection.IServiceCollection>? ConfigureServices { get; init; }

    internal IReadOnlyList<IReadOnlyList<string>>? SpellbookProofTargets { get; init; }

    /// <summary>Whether this tool reads category knowledge and requires production preflight.</summary>
    public bool RequiresKnowledge { get; init; } = true;

    internal static string DefaultContentRoot => AppContext.BaseDirectory;

    /// <summary>Gets the content root override or the application base directory.</summary>
    public string ContentRootOption { get; init; } = ContentRootOption ?? DefaultContentRoot;
}
