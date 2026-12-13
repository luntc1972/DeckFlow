using DeckFlow.Core.Content;
using DeckFlow.Studio.ViewModels;
using Microsoft.AspNetCore.Components;

namespace DeckFlow.Studio.Pages;

/// <summary>Lists saved deck builders and their cached deck counts.</summary>
public sealed partial class DeckBuilders
{
    [Inject]
    private ICreatorProfileSourceStore Sources { get; set; } = default!;

    [Inject]
    private ICreatorDeckCacheStore DeckCache { get; set; } = default!;

    [Inject]
    private ICreatorDeckCurationStore DeckCuration { get; set; } = default!;

    [Inject]
    private ILogger<DeckBuilders> Logger { get; set; } = default!;

    private IReadOnlyList<(CreatorProfileBuilderSummary Builder, int DeckCount, int IncludedCount)>? _rows;
    private bool _loadFailed;

    /// <inheritdoc />
    protected override async Task OnInitializedAsync()
    {
        var cancellationToken = Cts.Token;
        try
        {
            // Why: The builder store also holds profiles without a YouTube creator.
            var builders = await Sources.ListBuildersAsync(cancellationToken);
            // Why: A cached row represents one deck even when several accounts list it.
            var rows = new List<(CreatorProfileBuilderSummary Builder, int DeckCount, int IncludedCount)>(builders.Count);

            foreach (var builder in builders)
            {
                var curation = await CreatorDeckCuration.LoadAsync(DeckCache, DeckCuration, builder.Slug, cancellationToken);
                rows.Add((builder, curation.CachedCount, curation.IncludedCount));
            }

            _rows = rows;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            Logger.LogWarning(exception, "Could not load deck builders.");
            _loadFailed = true;
        }
    }
}
