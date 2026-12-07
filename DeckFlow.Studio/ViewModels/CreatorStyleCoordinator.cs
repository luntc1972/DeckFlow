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
        var summaries = await LoadSummariesAsync(cancellationToken).ConfigureAwait(false);
        var unsuppressed = await suppressionGate.GetUnsuppressedAsync(
            summaries.Select(summary => summary.Slug), cancellationToken).ConfigureAwait(false);
        return summaries.Where(summary => unsuppressed.Contains(summary.Slug)).ToArray();
    }

    /// <summary>Reloads the available creators and builds a critique packet or an operator notice.</summary>
    public async Task<(CreatorStylePacketResult Result, IReadOnlyList<CreatorStyleProfileSummary>? Summaries)> BuildAsync(CreatorStyleRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        IReadOnlyList<CreatorStyleProfileSummary>? summaries = null;
        try
        {
            var loaded = await LoadSummariesAsync(cancellationToken).ConfigureAwait(false);
            var slugs = loaded.Select(summary => summary.Slug);
            if (!string.IsNullOrWhiteSpace(request.CreatorSlug))
            {
                slugs = slugs.Append(request.CreatorSlug);
            }

            var unsuppressed = await suppressionGate.GetUnsuppressedAsync(slugs, cancellationToken).ConfigureAwait(false);
            summaries = loaded.Where(summary => unsuppressed.Contains(summary.Slug)).ToArray();
            if (string.IsNullOrWhiteSpace(request.CreatorSlug))
            {
                return (Notice("Select a creator."), summaries);
            }

            if (string.IsNullOrWhiteSpace(request.DeckSource))
            {
                return (Notice("Provide a deck URL or pasted decklist."), summaries);
            }

            if (!unsuppressed.Contains(request.CreatorSlug))
            {
                return (Notice("This creator is suppressed and cannot be used for critique."), summaries);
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
            return (Notice("The request was canceled before a critique could be generated. Try again."), summaries);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Creator-style packet build failed for creator {CreatorSlug}.", request.CreatorSlug);
            return (Notice("Something went wrong building the critique packet. Try again in a few minutes."), summaries);
        }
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

    private static CreatorStylePacketResult Notice(string message) => new()
    {
        ArtifactText = string.Empty,
        RubricScores = new RubricScoreResult { CreatorSlug = string.Empty, MetricScores = [] },
        Exemplars = [],
        ValidatedWhitelist = [],
        ValidatedComboCards = [],
        GroundingDegraded = false,
        Notice = message,
    };
}
