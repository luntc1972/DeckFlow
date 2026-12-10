using System.CommandLine;
using DeckFlow.CLI.AgentTools;
using DeckFlow.Web.Services.FeatureFlags;
using Microsoft.Extensions.DependencyInjection;

namespace DeckFlow.Core.Tests.AgentTools;

internal sealed class AgentToolTestHost : IDisposable
{
    private ServiceProvider? _provider;

    public Task<int> InvokeAsync<TService>(string arguments, TService service, TextWriter stdout, TextReader? stdin = null)
        where TService : class => new RootCommand
        {
            AgentToolCommands.Build(_ => BuildHost(service), name => name == "MTG_DATA_DIR" ? Path.GetTempPath() : null,
                stdout, new StringWriter(), stdin ?? new StringReader("1 Sol Ring")),
        }.InvokeAsync(arguments);

    private ServiceProvider BuildHost<TService>(TService service) where TService : class
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IFeatureFlagStore, FakeFeatureFlagStore>();
        services.AddSingleton<FeatureFlagCache>();
        services.AddSingleton<IFeatureFlagCache>(sp => sp.GetRequiredService<FeatureFlagCache>());
        services.AddSingleton<TService>(service);
        _provider = services.BuildServiceProvider();
        return _provider;
    }

    public void Dispose() => _provider?.Dispose();
}
