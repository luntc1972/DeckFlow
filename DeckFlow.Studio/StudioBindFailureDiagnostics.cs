namespace DeckFlow.Studio;

/// <summary>Identifies startup bind failures and provides a remedy for the operator.</summary>
internal static class StudioBindFailureDiagnostics
{
    // Why: the most common packaged-exe startup crash is a Kestrel bind failure (the pinned
    // http://localhost:5271 already in use). Surface a plain-language remedy in the log file
    // so the operator does not have to decode the Kestrel stack trace.
    // The packaged Kestrel endpoint overrides ASPNETCORE_URLS, so the remedy names
    // the endpoint setting.
    /// <summary>Serilog message template for the startup bind failure remedy.</summary>
    internal const string RemedyMessageTemplate =
        "Startup bind failure — the configured port (default http://localhost:5271) is likely already in use. "
        + "Close the other instance, or set Kestrel__Endpoints__Http__Url=http://localhost:NNNN to a free port, "
        + "then relaunch. Full log: {LogDir}";

    /// <summary>Determines whether the exception resembles a startup bind failure.</summary>
    /// <param name="exception">The exception raised during startup or run.</param>
    /// <returns>Whether the exception type name or message indicates a bind failure.</returns>
    internal static bool IsBindFailure(Exception exception)
    {
        var message = exception.Message ?? string.Empty;
        return exception.GetType().Name.Contains("AddressInUse", StringComparison.Ordinal)
            || message.Contains("bind", StringComparison.OrdinalIgnoreCase)
            || message.Contains("address already in use", StringComparison.OrdinalIgnoreCase);
    }
}
