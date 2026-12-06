using DeckFlow.Web.Services.Modular;
using DeckFlow.Web.Services.Scryfall;

namespace DeckFlow.Web.Extensions;

/// <summary>Registers Deck Modules legality lookup services.</summary>
public static class DeckModulesLegalityServiceCollectionExtensions
{
    internal const string LookupEnvironmentVariable = "DECKFLOW_DECK_MODULES_LEGALITY_LOOKUP";

    internal static bool IsLookupEnabled(string? raw)
    {
        // Why: Lookup defaults on; only an explicit false disables verification.
        return !bool.TryParse(raw, out var enabled) || enabled;
    }

    /// <summary>Registers legality lookup unless explicitly disabled by the environment.</summary>
    /// <param name="services">Service collection.</param>
    /// <returns>The supplied service collection.</returns>
    public static IServiceCollection AddDeckFlowDeckModulesLegalityServices(this IServiceCollection services)
        => services.AddDeckFlowDeckModulesLegalityServices(IsLookupEnabled(Environment.GetEnvironmentVariable(LookupEnvironmentVariable)));

    internal static IServiceCollection AddDeckFlowDeckModulesLegalityServices(this IServiceCollection services, bool lookupEnabled)
    {
        ArgumentNullException.ThrowIfNull(services);
        if (lookupEnabled)
        {
            services.AddSingleton<IModularCardLegalityResolver>(sp => new ModularCardLegalityResolver(
                sp.GetRequiredService<IScryfallCardResolver>(),
                sp.GetRequiredService<ILogger<ModularCardLegalityResolver>>(),
                new ModularLegalityFactsCache(TimeProvider.System),
                TimeProvider.System));
        }

        return services;
    }
}
