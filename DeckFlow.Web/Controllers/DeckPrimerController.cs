using Microsoft.AspNetCore.Mvc;
using System.Net;
using System.Threading.Tasks;
using DeckFlow.Core.Commander;
using DeckFlow.Web.Infrastructure;
using DeckFlow.Web.Models;
using DeckFlow.Web.Services;
using DeckFlow.Web.Services.FeatureFlags;

namespace DeckFlow.Web.Controllers;

/// <summary>
/// Serves the deck-primer MVC workflow pages.
/// </summary>
public sealed class DeckPrimerController : DeckToolControllerBase
{
    private const string CorruptedZipMessage = "The uploaded zip contains an incomplete response payload. Re-export from the originating session or paste a fresh response.";
    private readonly IDeckPrimerPacketService _deckPrimerPacketService;
    private readonly PacketSessionCache _packetCache;
    private readonly ILogger<DeckPrimerController> _logger;
    private readonly ICommanderRulesetProvider _rulesetProvider;
    private readonly IFeatureFlagCache? _flagCache;

    /// <summary>
    /// Creates the deck-primer controller.
    /// </summary>
    public DeckPrimerController(
        IDeckPrimerPacketService deckPrimerPacketService,
        PacketSessionCache packetCache,
        ILogger<DeckPrimerController> logger,
        IFeatureFlagCache? flagCache = null,
        ICommanderRulesetProvider? rulesetProvider = null)
    {
        ArgumentNullException.ThrowIfNull(deckPrimerPacketService);
        ArgumentNullException.ThrowIfNull(packetCache);
        ArgumentNullException.ThrowIfNull(logger);

        _deckPrimerPacketService = deckPrimerPacketService;
        _packetCache = packetCache;
        _logger = logger;
        _rulesetProvider = rulesetProvider ?? new EmbeddedCommanderRulesetProvider();
        _flagCache = flagCache;
    }

    private bool IsStaleDetectionEnabled()
        => _flagCache is not null
            && _flagCache.Snapshot().TryGetValue(DeckPrimerPacketService.StaleFlag, out var on)
            && on;

    /// <summary>
    /// Renders the staged deck-primer workflow.
    /// </summary>
    [HttpGet("/deck-primer")]
    [FeatureFlagGate("tool.deck-primer.enabled")]
    public IActionResult DeckPrimer()
    {
        var defaultBracket = CommanderBracketCatalog.FindByNumber(4)?.Value ?? string.Empty;
        return View("DeckPrimer", new DeckPrimerViewModel
        {
            ActiveTab = DeckPageTab.DeckPrimer,
            Request = new DeckPrimerRequest
            {
                TargetCommanderBracket = defaultBracket,
            },
        });
    }

