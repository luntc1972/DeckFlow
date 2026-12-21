using DeckFlow.Hosting.Analytics;
using DeckFlow.Web.Models.Admin;
using DeckFlow.Web.Security;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;

namespace DeckFlow.Web.Controllers.Admin;

/// <summary>
/// Operator UI for /Admin/Analytics. Renders the top-routes table for a chosen time
/// window (today / 7d / 30d / all-time) per ANLY-04, with each row showing hit count,
/// unique-IP count, error rate, and an inline SVG sparkline (ANLY-05).
/// BasicAuth gating is provided by the existing /Admin path branch in Program.cs
/// (ADMIN-03); no per-action [Authorize] attribute is needed.
/// </summary>
[Route("Admin/Analytics")]
public sealed class AdminAnalyticsController : Controller
{
    private const string StatusCacheKey = "admin.analytics.status.v1";

    private readonly RequestMetricsReader _reader;
    private readonly ILogger<AdminAnalyticsController> _logger;
    private readonly IMemoryCache _memoryCache;

    /// <summary>Initializes a new instance of <see cref="AdminAnalyticsController"/>.</summary>
    /// <param name="reader">Reads the analytics aggregates from the shared metrics database.</param>
    /// <param name="logger">Structured logger.</param>
    /// <param name="memoryCache">5-second status payload cache.</param>
    public AdminAnalyticsController(RequestMetricsReader reader, ILogger<AdminAnalyticsController> logger, IMemoryCache memoryCache)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(memoryCache);
        _reader = reader;
        _logger = logger;
        _memoryCache = memoryCache;
    }

    /// <summary>
    /// GET /Admin/Analytics — renders the top-routes analytics table for the selected window.
    /// Invalid <paramref name="range"/> values fall back to "7d" per D-16.
    /// </summary>
    /// <param name="range">Time window: today, 7d, 30d, or all.</param>
    /// <param name="cancellationToken">Request cancellation token.</param>
    [HttpGet("")]
    public async Task<IActionResult> Index(string range = "7d", CancellationToken cancellationToken = default)
    {
        var normalized = AdminAnalyticsViewModel.AllowedRanges.Contains(range) ? range : "7d";

        IReadOnlyList<RequestMetricsRouteRow> rows = Array.Empty<RequestMetricsRouteRow>();
        try
        {
            rows = await _reader.LoadRowsAsync(normalized, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "AdminAnalyticsController.Index query failed for range {Range}.", normalized);
        }

        var vm = new AdminAnalyticsViewModel
        {
            Range = normalized,
            Routes = rows,
        };
        return View(vm);
    }

    /// <summary>
    /// GET /Admin/Analytics/status — JSON revision token used by the in-page poller for auto-refresh.
    /// Same-origin gated; results cached 5s in IMemoryCache to absorb fan-out from the 15s poller.
    /// Returns { metricsRevision: "&lt;maxDay&gt;|&lt;sumHits&gt;" }. SQLite local-dev returns "|0".
    /// On query failure returns a stable fallback "|err" so the poller does not loop on transient DB hiccups.
    /// </summary>
    [HttpGet("status")]
    public async Task<IActionResult> Status(CancellationToken cancellationToken)
    {
        if (!SameOriginRequestValidator.IsValid(Request))
        {
            return StatusCode(
                StatusCodes.Status403Forbidden,
                new { Message = "This endpoint only accepts same-origin browser requests." });
        }

        var payload = await _memoryCache.GetOrCreateAsync(StatusCacheKey, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(5);
            var revision = await _reader.GetMetricsRevisionAsync(cancellationToken).ConfigureAwait(false);
            return new AnalyticsStatusPayload(revision);
        }).ConfigureAwait(false);

        return Json(payload);
    }

    /// <summary>Returns the current metrics revision so the analytics admin page can detect refreshed data.</summary>
    private sealed record AnalyticsStatusPayload(string MetricsRevision);
}
