using System.Diagnostics;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Reporting;
using DeckFlow.Web.Infrastructure;
using DeckFlow.Web.Services;
using DeckFlow.Core.Integration.CategoryKnowledgeApi;
using DeckFlow.Web.Services.CategoryKnowledgeApi;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace DeckFlow.Web.Controllers.Api;

/// <summary>
/// Owner-only, read-only JSON view of the category knowledge the site already computes, for the owner's
/// local CLI. Unknown callers get 404 from the key gate; no write path is reachable.
/// </summary>
[ApiController]
[Route(CategoryKnowledgeApiRoutes.Prefix)]
[AgentApiKeyGate]
[ApiExplorerSettings(IgnoreApi = true)]
[EnableRateLimiting(CategoryKnowledgeAgentRateLimitPolicy.PolicyName)]
public sealed class CategoryKnowledgeApiController : ControllerBase
{
    private readonly ICategoryKnowledgeReader _reader;
    private readonly ILogger<CategoryKnowledgeApiController> _logger;
    private readonly CommanderQueryThrottle _commanderThrottle;

    /// <summary>
    /// Creates the controller over the category knowledge reader.
    /// </summary>
    /// <param name="reader">Read-only category knowledge source.</param>
    /// <param name="logger">Logger for per-request timing.</param>
    public CategoryKnowledgeApiController(ICategoryKnowledgeReader reader, ILogger<CategoryKnowledgeApiController> logger)
        : this(reader, logger, CommanderQueryThrottle.Shared)
    {
    }

    internal CategoryKnowledgeApiController(
        ICategoryKnowledgeReader reader,
        ILogger<CategoryKnowledgeApiController> logger,
        CommanderQueryThrottle commanderThrottle)
    {
        _reader = reader;
        _logger = logger;
        _commanderThrottle = commanderThrottle;
    }

    /// <summary>Throttle bounding concurrent commander queries; exposed so tests can pin the production sharing.</summary>
    internal CommanderQueryThrottle CommanderThrottle => _commanderThrottle;

    /// <summary>Returns the number of decks processed into the category cache.</summary>
    /// <param name="cancellationToken">Token used to cancel the query.</param>
    [HttpGet(CategoryKnowledgeApiRoutes.ProcessedDeckCount)]
    public async Task<ActionResult<CountResponse>> GetProcessedDeckCountAsync(CancellationToken cancellationToken = default)
    {
        var started = Stopwatch.GetTimestamp();
        var count = await _reader.GetProcessedDeckCountAsync(cancellationToken);
        LogServed(CategoryKnowledgeApiRoutes.ProcessedDeckCount, 1, started);
        return Ok(new CountResponse(count));
    }

    /// <summary>Returns the number of processed decks led by a commander; zero when unknown.</summary>
    /// <param name="commander">Commander name.</param>
    /// <param name="cancellationToken">Token used to cancel the query.</param>
    [HttpGet(CategoryKnowledgeApiRoutes.CommanderDeckCount)]
    public async Task<ActionResult<CountResponse>> GetCommanderDeckCountAsync([FromQuery] string? commander, CancellationToken cancellationToken = default)
    {
        if (!TryValidateName(commander, nameof(commander), required: true))
        {
            return ValidationProblem(ModelState);
        }

        var started = Stopwatch.GetTimestamp();
        var count = await _reader.GetCommanderDeckCountAsync(commander!, cancellationToken);
        LogServed(CategoryKnowledgeApiRoutes.CommanderDeckCount, 1, started);
        return Ok(new CountResponse(count));
    }

