namespace DeckFlow.CLI.Agent;

/// <summary>Saved rulings outcome for the run's named deck.</summary>
/// <param name="Used">Whether the saved rulings were available to Cut Lab.</param>
/// <param name="Problem">Public explanation when the saved rulings were unavailable.</param>
/// <param name="SavedCount">Total number of rulings saved for the deck.</param>
/// <param name="Applied">Rulings satisfied by the reported roles, in saved order.</param>
/// <param name="NotApplied">Rulings skipped or only partly applied, in saved order.</param>
/// <param name="OutsideCatalogCount">Number of rulings whose cards were absent from the run catalog.</param>
public sealed record ObservedCutLabRulings(
    bool Used,
    string? Problem,
    int SavedCount,
    IReadOnlyList<ObservedCutLabAppliedRuling> Applied,
    IReadOnlyList<ObservedCutLabNotAppliedRuling> NotApplied,
    int OutsideCatalogCount);
