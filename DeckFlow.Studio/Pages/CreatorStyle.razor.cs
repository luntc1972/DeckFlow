using DeckFlow.Core.Content;
using DeckFlow.Studio.Models;
using DeckFlow.Studio.ViewModels;
using Microsoft.AspNetCore.Components;

namespace DeckFlow.Studio.Pages;

/// <summary>Operator surface for building creator-style critique packets.</summary>
public partial class CreatorStyle
{
    [Inject]
    private CreatorStyleCoordinator Coordinator { get; set; } = default!;

    [Inject]
    private ILogger<CreatorStyle> Logger { get; set; } = default!;

    private readonly CreatorStyleRequest _request = new();
    private IReadOnlyList<CreatorStyleProfileSummary> _creators = Array.Empty<CreatorStyleProfileSummary>();
    private bool _loading = true;
    private bool _inFlight;
    private string? _notice;
    private string? _artifact;

    /// <summary>Loads the available creator picker.</summary>
    protected override async Task OnInitializedAsync()
    {
        try
        {
            _creators = await Coordinator.GetAvailableCreatorsAsync(Cts.Token);
            if (_creators.Count == 0)
            {
                _notice = CreatorStyleCoordinator.NoProfilesSeededMessage;
            }
        }
        catch (Exception exception)
        {
            Logger.LogError(exception, "Failed to load creator-style profiles.");
            _notice = "Could not load creator style profiles. Try again.";
        }
        finally
        {
            _loading = false;
        }
    }

    private async Task BuildAsync()
    {
        if (_loading || _inFlight)
        {
            return;
        }

        _inFlight = true;
        _notice = null;
        _artifact = null;
        try
        {
            var cancellationToken = Cts.Token;
            _creators = await Coordinator.GetAvailableCreatorsAsync(cancellationToken);
            var result = await Coordinator.BuildAsync(_request, _creators, cancellationToken);
            _notice = result.Notice;
            _artifact = result.ArtifactText;
        }
        catch (OperationCanceledException)
        {
            Logger.LogWarning("Creator-style packet build canceled for creator {CreatorSlug}.", _request.CreatorSlug);
            _notice = "The request was canceled before a critique could be generated. Try again.";
        }
        catch (Exception exception)
        {
            Logger.LogError(exception, "Failed to build creator-style critique packet.");
            _notice = "Something went wrong building the critique packet. Try again in a few minutes.";
        }
        finally
        {
            _inFlight = false;
        }
    }
}