    /// <summary>Returns a commander's category rows, capped at <see cref="CategoryKnowledgeApiLimits.MaxCommanderRows"/>.</summary>
    /// <param name="commander">Commander name.</param>
    /// <param name="cancellationToken">Token used to cancel the query.</param>
    [HttpGet(CategoryKnowledgeApiRoutes.CommanderRows)]
    public async Task<ActionResult<CommanderRowsResponse>> GetCommanderRowsAsync([FromQuery] string? commander, CancellationToken cancellationToken = default)
    {
        if (!TryValidateName(commander, nameof(commander), required: true))
        {
            return ValidationProblem(ModelState);
        }

        return await WithCommanderSlotAsync<CommanderRowsResponse>(async () =>
        {
            var started = Stopwatch.GetTimestamp();
            var max = CategoryKnowledgeApiLimits.MaxCommanderRows;

            // Why: the bounded overload returns up to max + 1 rows, so one extra row signals truncation.
            // It bounds the response, not the store's peak read; the commander throttle bounds that.
            var rows = await _reader.GetCategoryRowsForCommanderAsync(commander!, max, cancellationToken);
            var truncated = rows.Count > max;
            IReadOnlyList<CategoryKnowledgeRow> capped = truncated ? rows.Take(max).ToArray() : rows;
            LogServed(CategoryKnowledgeApiRoutes.CommanderRows, capped.Count, started);
            return Ok(new CommanderRowsResponse(capped, truncated));
        }, cancellationToken);
    }

    /// <summary>Returns distinct deck counts per category for a commander; empty when unknown.</summary>
    /// <param name="commander">Commander name.</param>
    /// <param name="cancellationToken">Token used to cancel the query.</param>
    [HttpGet(CategoryKnowledgeApiRoutes.CommanderCategoryDeckCounts)]
    public async Task<ActionResult<IReadOnlyDictionary<string, int>>> GetCommanderCategoryDeckCountsAsync([FromQuery] string? commander, CancellationToken cancellationToken = default)
    {
        if (!TryValidateName(commander, nameof(commander), required: true))
        {
            return ValidationProblem(ModelState);
        }

        return await WithCommanderSlotAsync<IReadOnlyDictionary<string, int>>(async () =>
        {
            var started = Stopwatch.GetTimestamp();
            var counts = await _reader.GetCategoryDeckCountsForCommanderAsync(commander!, cancellationToken);
            LogServed(CategoryKnowledgeApiRoutes.CommanderCategoryDeckCounts, counts.Count, started);
            return Ok(counts);
        }, cancellationToken);
    }

    /// <summary>Returns cached category names for a card; empty when unknown.</summary>
    /// <param name="card">Card name.</param>
    /// <param name="cancellationToken">Token used to cancel the query.</param>
    [HttpGet(CategoryKnowledgeApiRoutes.CardCategories)]
    public async Task<ActionResult<IReadOnlyList<string>>> GetCardCategoriesAsync([FromQuery] string? card, CancellationToken cancellationToken = default)
    {
        if (!TryValidateName(card, nameof(card), required: true))
        {
            return ValidationProblem(ModelState);
        }

        var started = Stopwatch.GetTimestamp();
        var categories = await _reader.GetCategoriesAsync(card!, cancellationToken);
        LogServed(CategoryKnowledgeApiRoutes.CardCategories, categories.Count, started);
        return Ok(categories);
    }

    /// <summary>Returns per-category deck counts for a card; empty when unknown.</summary>
    /// <param name="card">Card name.</param>
    /// <param name="cancellationToken">Token used to cancel the query.</param>
    [HttpGet(CategoryKnowledgeApiRoutes.CardCategoryDeckCounts)]
    public async Task<ActionResult<IReadOnlyDictionary<string, int>>> GetCardCategoryDeckCountsAsync([FromQuery] string? card, CancellationToken cancellationToken = default)
    {
        if (!TryValidateName(card, nameof(card), required: true))
        {
            return ValidationProblem(ModelState);
        }

        var started = Stopwatch.GetTimestamp();
        var counts = await _reader.GetCategoryDeckCountsAsync(card!, cancellationToken);
        LogServed(CategoryKnowledgeApiRoutes.CardCategoryDeckCounts, counts.Count, started);
        return Ok(counts);
    }

