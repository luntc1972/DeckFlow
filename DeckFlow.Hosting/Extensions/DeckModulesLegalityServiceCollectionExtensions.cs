using DeckFlow.Core.Integration.Scryfall;
using DeckFlow.Web.Services.Modular;

namespace DeckFlow.Web.Extensions;

/// <summary>Registers Deck Modules legality lookup services.</summary>
public static class DeckModulesLegalityServiceCollectionExtensions
{
    internal const string LookupEnvironmentVariable = "DECKFLOW_DECK_MODULES_LEGALITY_LOOKUP";

    internal enum LookupSwitch
    {
        Enabled,
        Disabled,
        Unrecognized,
    }

    // Why: Operators reach for 0/off/no/disabled during incidents.
    internal static readonly IReadOnlyList<string> OffSpellings = ["false", "0", "off", "no", "disabled"];
    private static readonly string[] OnSpellings = ["true", "1", "on", "yes", "enabled"];

    internal static LookupSwitch ParseLookupSwitch(string? raw)
    {
        string? value = raw?.Trim();
        if (string.IsNullOrEmpty(value))
        {
            return LookupSwitch.Enabled;
        }

        if (OffSpellings.Contains(value, StringComparer.OrdinalIgnoreCase))
        {
            return LookupSwitch.Disabled;
        }

        return OnSpellings.Contains(value, StringComparer.OrdinalIgnoreCase)
            ? LookupSwitch.Enabled
            : LookupSwitch.Unrecognized;
    }

    internal static bool IsLookupEnabled(string? raw)
    {
        // Why: Only a recognized off spelling disables verification; all other values default on.
        return ParseLookupSwitch(raw) != LookupSwitch.Disabled;
    }

    /// <summary>Registers legality lookup unless explicitly disabled by the environment.</summary>
    /// <param name="services">Service collection.</param>
    /// <returns>The supplied service collection.</returns>
    public static IServiceCollection AddDeckFlowDeckModulesLegalityServices(this IServiceCollection services)
        => services.AddDeckFlowDeckModulesLegalityServices(Environment.GetEnvironmentVariable(LookupEnvironmentVariable));

    internal static IServiceCollection AddDeckFlowDeckModulesLegalityServices(this IServiceCollection services, string? rawSwitchValue)
    {
        var state = ParseLookupSwitch(rawSwitchValue);
        services.AddDeckFlowDeckModulesLegalityServices(state != LookupSwitch.Disabled);
        if (state == LookupSwitch.Unrecognized)
        {
            services.AddHostedService(sp => new DeckModulesLookupSwitchWarningService(
                rawSwitchValue!, sp.GetRequiredService<ILogger<DeckModulesLookupSwitchWarningService>>()));
        }

        return services;
    }

    internal static IServiceCollection AddDeckFlowDeckModulesLegalityServices(this IServiceCollection services, bool lookupEnabled)
    {
        ArgumentNullException.ThrowIfNull(services);
        // Why: The page exposes lookup state without a compile so the e2e guard can reject lookup-on servers before any Scryfall call.
        services.AddSingleton(new DeckModulesLegalityLookupStatus(lookupEnabled));
        if (lookupEnabled)
        {
            services.AddSingleton<IModularCardLegalityResolver>(sp => new ModularCardLegalityResolver(
                sp.GetRequiredService<IScryfallCardResolver>(),
                sp.GetRequiredService<ILogger<ModularCardLegalityResolver>>()));
        }

        return services;
    }
}
