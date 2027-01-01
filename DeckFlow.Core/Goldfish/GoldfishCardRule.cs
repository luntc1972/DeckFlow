namespace DeckFlow.Core.Goldfish;

internal enum GoldfishRuleEvent
{
    Enters,
    SpellResolution,
    CastSpell,
    CastOrCopyInstantOrSorcery,
    Continuous,
    OtherCreatureEnters,
    OpponentCastsSpell,
    OpponentSearchesLibrary,
    OpponentDrawsSecondCard,
    ManaAbility,
    CreatureDealsCombatDamageToYou,
    NonSubtypeAttacks,
    SelfAttacks,
    OpponentDrawStep,
    SecondCardDrawn,
    ArtifactEnters,
}

internal sealed record GoldfishCardRule(string Line, GoldfishRuleEvent When, GoldfishCardFilter? Spell, IReadOnlyList<GoldfishRuleAction> Actions)
{
    // Classify the whole trigger once. Earlier actions such as drawing still resolve in order.
    internal bool GrowsSource { get; } = Actions.Any(action => action.Counter == GoldfishSourceCounter.Power);

    internal string? Flashback { get; init; }
    internal string? Controller { get; init; }
    internal string? Scope { get; init; }
    internal bool AttackEntry => When is GoldfishRuleEvent.NonSubtypeAttacks or GoldfishRuleEvent.SelfAttacks;

    internal int MinimumCharge { get; init; }

    internal IEnumerable<string> SearchDiagnostics(string owner, IReadOnlyList<GoldfishCard> library)
    {
        foreach (var action in Actions)
        {
            if (action.Find is not { } find)
            {
                continue;
            }

            foreach (string subtype in find.SearchSubtypes().Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!library.Any(card => card.Subtypes.Contains(subtype, StringComparer.OrdinalIgnoreCase)))
                {
                    yield return $"{owner} no match for subtype '{subtype}' in the starting library — {Line}";
                }
            }
        }
    }
}
