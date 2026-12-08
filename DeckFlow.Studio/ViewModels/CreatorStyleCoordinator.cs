using DeckFlow.Core.Content;
using DeckFlow.Core.Knowledge.CreatorStyleRubric;
using DeckFlow.Studio.Models;
using DeckFlow.Studio.Services.CreatorStyle;

namespace DeckFlow.Studio.ViewModels;

/// <summary>Coordinates the creator picker and creator-style critique packet workflow.</summary>
public sealed class CreatorStyleCoordinator(
    ICreatorStyleProfileStore profileStore,
    ICreatorStylePacketService packetService,
    ICreatorSuppressionGate suppressionGate,
    ILogger<CreatorStyleCoordinator> logger)
{
    /// <summary>Operator notice for an empty or entirely suppressed creator corpus.</summary>
    public const string NoProfilesSeededMessage =
        "No creator style profiles are seeded yet. Run the operator pipeline to populate one, then come back and pick a creator here.";

    /// <summary>Loads only creator summaries that are not suppressed.</summary>
    public async Task<IReadOnlyList<CreatorStyleProfileSummary>> GetAvailableCreatorsAsync(CancellationToken cancellationToken = default)
    {
        var (_, visible, _) = await LoadVisibleAsync(null, cancellationToken).ConfigureAwait(false);
        return visible;
    }

    /// <summary>Reloads the available creators and builds a critique packet or an operator notice.</summary>
    public async Task<(CreatorStylePacketResult Result, IReadOnlyList<CreatorStyleProfileSummary>? Summaries)> BuildAsync(CreatorStyleRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        IReadOnlyList<CreatorStyleProfileSummary>? summaries = null;
        try
        {
            var (_, visible, unsuppressed) = await LoadVisibleAsync(request.CreatorSlug, cancellationToken).ConfigureAwait(false);
            summaries = visible;
            if (string.IsNullOrWhiteSpace(request.CreatorSlug))
            {
                return (CreatorStylePacketResult.NoticeOnly("Select a creator."), summaries);
            }

            if (string.IsNullOrWhiteSpace(request.DeckSource))
            {
                return (CreatorStylePacketResult.NoticeOnly("Provide a deck URL or pasted decklist."), summaries);
            }

            if (!unsuppressed.Contains(request.CreatorSlug))
            {
                return (CreatorStylePacketResult.NoticeOnly("This creator is suppressed and cannot be used for critique."), summaries);
            }

            var result = await packetService.BuildAsync(request, cancellationToken).ConfigureAwait(false);
            if (summaries.Count == 0)
            {
                result = result with { Notice = NoProfilesSeededMessage };
            }

            return (result, summaries);
        }
        catch (OperationCanceledException)
        {
            logger.LogWarning("Creator-style packet build canceled for creator {CreatorSlug}.", request.CreatorSlug);
            return (CreatorStylePacketResult.NoticeOnly("The request was canceled before a critique could be generated. Try again."), summaries);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Creator-style packet build failed for creator {CreatorSlug}.", request.CreatorSlug);
            return (CreatorStylePacketResult.NoticeOnly("Something went wrong building the critique packet. Try again in a few minutes."), summaries);
        }
    }

    private async Task<(IReadOnlyList<CreatorStyleProfileSummary> All, IReadOnlyList<CreatorStyleProfileSummary> Visible, IReadOnlySet<string> Unsuppressed)> LoadVisibleAsync(string? extraSlug, CancellationToken ct)
    {
        var loaded = await LoadSummariesAsync(ct).ConfigureAwait(false);
        var slugs = loaded.Select(summary => summary.Slug);
        if (!string.IsNullOrWhiteSpace(extraSlug))
        {
            slugs = slugs.Append(extraSlug);
        }

        var unsuppressed = await suppressionGate.GetUnsuppressedAsync(slugs, ct).ConfigureAwait(false);
        var visible = loaded.Where(summary => unsuppressed.Contains(summary.Slug)).ToArray();
        return (loaded, visible, unsuppressed);
    }

    private async Task<IReadOnlyList<CreatorStyleProfileSummary>> LoadSummariesAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await profileStore.GetAllAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (NotSupportedException)
        {
            return Array.Empty<CreatorStyleProfileSummary>();
        }
    }
}
