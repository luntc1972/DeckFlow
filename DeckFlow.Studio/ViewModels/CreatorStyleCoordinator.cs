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
        IReadOnlyList<CreatorStyleProfileSummary> summaries;
        try
        {
            summaries = await profileStore.GetAllAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (NotSupportedException)
        {
            return Array.Empty<CreatorStyleProfileSummary>();
        }

        var unsuppressed = await suppressionGate.GetUnsuppressedAsync(
            summaries.Select(summary => summary.Slug), cancellationToken).ConfigureAwait(false);
        return summaries.Where(summary => unsuppressed.Contains(summary.Slug)).ToArray();
    }

    /// <summary>Validates the request and builds a critique packet or an operator notice.</summary>
    public async Task<CreatorStylePacketResult> BuildAsync(CreatorStyleRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var summaries = await GetAvailableCreatorsAsync(cancellationToken).ConfigureAwait(false);
        return await BuildAsync(request, summaries, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Builds a packet using the creator summaries already loaded for this request.</summary>
    public async Task<CreatorStylePacketResult> BuildAsync(CreatorStyleRequest request, IReadOnlyList<CreatorStyleProfileSummary> summaries, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(summaries);
        if (string.IsNullOrWhiteSpace(request.CreatorSlug))
        {
            return Notice("Select a creator.");
        }

        if (string.IsNullOrWhiteSpace(request.DeckSource))
        {
            return Notice("Provide a deck URL or pasted decklist.");
        }

        if (await suppressionGate.IsSuppressedAsync(request.CreatorSlug, cancellationToken).ConfigureAwait(false))
        {
            return Notice("This creator is suppressed and cannot be used for critique.");
        }

        try
        {
            var result = await packetService.BuildAsync(request, cancellationToken).ConfigureAwait(false);
            if (summaries.Count == 0)
            {
                return result with { Notice = NoProfilesSeededMessage };
            }

            return result;
        }
        catch (OperationCanceledException)
        {
            logger.LogWarning("Creator-style packet build canceled for creator {CreatorSlug}.", request.CreatorSlug);
            return Notice("The request was canceled before a critique could be generated. Try again.");
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Creator-style packet build failed for creator {CreatorSlug}.", request.CreatorSlug);
            return Notice("Something went wrong building the critique packet. Try again in a few minutes.");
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