    /// <summary>Returns deck totals for a card, optionally narrowed to one board; zero when unknown.</summary>
    /// <param name="card">Card name.</param>
    /// <param name="board">Optional board name.</param>
    /// <param name="cancellationToken">Token used to cancel the query.</param>
    [HttpGet(CategoryKnowledgeApiRoutes.CardDeckTotals)]
    public async Task<ActionResult<CardDeckTotals>> GetCardDeckTotalsAsync([FromQuery] string? card, [FromQuery] string? board = null, CancellationToken cancellationToken = default)
    {
        var cardValid = TryValidateName(card, nameof(card), required: true);
        var boardValid = TryValidateName(board, nameof(board), required: false);
        if (!cardValid || !boardValid)
        {
            return ValidationProblem(ModelState);
        }

        var started = Stopwatch.GetTimestamp();
        var totals = await _reader.GetCardDeckTotalsAsync(card!, string.IsNullOrWhiteSpace(board) ? null : board, cancellationToken);
        LogServed(CategoryKnowledgeApiRoutes.CardDeckTotals, totals.BoardDeckCounts.Count, started);
        return Ok(totals);
    }

    /// <summary>
    /// Read-only batch category lookup. POST only because the name list can exceed a query string;
    /// nothing is written.
    /// </summary>
    /// <param name="request">Names plus optional noise-reduction limits (both or neither).</param>
    /// <param name="cancellationToken">Token used to cancel the query.</param>
    [HttpPost(CategoryKnowledgeApiRoutes.CategoriesForNames)]
    public async Task<ActionResult<IReadOnlyDictionary<string, IReadOnlyList<string>>>> PostCategoriesForNamesAsync([FromBody] CategoriesForNamesRequest? request, CancellationToken cancellationToken = default)
    {
        if (!TryValidateNamesRequest(request, out var options))
        {
            return ValidationProblem(ModelState);
        }

        var started = Stopwatch.GetTimestamp();
        var names = request!.Names;
        var lookup = options is null
            ? await _reader.GetCategoriesForNamesAsync(names, cancellationToken)
            : await _reader.GetCategoriesForNamesAsync(names, options, cancellationToken);
        LogServed(CategoryKnowledgeApiRoutes.CategoriesForNames, lookup.Count, started);
        return Ok(lookup);
    }

    /// <summary>Returns qualifying canonical roles for a batch of card names on a single board.</summary>
    /// <param name="request">Card names, board, and optional inference thresholds.</param>
    /// <param name="cancellationToken">Token used to cancel the query.</param>
    [HttpPost(CategoryKnowledgeApiRoutes.BoardRolesForNames)]
    public async Task<ActionResult<IReadOnlyDictionary<string, IReadOnlyList<BoardCategoryRole>>>> PostBoardRolesForNamesAsync(
        [FromBody] BoardRolesForNamesRequest? request, CancellationToken cancellationToken = default)
    {
        var namesValid = TryValidateNames(request?.Names);
        var boardValid = TryValidateName(request?.Board, nameof(BoardRolesForNamesRequest.Board), required: true);
        if (!namesValid || !boardValid)
        {
            return ValidationProblem(ModelState);
        }

        var body = request!;
        var defaults = CategoryLookupOptions.CutLabMeaningful;
        var options = defaults with
        {
            MinimumDistinctDecks = body.MinimumDistinctDecks ?? defaults.MinimumDistinctDecks,
            MinimumRoleShare = body.MinimumRoleShare ?? defaults.MinimumRoleShare,
            MaximumRolesPerCard = body.MaximumRolesPerCard ?? defaults.MaximumRolesPerCard
        };
        var validation = options.ValidateBoardRoles(throwOnInvalid: false);
        if (validation.InvalidMinimumDistinctDecks)
        {
            ModelState.AddModelError(nameof(request.MinimumDistinctDecks), "Minimum distinct decks must be at least 1.");
        }

        if (validation.InvalidMinimumRoleShare)
        {
            ModelState.AddModelError(nameof(request.MinimumRoleShare), "Minimum role share must be 0 to 1.");
        }

        if (validation.InvalidMaximumRolesPerCard)
        {
            ModelState.AddModelError(nameof(request.MaximumRolesPerCard), "Maximum roles per card must be at least 1.");
        }

        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        return await WithCommanderSlotAsync<IReadOnlyDictionary<string, IReadOnlyList<BoardCategoryRole>>>(async () =>
        {
            var started = Stopwatch.GetTimestamp();
            var lookup = await _reader.GetBoardRolesForNamesAsync(body.Names, body.Board, options, cancellationToken);
            LogServed(CategoryKnowledgeApiRoutes.BoardRolesForNames, lookup.Count, started);
            return Ok(lookup);
        }, cancellationToken);
    }

