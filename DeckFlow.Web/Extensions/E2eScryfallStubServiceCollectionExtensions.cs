using DeckFlow.Web.Services.Scryfall.E2eStub;

namespace DeckFlow.Web.Extensions;

/// <summary>Registers the development-only E2E Scryfall fixture handler.</summary>
public static class E2eScryfallStubServiceCollectionExtensions
{
    internal const string StubEnvironmentVariable = "DECKFLOW_E2E_SCRYFALL_STUB";

    /// <summary>Registers the stub status and selects the fixture handler only when explicitly enabled in Development.</summary>
    /// <param name="services">Service collection.</param>
    /// <param name="environment">Host environment.</param>
    /// <returns>The supplied service collection.</returns>
    public static IServiceCollection AddDeckFlowE2eScryfallStub(this IServiceCollection services, IHostEnvironment environment)
        => services.AddDeckFlowE2eScryfallStub(environment, Environment.GetEnvironmentVariable(StubEnvironmentVariable));

    internal static IServiceCollection AddDeckFlowE2eScryfallStub(this IServiceCollection services, IHostEnvironment environment, string? rawValue)
    {
        string? value = rawValue?.Trim();
        // Why: the view reads the status even when the stub is inactive.
        if (string.IsNullOrEmpty(value))
        {
            services.AddSingleton(new E2eScryfallStubStatus(false));
            return services;
        }

        if (!environment.IsDevelopment())
        {
            throw new InvalidOperationException($"Unset {StubEnvironmentVariable} in {environment.EnvironmentName}; the stub is Development-only.");
        }

        if (value != "1" && !string.Equals(value, "true", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Invalid {StubEnvironmentVariable} value '{value}'; accepted values are 1 and true.");
        }

        services.AddSingleton(new E2eScryfallStubStatus(true));
        services.AddHttpClient("scryfall-rest").ConfigurePrimaryHttpMessageHandler(sp =>
            new E2eScryfallStubHandler(sp.GetRequiredService<ILogger<E2eScryfallStubHandler>>()));

        return services;
    }
}
