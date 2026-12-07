using DeckFlow.Core.Integration;
using DeckFlow.Core.Loading;
using DeckFlow.Core.Parsing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace DeckFlow.Web.Extensions;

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
}
