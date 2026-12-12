using DeckFlow.Core.Content;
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
    private ILogger<DeckBuilders> Logger { get; set; } = default!;

    private IReadOnlyList<(CreatorProfileBuilderSummary Builder, int DeckCount)>? _rows;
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
            var deckCounts = await DeckCache.CountByCreatorAsync(cancellationToken);
            var rows = new List<(CreatorProfileBuilderSummary Builder, int DeckCount)>(builders.Count);

            foreach (var builder in builders)
            {
                rows.Add((builder, deckCounts.TryGetValue(builder.Slug, out var count) ? count : 0));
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
