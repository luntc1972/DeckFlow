using Microsoft.Extensions.Configuration;
using Serilog;
using Serilog.Events;

namespace DeckFlow.Studio;

internal static class StudioLogging
{
    internal static LoggerConfiguration ConfigureSourceThresholds(LoggerConfiguration configuration, IConfiguration settings)
    {
        // ASP.NET Core logs the raw request path and host before the Studio request guard runs.
        return configuration.ReadFrom.Configuration(settings)
            .MinimumLevel.Override("Microsoft.AspNetCore", LogEventLevel.Warning);
    }
}
