using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Knowledge.MeasuredStyleExtraction;

namespace DeckFlow.Studio.ViewModels;

/// <summary>Describes the outcome of a creator profile account change.</summary>
/// <param name="Error">The operator error, or null on success.</param>
/// <param name="Profile">The updated creator style profile, if a measurement ran.</param>
/// <param name="Report">The updated deck tendencies report, if a measurement ran.</param>
public sealed record AccountChangeResult(
    string? Error,
    CreatorStyleProfile? Profile = null,
    DeckTendenciesReport? Report = null);
