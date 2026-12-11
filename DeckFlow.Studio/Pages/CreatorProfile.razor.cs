using DeckFlow.Studio.Models;
using DeckFlow.Studio.Services;
using DeckFlow.Studio.ViewModels;
using Microsoft.AspNetCore.Components;

namespace DeckFlow.Studio.Pages;

/// <summary>Local operator page for creator profile generation.</summary>
public sealed partial class CreatorProfile
{
    [Inject]
    private CreatorProfileCoordinator Coordinator { get; set; } = default!;

    [Inject]
    private CreatorManagementCoordinator CreatorsCoordinator { get; set; } = default!;

    [Inject]
    private CreatorProfileLinkService ProfileLinks { get; set; } = default!;

    [Inject]
    private ILogger<CreatorProfile> Logger { get; set; } = default!;

    /// <summary>Gets or sets the creator slug supplied on first navigation.</summary>
    [Parameter]
    [SupplyParameterFromQuery(Name = "slug")]
    public string? Slug { get; set; }

    private IReadOnlyList<CreatorPickerOption> _creators = [];

    /// <inheritdoc />
    protected override async Task OnInitializedAsync()
    {
        try
        {
            var creators = await CreatorsCoordinator.ListCreatorsAsync(Cts.Token);
            var slugs = await CreatorsCoordinator.ResolveCanonicalSlugsAsync(creators, Cts.Token);
            _creators = creators.Where(creator => slugs.ContainsKey(creator.Id))
                .Select(creator => new CreatorPickerOption(creator.DisplayName, CreatorProfileLinkService.NormalizeSlug(slugs[creator.Id])))
                .Where(creator => creator.Slug.Length > 0)
                .OrderBy(creator => creator.DisplayName, StringComparer.OrdinalIgnoreCase)
                .DistinctBy(creator => creator.Slug, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            Logger.LogWarning(exception, "Could not load saved creators for profile picker");
            _creators = [];
        }

        if (!string.IsNullOrWhiteSpace(Slug))
        {
            await PickCreatorAsync(Slug);
        }
    }

    private async Task PickCreatorAsync(string slug)
    {
        if (string.IsNullOrWhiteSpace(slug))
        {
            return;
        }

        _model.Slug = CreatorProfileLinkService.NormalizeSlug(slug);
        var source = await ProfileLinks.GetSourceAsync(_model.Slug, Cts.Token);
        if (source is not null)
        {
            _model.Username = source.ProfileUsername;
            _model.Platform = source.Platform;
        }
    }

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