    /// <summary>
    /// Processes a deck-primer workflow postback and regenerates the selected AI prompt.
    /// </summary>
    /// <param name="request">Current primer workflow request.</param>
    [HttpPost("/deck-primer")]
    [FeatureFlagGate("tool.deck-primer.enabled")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeckPrimer(DeckPrimerRequest request)
    {
        request ??= new DeckPrimerRequest();

        try
        {
            request.TargetCommanderBracket = LiveBracketValidator.Normalize(request.TargetCommanderBracket, _rulesetProvider.Ruleset);
            var result = await _deckPrimerPacketService.BuildAsync(request, HttpContext.RequestAborted);
            var selectedPlatformKey = AiPlatform.Normalize(request.TargetAiPlatform).Key;
            var staleDetectionEnabled = IsStaleDetectionEnabled();
            return View("DeckPrimer", new DeckPrimerViewModel
            {
                ActiveTab = DeckPageTab.DeckPrimer,
                Request = request,
                InputSummary = result.InputSummary,
                SuggestedChatTitle = result.SuggestedChatTitle,
                PrimerPromptText = result.PromptTextsByPlatform.GetValueOrDefault(selectedPlatformKey) ?? string.Empty,
                StaleDetectionEnabled = staleDetectionEnabled,
                GeneratedPrimerHash = staleDetectionEnabled ? result.DeckMultisetHash : null,
                IsStale = false,
                ChangedCardCount = null,
                TimingSummary = result.TimingSummary,
                ImportWarning = result.ImportWarning,
            });
        }
        catch (InvalidOperationException exception)
        {
            _logger.LogInformation(exception, "Deck-primer packet generation failed validation.");
            return View("DeckPrimer", new DeckPrimerViewModel
            {
                ActiveTab = DeckPageTab.DeckPrimer,
                Request = request,
                ErrorMessage = exception.Message,
            });
        }
        catch (HttpRequestException exception)
        {
            _logger.LogWarning(exception, "Deck-primer packet generation hit an upstream dependency.");
            return View("DeckPrimer", new DeckPrimerViewModel
            {
                ActiveTab = DeckPageTab.DeckPrimer,
                Request = request,
                ErrorMessage = UpstreamErrorMessageBuilder.BuildScryfallMessage(exception),
            });
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Deck-primer packet generation failed unexpectedly.");
            return View("DeckPrimer", new DeckPrimerViewModel
            {
                ActiveTab = DeckPageTab.DeckPrimer,
                Request = request,
                ErrorMessage = "Deck primer generation failed unexpectedly. Try again shortly.",
            });
        }
    }

    /// <summary>
    /// Builds and downloads a deck-primer packet zip for the current workflow request.
    /// </summary>
    /// <param name="request">Current deck-primer workflow request.</param>
    [HttpPost("/deck-primer/download")]
    [FeatureFlagGate("tool.deck-primer.enabled")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeckPrimerDownload(DeckPrimerRequest request)
    {
        request ??= new DeckPrimerRequest();

        try
        {
            request.TargetCommanderBracket = LiveBracketValidator.Normalize(request.TargetCommanderBracket, _rulesetProvider.Ruleset);
            var cacheKey = await _deckPrimerPacketService.TryComputeCacheKeyAsync(request, HttpContext.RequestAborted);
            DeckPrimerPacketResult? result = null;
            if (cacheKey is not null
                && _packetCache.TryGet<DeckPrimerPacketResult>(cacheKey, out var cachedResult)
                && cachedResult is not null)
            {
                result = cachedResult;
            }

            result ??= await _deckPrimerPacketService.BuildAsync(request, HttpContext.RequestAborted);
            var bytes = PacketArtifactStore.BuildPrimerZip(
                request,
                result.InputSummary,
                result.RequestContextText,
                result.PromptTextsByPlatform.GetValueOrDefault("ChatGPT"),
                result.PromptTextsByPlatform.GetValueOrDefault("Claude"),
                result.PromptTextsByPlatform.GetValueOrDefault("Gemini"),
                result.DecklistText,
                PacketArtifactStore.OriginalDeckTextOrNull(request.DeckSource),
                IsStaleDetectionEnabled() ? result.DeckMultisetHash : null);
            var fileName = PacketArtifactStore.SuggestPrimerZipFileName(
                !string.IsNullOrWhiteSpace(request.DeckName) ? request.DeckName.Trim() : result.ResolvedCommanderName,
                request.TargetAiPlatform);
            Response.Headers["X-DeckFlow-Filename"] = fileName;
            return File(bytes, "application/zip", fileName);
        }
        catch (InvalidOperationException exception)
        {
            _logger.LogInformation(exception, "Deck-primer packet download failed validation.");
            return View("DeckPrimer", new DeckPrimerViewModel
            {
                ActiveTab = DeckPageTab.DeckPrimer,
                Request = request,
                ErrorMessage = exception.Message,
            });
        }
        catch (HttpRequestException exception)
        {
            _logger.LogWarning(exception, "Deck-primer packet download hit an upstream dependency.");
            return View("DeckPrimer", new DeckPrimerViewModel
            {
                ActiveTab = DeckPageTab.DeckPrimer,
                Request = request,
                ErrorMessage = UpstreamErrorMessageBuilder.BuildScryfallMessage(exception),
            });
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Deck-primer packet download failed unexpectedly.");
            return View("DeckPrimer", new DeckPrimerViewModel
            {
                ActiveTab = DeckPageTab.DeckPrimer,
                Request = request,
                ErrorMessage = "Deck primer download failed unexpectedly. Try again shortly.",
            });
        }
    }

    /// <summary>
    /// Restores a deck-primer workflow from a previously downloaded packet zip.
    /// </summary>
    /// <param name="zipFile">Packet zip uploaded from a prior deck-primer session.</param>
    /// <param name="request">Current primer workflow request posted by the page form.</param>
    [HttpPost("/deck-primer/upload")]
    [FeatureFlagGate("tool.deck-primer.enabled")]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(11 * 1024 * 1024)]
    public async Task<IActionResult> DeckPrimerUpload(IFormFile zipFile, DeckPrimerRequest request)
    {
        request ??= new DeckPrimerRequest();
        if (zipFile is null || zipFile.Length == 0)
        {
            return View("DeckPrimer", new DeckPrimerViewModel
            {
                ActiveTab = DeckPageTab.DeckPrimer,
                Request = new DeckPrimerRequest
                {
                    TargetCommanderBracket = CommanderBracketCatalog.FindByNumber(4)?.Value ?? string.Empty,
                },
                ErrorMessage = "Choose a .zip file produced by Download to import."
            });
        }

        if (!string.Equals(Path.GetExtension(zipFile.FileName), ".zip", StringComparison.OrdinalIgnoreCase))
        {
            return View("DeckPrimer", new DeckPrimerViewModel
            {
                ActiveTab = DeckPageTab.DeckPrimer,
                Request = new DeckPrimerRequest
                {
                    TargetCommanderBracket = CommanderBracketCatalog.FindByNumber(4)?.Value ?? string.Empty,
                },
                ErrorMessage = "Only .zip files produced by Download are accepted."
            });
        }

        var staleDetectionEnabled = IsStaleDetectionEnabled();
        var userSuppliedCurrentDeck = !string.IsNullOrWhiteSpace(request.DeckText);
        var userSuppliedUploadDeck = staleDetectionEnabled
            ? userSuppliedCurrentDeck
            : !string.IsNullOrWhiteSpace(request.DeckSource);
        var submittedDeckText = request.DeckText;
        var activeRequest = staleDetectionEnabled ? request : new DeckPrimerRequest();
        string? bracketNotice = null;
        try
        {
            using var stream = zipFile.OpenReadStream();
            var restore = PacketArtifactStore.LoadPrimerFromZip(stream, activeRequest);
            bracketNotice = restore.BracketNotice;
            if (!staleDetectionEnabled && userSuppliedUploadDeck)
            {
                activeRequest.DeckText = submittedDeckText;
                activeRequest.DeckUrl = request.DeckUrl;
                activeRequest.DeckInputSource = request.DeckInputSource;
            }
            else if (!userSuppliedUploadDeck && !string.IsNullOrWhiteSpace(restore.GenerationDeckSnapshotText))
            {
                activeRequest.DeckText = restore.GenerationDeckSnapshotText.TrimEnd();
                activeRequest.DeckInputSource = DeckInputSource.PasteText;
            }

            if (!staleDetectionEnabled)
            {
                if (activeRequest.TargetCommanderBracketTier is null && bracketNotice is not null)
                {
                    return View("DeckPrimer", new DeckPrimerViewModel
                    {
                        ActiveTab = DeckPageTab.DeckPrimer,
                        Request = activeRequest,
                        ImportWarning = bracketNotice,
                    });
                }

                var result = await _deckPrimerPacketService.BuildAsync(activeRequest, HttpContext.RequestAborted);
                var selectedPlatformKey = AiPlatform.Normalize(activeRequest.TargetAiPlatform).Key;
                return View("DeckPrimer", new DeckPrimerViewModel
                {
                    ActiveTab = DeckPageTab.DeckPrimer,
                    Request = activeRequest,
                    InputSummary = result.InputSummary,
                    SuggestedChatTitle = result.SuggestedChatTitle,
                    PrimerPromptText = result.PromptTextsByPlatform.GetValueOrDefault(selectedPlatformKey) ?? string.Empty,
                    TimingSummary = result.TimingSummary,
                    ImportWarning = bracketNotice is null ? result.ImportWarning : $"{bracketNotice} {result.ImportWarning}".TrimEnd(),
                });
            }

            var restoredPlatformKey = AiPlatform.Normalize(request.TargetAiPlatform).Key;
            var restoredPrimerPromptText = restore.PrimerPromptTextsByPlatform.GetValueOrDefault(restoredPlatformKey)
                ?? restore.PrimerPromptTextsByPlatform.Values.FirstOrDefault()
                ?? string.Empty;
            PrimerStaleness staleness;
            if (userSuppliedCurrentDeck)
            {
                var currentEntries = _deckPrimerPacketService.TryParseDeckTextLocal(submittedDeckText);
                var savedEntries = _deckPrimerPacketService.TryParseDeckTextLocal(restore.GenerationDeckSnapshotText);
                staleness = _deckPrimerPacketService.EvaluateStaleness(restore.GeneratedPrimerHash, currentEntries, savedEntries);
            }
            else
            {
                staleness = new PrimerStaleness(IsStale: false, ChangedCardCount: null, CurrentDeckHash: null);
            }

            return View("DeckPrimer", new DeckPrimerViewModel
            {
                ActiveTab = DeckPageTab.DeckPrimer,
                Request = request,
                InputSummary = restore.InputSummary,
                ImportWarning = bracketNotice,
                StalePromptRuleset = StalePromptRuleset.DetectForStoredPrompts(
                    restore.CommanderRulesetId,
                    _rulesetProvider.Ruleset.RulesetId,
                    restoredPrimerPromptText),
                PrimerPromptText = restoredPrimerPromptText,
                StaleDetectionEnabled = true,
                GeneratedPrimerHash = restore.GeneratedPrimerHash,
                IsStale = staleness.IsStale,
                ChangedCardCount = staleness.ChangedCardCount,
            });
        }
        catch (InvalidOperationException exception)
        {
            _logger.LogInformation(exception, "Deck-primer packet upload failed validation.");
            var errorMessage = exception.Message == ResponseParsers.TruncatedResponseMessage ? CorruptedZipMessage : exception.Message;
            return View("DeckPrimer", new DeckPrimerViewModel
            {
                ActiveTab = DeckPageTab.DeckPrimer,
                Request = new DeckPrimerRequest
                {
                    TargetCommanderBracket = CommanderBracketCatalog.FindByNumber(4)?.Value ?? string.Empty,
                },
                ImportWarning = bracketNotice,
                ErrorMessage = errorMessage,
            });
        }
        catch (InvalidDataException)
        {
            return View("DeckPrimer", new DeckPrimerViewModel
            {
                ActiveTab = DeckPageTab.DeckPrimer,
                Request = new DeckPrimerRequest
                {
                    TargetCommanderBracket = CommanderBracketCatalog.FindByNumber(4)?.Value ?? string.Empty,
                },
                ErrorMessage = "The uploaded file is not a valid .zip archive."
            });
        }
        catch (HttpRequestException exception)
        {
            _logger.LogWarning(exception, "Deck-primer packet upload hit an upstream dependency.");
            return View("DeckPrimer", new DeckPrimerViewModel
            {
                ActiveTab = DeckPageTab.DeckPrimer,
                Request = activeRequest,
                ImportWarning = bracketNotice,
                ErrorMessage = UpstreamErrorMessageBuilder.BuildScryfallMessage(exception),
            });
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Deck-primer packet upload failed unexpectedly.");
            return View("DeckPrimer", new DeckPrimerViewModel
            {
                ActiveTab = DeckPageTab.DeckPrimer,
                Request = new DeckPrimerRequest
                {
                    TargetCommanderBracket = CommanderBracketCatalog.FindByNumber(4)?.Value ?? string.Empty,
                },
                ImportWarning = bracketNotice,
                ErrorMessage = "Deck primer upload failed unexpectedly. Try again shortly.",
            });
        }
    }
}
