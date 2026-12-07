using DeckFlow.Studio.Models;
using DeckFlow.Studio.ViewModels;
using Microsoft.AspNetCore.Components;

namespace DeckFlow.Studio.Pages;

/// <summary>Local operator page for creator profile generation.</summary>
public partial class CreatorProfile
{
    [Inject]
    private CreatorProfileCoordinator Coordinator { get; set; } = default!;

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
        finally
        {
            _inFlight = false;
        }
    }

}
