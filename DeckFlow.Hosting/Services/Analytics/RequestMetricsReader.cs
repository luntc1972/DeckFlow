using System.Globalization;
using DeckFlow.Core.Storage;
using Npgsql;

namespace DeckFlow.Hosting.Analytics;

/// <summary>
/// Reads the <c>request_metrics</c> aggregates written by <c>RequestMetricsStore</c> for the
/// operator analytics page. Postgres-only (D-01); SQLite local-dev yields empty results and a
/// stable revision token.
/// </summary>
public sealed class RequestMetricsReader
{
    private const int TopRouteLimit = 50;   // D-17: top 50 by hit_count DESC
    private const int SparklineDays = 14;   // D-18: 14-day sparkline window

    private readonly Func<RelationalDatabaseConnection> _connectionFactory;
    private readonly ILogger _logger;

    /// <summary>Initializes a new instance of <see cref="RequestMetricsReader"/>.</summary>
    /// <param name="connectionFactory">Resolves the analytics connection descriptor for each operation.</param>
    /// <param name="logger">Structured logger used for the status fallback.</param>
    public RequestMetricsReader(Func<RelationalDatabaseConnection> connectionFactory, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(connectionFactory);
        ArgumentNullException.ThrowIfNull(logger);
        _connectionFactory = connectionFactory;
        _logger = logger;
    }

