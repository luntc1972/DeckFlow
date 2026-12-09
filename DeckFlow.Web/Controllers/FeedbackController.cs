using DeckFlow.Web.Models;
using DeckFlow.Web.Security;
using DeckFlow.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace DeckFlow.Web.Controllers;

/// <summary>
/// Collects user feedback through the rate-limited public form and records request context for admin triage.
/// </summary>
public sealed class FeedbackController : Controller
{
    private readonly IFeedbackStore _store;
    private readonly IVersionService _versionService;

    /// <summary>
    /// Creates the feedback controller.
    /// </summary>
    public FeedbackController(IFeedbackStore store, IVersionService versionService)
    {
        _store = store;
        _versionService = versionService;
    }

    /// <summary>
    /// Renders the public feedback submission form.
    /// </summary>
    [HttpGet]
    public IActionResult Index(string? type = null)
    {
        // Why: query parameter `type` otherwise overrides the selected form field through ModelState.
        ModelState.Remove(nameof(type));
        return View(new FeedbackSubmission
        {
            Type = FeedbackType.Comment,
        });
    }

    /// <summary>
    /// Stores a public feedback submission with request context for admin triage.
    /// </summary>
    /// <param name="submission">Feedback form payload.</param>
    /// <param name="cancellationToken">Cancellation token for the store write.</param>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting("feedback-submit")]
    public async Task<IActionResult> Index(FeedbackSubmission submission, CancellationToken cancellationToken)
    {
        if (!SameOriginRequestValidator.IsValid(Request))
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { message = SameOriginRequestValidator.GetForbiddenMessage() });
        }

        ArgumentNullException.ThrowIfNull(submission);

        if (!string.IsNullOrEmpty(submission.Website))
        {
            TempData["FeedbackSuccess"] = true;
            return RedirectToAction(nameof(Index));
        }

        // Why: historical creator-removal feedback remains readable but new submissions are disabled.
        if (submission.Type == FeedbackType.CreatorRemoval)
        {
            ModelState.AddModelError(nameof(submission.Type), "The selected feedback type is invalid.");
        }

        if (!ModelState.IsValid)
        {
            return View(submission);
        }

        var context = new FeedbackRequestContext(
            Ip: HttpContext.Connection.RemoteIpAddress?.ToString(),
            UserAgent: Request.Headers.UserAgent.ToString(),
            PageUrl: Request.Headers.Referer.ToString(),
            AppVersion: _versionService.GetVersion());

        await _store.AddAsync(submission, context, cancellationToken);

        TempData["FeedbackSuccess"] = true;
        return RedirectToAction(nameof(Index));
    }
}
