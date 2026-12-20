using DeckFlow.Core.Integration;
using DeckFlow.Core.Parsing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace DeckFlow.Core.Loading;

/// <summary>
/// DI registration extension for deck importers.
/// </summary>
public static class DeckImporterServiceCollectionExtensions
{
    /// <summary>
    /// Registers the shared deck entry loader and deck importers.
    /// </summary>
    public static IServiceCollection AddDeckFlowDeckImporters(this IServiceCollection services)
    {
        services.TryAddTransient<MoxfieldParser>();
        services.TryAddTransient<ArchidektParser>();
        services.AddScoped<IDeckEntryLoader, DeckEntryLoader>();
        services.AddSingleton<IMoxfieldDeckImporter, MoxfieldApiDeckImporter>();
        services.AddSingleton<IArchidektDeckImporter, ArchidektApiDeckImporter>();
        return services;
    }

    /// <summary>
    /// Registers the scoped memoizing deck loader shared by manabase and bracket classification.
    /// Requires an <see cref="IDeckEntryLoader"/> registration, for example from
    /// <see cref="AddDeckFlowDeckImporters"/>.
    /// </summary>
    /// <param name="services">DI service collection.</param>
    public static void AddMemoizingDeckEntryLoader(this IServiceCollection services)
    {
        services.TryAddScoped<MemoizingDeckEntryLoader>(sp =>
            new MemoizingDeckEntryLoader(sp.GetRequiredService<IDeckEntryLoader>()));
    }
}