    /// <summary>
    /// Returns "&lt;maxDay&gt;|&lt;sumHits&gt;". SQLite local-dev returns "|0"; a query failure
    /// returns the stable fallback "|err" so the poller does not loop on transient DB hiccups.
    /// </summary>
    /// <param name="ct">Cancellation token.</param>
    public async Task<string> GetMetricsRevisionAsync(CancellationToken ct = default)
    {
        var connInfo = _connectionFactory();
        if (!connInfo.IsPostgres)
        {
            // Local-dev SQLite — analytics is Postgres-only (D-01). Stable token => no reload loop.
            return "|0";
        }

        try
        {
            await using var conn = (NpgsqlConnection)connInfo.CreateConnection();
            await conn.OpenAsync(ct).ConfigureAwait(false);

            // Token: MAX(day_utc) flips at midnight UTC; SUM(hit_count) increments on every flushed batch.
            // Either change flips the revision string and triggers a single full-page reload in the poller.
            const string sql = "SELECT COALESCE(MAX(day_utc)::text, ''), COALESCE(SUM(hit_count), 0) FROM request_metrics;";
            await using var cmd = new NpgsqlCommand(sql, conn);
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            if (!await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                return "|0";
            }

            var maxDay = reader.IsDBNull(0) ? string.Empty : reader.GetString(0);
            var sumHits = reader.IsDBNull(1) ? 0L : reader.GetInt64(1);
            return $"{maxDay}|{sumHits.ToString(CultureInfo.InvariantCulture)}";
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "AdminAnalyticsController.GetMetricsRevisionAsync failed.");
            return "|err";
        }
    }

    /// <summary>Loads the top routes for a whitelisted range (today, 7d, 30d, anything else = all-time).</summary>
    /// <param name="range">Whitelisted range token; never user-interpolated into SQL.</param>
    /// <param name="ct">Cancellation token.</param>
    public async Task<IReadOnlyList<RequestMetricsRouteRow>> LoadRowsAsync(string range, CancellationToken ct = default)
    {
        // Mirror RequestMetricsStore: acquire the same Postgres connection the store writes to.
        var connInfo = _connectionFactory();
        if (!connInfo.IsPostgres)
        {
            // Analytics is Postgres-only (D-01). Local-dev SQLite renders an empty page.
            return Array.Empty<RequestMetricsRouteRow>();
        }

        // Build the WHERE clause from the whitelisted range value — no user input interpolated.
        var whereClause = range switch
        {
            "today" => "WHERE day_utc = CURRENT_DATE",
            "7d" => "WHERE day_utc >= CURRENT_DATE - INTERVAL '6 days'",
            "30d" => "WHERE day_utc >= CURRENT_DATE - INTERVAL '29 days'",
            _ => "",   // all-time — no filter
        };

        await using var conn = (NpgsqlConnection)connInfo.CreateConnection();
        await conn.OpenAsync(ct).ConfigureAwait(false);

        // (1) Top-N routes by hits in the selected window + error counts for error_rate.
        var topRoutesSql = $"""
            SELECT route_key,
                   SUM(hit_count)::bigint   AS hits,
                   SUM(error_count)::bigint AS errors
              FROM request_metrics
              {whereClause}
             GROUP BY route_key
             ORDER BY hits DESC
             LIMIT @limit;
            """;

        var topRoutes = new List<(string RouteKey, long Hits, long Errors)>(TopRouteLimit);
        await using (var cmd = new NpgsqlCommand(topRoutesSql, conn))
        {
            cmd.Parameters.AddWithValue("limit", TopRouteLimit);
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                topRoutes.Add((reader.GetString(0), reader.GetInt64(1), reader.GetInt64(2)));
            }
        }

        if (topRoutes.Count == 0)
        {
            return Array.Empty<RequestMetricsRouteRow>();
        }

        var routeKeys = topRoutes.Select(r => r.RouteKey).ToArray();

        // (2) Unique-IP counts per route_key over the selected window.
        // Switch over the whitelisted range value — no user input reaches SQL (T-08-18).
        var ipSql = range switch
        {
            "today" => "SELECT route_key, COUNT(DISTINCT ip_hash)::bigint FROM request_metric_ip_seen WHERE day_utc = CURRENT_DATE AND route_key = ANY(@routeKeys) GROUP BY route_key;",
            "7d" => "SELECT route_key, COUNT(DISTINCT ip_hash)::bigint FROM request_metric_ip_seen WHERE day_utc >= CURRENT_DATE - INTERVAL '6 days' AND route_key = ANY(@routeKeys) GROUP BY route_key;",
            "30d" => "SELECT route_key, COUNT(DISTINCT ip_hash)::bigint FROM request_metric_ip_seen WHERE day_utc >= CURRENT_DATE - INTERVAL '29 days' AND route_key = ANY(@routeKeys) GROUP BY route_key;",
            _ => "SELECT route_key, COUNT(DISTINCT ip_hash)::bigint FROM request_metric_ip_seen WHERE route_key = ANY(@routeKeys) GROUP BY route_key;",
        };

        var ipCounts = new Dictionary<string, long>(StringComparer.Ordinal);
        await using (var cmd = new NpgsqlCommand(ipSql, conn))
        {
            cmd.Parameters.AddWithValue("routeKeys", routeKeys);
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                ipCounts[reader.GetString(0)] = reader.GetInt64(1);
            }
        }

        // (3) Per-day hit counts over the last 14 days for sparklines — always 14-day window
        // regardless of the selected range filter (D-18).
        const string sparkSql = """
            SELECT route_key, day_utc, SUM(hit_count)::bigint
              FROM request_metrics
             WHERE day_utc >= CURRENT_DATE - INTERVAL '13 days'
               AND route_key = ANY(@routeKeys)
             GROUP BY route_key, day_utc;
            """;

        var perDay = new Dictionary<string, int[]>(StringComparer.Ordinal);
        foreach (var key in routeKeys)
        {
            perDay[key] = new int[SparklineDays];
        }

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        await using (var cmd = new NpgsqlCommand(sparkSql, conn))
        {
            cmd.Parameters.AddWithValue("routeKeys", routeKeys);
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                var key = reader.GetString(0);
                var day = DateOnly.FromDateTime(reader.GetDateTime(1));
                var count = (int)Math.Min(int.MaxValue, reader.GetInt64(2));
                // index 13 = today, index 0 = 13 days ago
                var dayIndex = SparklineDays - 1 - (today.DayNumber - day.DayNumber);
                if (dayIndex >= 0 && dayIndex < SparklineDays && perDay.TryGetValue(key, out var arr))
                {
                    arr[dayIndex] = count;
                }
            }
        }

        // Compose rows preserving topRoutes ordering (hit_count DESC).
        var result = new RequestMetricsRouteRow[topRoutes.Count];
        for (var i = 0; i < topRoutes.Count; i++)
        {
            var t = topRoutes[i];
            var errorRate = t.Hits > 0 ? (double)t.Errors / t.Hits : 0.0;
            ipCounts.TryGetValue(t.RouteKey, out var uniqueIps);
            var hitsByDay = perDay.TryGetValue(t.RouteKey, out var arr) ? arr : new int[SparklineDays];
            result[i] = new RequestMetricsRouteRow(
                RouteKey: t.RouteKey,
                Hits: t.Hits,
                UniqueIps: uniqueIps,
                ErrorRate: errorRate,
                HitsByDay: hitsByDay);
        }

        return result;
    }
}
