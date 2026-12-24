using DeckFlow.Core.Goldfish;

namespace DeckFlow.Web.Services.Goldfish;

/// <summary>A simulation report and notices from loading the deck and its combos.</summary>
/// <param name="Report">Results for the solo run and requested brackets.</param>
/// <param name="Warnings">Import, card resolution, and combo lookup notices.</param>
/// <param name="SkippedCombos">The number of Spellbook combos excluded from the simulation.</param>
public sealed record GoldfishPodResult(GoldfishReport Report, IReadOnlyList<string> Warnings, int SkippedCombos);
