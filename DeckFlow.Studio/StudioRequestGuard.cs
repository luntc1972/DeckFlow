namespace DeckFlow.Studio;

/// <summary>Checks requests before they reach the Studio pipeline.</summary>
internal static class StudioRequestGuard
{
    /// <summary>Checks Studio's loopback Host and same-origin request rules.</summary>
    internal static StudioRequestRefusal Evaluate(HttpRequest request)
    {
        var hosts = request.Headers.Host;
        if (hosts.Count != 1)
        {
            return StudioRequestRefusal.Host;
        }

        var host = hosts[0].AsSpan();
        ReadOnlySpan<char> hostPort = default;
        var portSeparator = host.LastIndexOf(':');
        if (portSeparator > host.LastIndexOf(']'))
        {
            var port = host[(portSeparator + 1)..];
            if (port.IsEmpty || port.ContainsAnyExceptInRange('0', '9'))
            {
                return StudioRequestRefusal.Host;
            }

            hostPort = port;
            host = host[..portSeparator];
        }

        const StringComparison comparison = StringComparison.OrdinalIgnoreCase;
        if (!host.Equals("localhost", comparison)
            && !host.Equals("127.0.0.1", comparison)
            && !host.Equals("[::1]", comparison))
        {
            return StudioRequestRefusal.Host;
        }

        var origins = request.Headers.Origin;
        if (!request.Headers.ContainsKey("Origin"))
        {
            // HTTP/2 extended CONNECT is excluded by the safe-method check.
            var safeMethod = HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method)
                || HttpMethods.IsOptions(request.Method);
            var websocketUpgrade = request.Headers.GetCommaSeparatedValues("Upgrade")
                .Contains("websocket", StringComparer.OrdinalIgnoreCase);
            return safeMethod && !websocketUpgrade ? StudioRequestRefusal.None : StudioRequestRefusal.Origin;
        }

        if (origins.Count != 1 || !origins[0].AsSpan().StartsWith(
                $"{request.Scheme}://", comparison))
        {
            return StudioRequestRefusal.Origin;
        }

        var authority = origins[0].AsSpan()[(request.Scheme.Length + 3)..];
        if (!authority.StartsWith(host, comparison))
        {
            return StudioRequestRefusal.Origin;
        }

        var defaultPort = request.IsHttps ? 443 : 80;
        var expectedPort = hostPort.IsEmpty ? defaultPort : ParsePort(hostPort);
        var suffix = authority[host.Length..];
        var originPort = suffix.IsEmpty ? defaultPort : suffix[0] == ':' ? ParsePort(suffix[1..]) : -1;
        return expectedPort >= 0 && expectedPort == originPort
            ? StudioRequestRefusal.None
            : StudioRequestRefusal.Origin;
    }

    private static int ParsePort(ReadOnlySpan<char> port) =>
        !port.ContainsAnyExceptInRange('0', '9') && ushort.TryParse(port, out var number) ? number : -1;

    /// <summary>Logs and answers refused requests before they reach later middleware.</summary>
    internal static IApplicationBuilder UseStudioRequestGuard(this IApplicationBuilder app)
    {
        var logger = app.ApplicationServices.GetRequiredService<ILoggerFactory>()
            .CreateLogger(typeof(StudioRequestGuard));
        return app.Use(next => async context =>
        {
            var request = context.Request;
            var refusal = Evaluate(request);
            if (refusal == StudioRequestRefusal.None)
            {
                await next(context);
                return;
            }

            logger.LogWarning(
                "Studio refused request {Method} {Path} with Host {Host} and Origin {Origin}",
                SanitizeForLog(request.Method),
                SanitizeForLog(request.Path.Value ?? string.Empty),
                SanitizeForLog(request.Headers.Host.ToString()),
                SanitizeForLog(request.Headers.Origin.ToString()));

            var hostRefused = refusal == StudioRequestRefusal.Host;
            context.Response.StatusCode = hostRefused ? StatusCodes.Status400BadRequest : StatusCodes.Status403Forbidden;
            context.Response.ContentType = "text/plain; charset=utf-8";
            await context.Response.WriteAsync(
                hostRefused
                    ? "Request refused: host not allowed. Open Studio at http://localhost or http://127.0.0.1."
                    : "Request refused: origin not allowed. Open Studio directly and reload the page.");
        });
    }

    internal static string SanitizeForLog(string value) =>
        new(value.Where(character => !char.IsControl(character) && character is not ('\u2028' or '\u2029')).Take(200).ToArray());
}