    private async Task<ActionResult<T>> WithCommanderSlotAsync<T>(Func<Task<ActionResult<T>>> query, CancellationToken cancellationToken)
    {
        if (!await _commanderThrottle.TryEnterAsync(cancellationToken))
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        try
        {
            return await query();
        }
        finally
        {
            _commanderThrottle.Release();
        }
    }

    private bool TryValidateName(string? value, string field, bool required)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            if (required)
            {
                ModelState.AddModelError(field, $"'{field}' is required.");
            }

            return !required;
        }

        if (value.Length > CategoryKnowledgeApiLimits.MaxNameLength)
        {
            ModelState.AddModelError(field, $"'{field}' exceeds {CategoryKnowledgeApiLimits.MaxNameLength} characters.");
            return false;
        }

        return true;
    }

    private bool TryValidateNamesRequest(CategoriesForNamesRequest? request, out CategoryLookupOptions? options)
    {
        options = null;
        if (!TryValidateNames(request?.Names))
        {
            return false;
        }

        var share = request!.MinimumObservationShare;
        var maxPerCard = request.MaximumCategoriesPerCard;
        if (share is null && maxPerCard is null)
        {
            return true;
        }

        if (share is null || maxPerCard is null)
        {
            ModelState.AddModelError(nameof(CategoriesForNamesRequest.MinimumObservationShare), "Set both lookup options or neither.");
            return false;
        }

        if (!(share.Value >= 0 && share.Value <= 1) || maxPerCard.Value < 1)
        {
            ModelState.AddModelError(nameof(CategoriesForNamesRequest.MinimumObservationShare), "Share must be 0 to 1 and the per-card maximum at least 1.");
            return false;
        }

        options = new CategoryLookupOptions(share.Value, maxPerCard.Value);
        return true;
    }

    private bool TryValidateNames(IReadOnlyList<string>? names)
    {
        if (names is null || names.Count == 0)
        {
            ModelState.AddModelError(nameof(CategoriesForNamesRequest.Names), "At least one name is required.");
            return false;
        }

        if (names.Count > CategoryKnowledgeApiLimits.MaxNames)
        {
            ModelState.AddModelError(nameof(CategoriesForNamesRequest.Names), $"At most {CategoryKnowledgeApiLimits.MaxNames} names are allowed.");
            return false;
        }

        if (names.Any(name => string.IsNullOrWhiteSpace(name) || name.Length > CategoryKnowledgeApiLimits.MaxNameLength))
        {
            ModelState.AddModelError(nameof(CategoriesForNamesRequest.Names), $"Every name must be non-blank and at most {CategoryKnowledgeApiLimits.MaxNameLength} characters.");
            return false;
        }

        return true;
    }

    private void LogServed(string route, int itemCount, long started)
        => _logger.LogInformation(
            "Category knowledge API {Route} returned {ItemCount} items in {ElapsedMs} ms",
            route,
            itemCount,
            (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds);
}
