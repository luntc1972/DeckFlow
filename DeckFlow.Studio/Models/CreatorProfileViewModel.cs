using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Knowledge.MeasuredStyleExtraction;

namespace DeckFlow.Studio.Models;

/// <summary>
/// View model for the <c>/creator-profile</c> page: the crawl-and-measure form, an optional
/// operator-facing error message, and — once a run has completed — the measured profile and its
/// deck tendencies report.
/// </summary>
public sealed class CreatorProfileViewModel : CreatorProfileInputModel
{
    /// <summary>Field validation errors keyed by input property.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> ValidationErrors { get; init; } = new Dictionary<string, IReadOnlyList<string>>();

    /// <summary>Action-boundary error surfaced back to the operator.</summary>
    public string? ErrorMessage { get; init; }

    /// <summary>Persisted measured style profile returned by the builder.</summary>
    public CreatorStyleProfile? Profile { get; init; }

    /// <summary>Deterministic deck-tendencies report for the crawled sample.</summary>
    public DeckTendenciesReport? Report { get; init; }

    /// <summary>Gets the builder's cached and skipped decks, including decks excluded from measurement.</summary>
    public IReadOnlyList<CreatorDeckCurationRow> DeckCuration { get; init; } = [];

    internal CreatorProfileViewModel WithDeckCuration(IReadOnlyList<CreatorDeckCurationRow> rows) => new()
    {
        Slug = Slug,
        Username = Username,
        DisplayName = DisplayName,
        Platform = Platform,
        ForceRefresh = ForceRefresh,
        ErrorMessage = ErrorMessage,
        ValidationErrors = ValidationErrors,
        Profile = Profile,
        Report = Report,
        DeckCuration = rows
    };
}
