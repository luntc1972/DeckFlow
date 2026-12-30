namespace DeckFlow.Core.Goldfish;

/// <summary>Distinguishes card-wide native models from abilities owned on a single Oracle line.</summary>
internal static class GoldfishRuleOwnership
{
    // Migrated models claim activation costs, so wording changes in the effect cannot
    // release the ability to a local rule. All other models keep whole-card ownership.
    private static readonly Dictionary<string, string[]> ActivationPrefixes = new(StringComparer.Ordinal)
    {
        ["Urza, Lord High Artificer"] = ["Tap an untapped artifact you control:", "{5}:"],
        ["Captain Sisay"] = ["{T}:"],
    };

    internal static bool HasExclusiveModel(GoldfishCard card) =>
        HasDirectHook(card) || (!ActivationPrefixes.ContainsKey(card.Name) && GoldfishPlayer.ModelFor(card.Name) is not null);

    // Saved readings identify lines by text, so reserve the same normalized text used by local rules.
    internal static bool OwnsNativeLine(GoldfishCard card, string normalizedLine) =>
        (ActivationPrefixes.TryGetValue(card.Name, out var prefixes)
            && prefixes.Any(prefix => normalizedLine.StartsWith(prefix, StringComparison.Ordinal)))
        || (card.TapsOpposingCreatures && normalizedLine == GoldfishCardProfiler.TappedEntryLine)
        || (card.TransmuteLineIndex is int index && GoldfishReadingReader.NormalizeLine(card.Lines[index].Text) == normalizedLine);

    // Direct hooks outside ModelFor also have exclusive ownership, including identities with a custom face.
    private static bool HasDirectHook(GoldfishCard card) =>
        card.CasalBackFace is not null || card.RalBackFace is not null || card.Name is
            "Academy Manufactor" or "Altar of the Brood" or "Antagonist Incorporator" or "Bristly Bill, Spine Sower" or
            "Chimil, the Inner Sun" or "Dawnsire, Sunstar Dreadnought" or "Dreamtide Whale" or "Extruder" or
            "Jaheira, Friend of the Forest" or "Lightning Greaves" or "Lonis, Genetics Expert" or
            "Nuka-Cola Vending Machine" or "Peregrin Took" or "Rosie Cotton of South Lane" or
            "Tezzeret, Cruel Captain" or "Uthros Research Craft" or "Winota, Joiner of Forces" or
            "Delighted Halfling" or "Doctor Doom, Unrivaled" or "Enduring Tenacity" or
            "Grand Abolisher" or "Harmonic Prodigy" or "K'Vort-Class Raider" or "Niv-Mizzet, Ghost Counsel" or
            "Pentad Prism" or "Proft's Eidetic Memory" or "Sapphire Medallion" or "Sheoldred, the Apocalypse" or
            "Springleaf Drum" or "The Eternity Elevator" or "The Lord Master of Hell" or
            "The Mind Stone" or "The Ozolith" or "The Soul Stone" or "U.S.S. Defiant, Tough Little Ship" or
            "U.S.S. Prometheus, Prototype" or "U.S.S. Stargazer, Here and There" or "Ulamog, the Infinite Gyre" or
            "Walking Ballista" or "Wizard Class" or "Talisman of Progress";
}
