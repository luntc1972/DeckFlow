using DeckFlow.Studio.Models;
using DeckFlow.Studio.ViewModels;
using Microsoft.AspNetCore.Components;

namespace DeckFlow.Studio.Pages;

/// <summary>Local operator page for creator profile generation.</summary>
public partial class CreatorProfile
{
    [Inject]
    private CreatorProfileCoordinator Coordinator { get; set; } = default!;

    [Inject]
    private ILogger<CreatorProfile> Logger { get; set; } = default!;

    private CreatorProfileViewModel _model = new();
    private bool _inFlight;

    private async Task RunAsync()
    {
        if (_inFlight)
        {
            return;
        }

        CancellationToken cancellationToken = Cts.Token;
        _inFlight = true;
        try
        {
            _model = await Coordinator.RunAsync(_model, cancellationToken);
        }
        catch (OperationCanceledException exception)
        {
            Logger.LogWarning(exception, "Creator profile run for {CreatorSlug} timed out or was canceled.", _model.Slug);
            _model = Failure("Creator crawl and measurement timed out after 10 minutes. Try again in a moment.");
        }
        catch (Exception exception)
        {
            Logger.LogError(exception, "Failed to run creator profile pipeline for {CreatorSlug} on {Platform}.", _model.Slug, _model.Platform);
            _model = Failure("Creator crawl and measurement failed. Check the logs and try again.");
        }
        finally
        {
            _inFlight = false;
        }
    }

    private CreatorProfileViewModel Failure(string message) => new()
    {
        Slug = _model.Slug,
        Username = _model.Username,
        Platform = _model.Platform,
        ForceRefresh = _model.ForceRefresh,
        ErrorMessage = message,
    };
}
