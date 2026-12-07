using DeckFlow.Web.Extensions;

namespace DeckFlow.Web.Services.Modular;

internal sealed class DeckModulesLookupSwitchWarningService : IHostedService
{
    internal const int MaxLoggedValueLength = 64;
    private readonly string _rawValue;
    private readonly ILogger<DeckModulesLookupSwitchWarningService> _logger;

    public DeckModulesLookupSwitchWarningService(string rawValue, ILogger<DeckModulesLookupSwitchWarningService> logger)
    {
        _rawValue = rawValue;
        _logger = logger;
    }

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        // Why: Sanitize operator input before logging; a hosted service warns once per host start, not per request.
        string value = new string(_rawValue.Trim().Where(c => !char.IsControl(c)).Take(MaxLoggedValueLength).ToArray());
        _logger.LogWarning("Deck Modules legality lookup switch {Variable} has unrecognized value {Value}; lookup remains enabled",
            DeckModulesLegalityServiceCollectionExtensions.LookupEnvironmentVariable, value);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
