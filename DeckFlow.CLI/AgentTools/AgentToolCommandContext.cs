using Microsoft.Extensions.DependencyInjection;

namespace DeckFlow.CLI.AgentTools;

/// <summary>Dependencies shared by agent command handlers.</summary>
internal sealed record AgentToolCommandContext(
    Func<AgentToolHostOptions, ServiceProvider> HostFactory,
    Func<IServiceProvider, CancellationToken, Task> InitializeFeatureFlags,
    Func<string, string?> GetEnv,
    TextWriter Stdout,
    TextWriter Stderr,
    TextReader Stdin);
