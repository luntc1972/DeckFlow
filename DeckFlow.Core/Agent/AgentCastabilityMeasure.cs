using System.Globalization;
using DeckFlow.Core.Manabase;

namespace DeckFlow.Core.Agent;

/// <summary>Measures on-curve castability from caller-supplied facts for a deck revision.</summary>
public static class AgentCastabilityMeasure
{
    /// <summary>Version of the castability calculation and its fixed options.</summary>
    public const string ProducerVersion = "4";

    private const int Trials = CastabilitySimulator.DefaultTrials;
    private const bool UseManaQuantity = false;
    private const bool ColorAwareMulligan = false;
    private const bool GateRampOnCastable = false;
    private const bool RitualBurst = false;
    private const bool ColorlessSnow = false;

    private static readonly IReadOnlyDictionary<string, string> FixedOptions = new Dictionary<string, string>
    {
        ["mode"] = nameof(ManabaseMode.Casual),
        ["isSingleton"] = AgentCastabilityManabase.IsSingleton.ToString(),
        ["rampCreditV2"] = AgentCastabilityManabase.RampCreditV2.ToString(),
        ["landRampSim"] = AgentCastabilityManabase.LandRampSim.ToString(),
        ["payLifeUntapped"] = AgentCastabilityManabase.PayLifeUntapped.ToString(),
        ["checkLandUntapped"] = AgentCastabilityManabase.CheckLandUntapped.ToString(),
        ["restrictedLands"] = AgentCastabilityManabase.RestrictedLands.ToString(),
        ["useManaQuantity"] = UseManaQuantity.ToString(),
        ["colorAwareMulligan"] = ColorAwareMulligan.ToString(),
        ["gateRampOnCastable"] = GateRampOnCastable.ToString(),
        ["ritualBurst"] = RitualBurst.ToString(),
        ["colorlessSnow"] = ColorlessSnow.ToString(),
        ["trials"] = Trials.ToString(CultureInfo.InvariantCulture),
    };

    /// <summary>
    /// Measures the deck using sealed user intents and the supplied card facts and canonical names.
    /// The goal subject is ignored because Castability is a deck-level measure.
    /// </summary>
    public static AgentCastabilityResult Measure(
        AgentRunSpec spec,
        AgentDeckRevision revision,
        IReadOnlyDictionary<Guid, AgentCardFacts> facts,
        IReadOnlyDictionary<Guid, string> names)
    {
        if (revision.Entries.Any(entry =>
            !facts.TryGetValue(entry.CardId, out AgentCardFacts? fact)
            || fact is null || fact.CardId != entry.CardId || fact.Truncated
            || !names.TryGetValue(entry.CardId, out string? name) || string.IsNullOrWhiteSpace(name)))
        {
            return Omit("card facts incomplete");
        }

        string[] commanderIdentity = revision.Entries.Where(entry => entry.Zone == AgentZone.CommandZone)
            .SelectMany(entry => facts[entry.CardId].ColorIdentity ?? [])
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        CardFact[] cards = revision.Entries.Select(entry => AgentCastabilityManabase.ToCardFact(
            entry, facts[entry.CardId], names[entry.CardId], commanderIdentity)).ToArray();
        ManabaseDeck deck = AgentCastabilityManabase.Classify(cards);
        var cardIdsByName = revision.Entries.Where(entry => entry.Zone == AgentZone.MainDeck)
            .ToLookup(entry => names[entry.CardId], entry => entry.CardId, StringComparer.OrdinalIgnoreCase);

        // Why: Only the sealed user intent can exclude a card, independent of the revision's intent snapshot.
        HashSet<Guid> excluded = spec.CardIntents
            .Where(intent => intent.Authority == AgentAuthority.User
                && intent.CastIntent is AgentCastIntent.Never or AgentCastIntent.Conditional)
            .Select(intent => intent.CardId).ToHashSet();
        var eligible = new List<SpellRequirement>();

        // Why: The goal includes mana-source spells even though the analyzer hides their rows.
        foreach (var group in deck.Spells.Where(spell => !spell.IsCommander)
            .GroupBy(spell => spell.Name, StringComparer.OrdinalIgnoreCase))
        {
            Guid[] cardIds = cardIdsByName[group.Key].ToArray();
            SpellRequirement[] spells = group.ToArray();
            if (cardIds.Length != spells.Length)
            {
                return Omit("spell coverage incomplete");
            }

            // Why: Classification emits requirements in input order, even for IDs with the same canonical name.
            for (int i = 0; i < spells.Length; i++)
            {
                Guid cardId = cardIds[i];
                if (!excluded.Contains(cardId) && HasScorableCost(spells[i], facts[cardId]))
                {
                    eligible.Add(spells[i]);
                }
            }
        }

        if (eligible.Count == 0)
        {
            return Omit("no eligible spells");
        }

        int librarySize = deck.TotalCards - deck.CommanderCount;
        var rows = new List<CardCastability>(eligible.Count);
        foreach (SpellRequirement spell in eligible)
        {
            // Why: The sealed seed is carried only for the seal check. Simulation seeds from the card's identity.
            CardCastability row = CastabilitySimulator.Simulate(
                deck, librarySize, spell,
                CastabilityTurns.EffectiveTurn(spell, deck.CostReduction, ColorlessSnow),
                CastabilityTurns.GenericReduction(spell, deck.CostReduction),
                Trials, UseManaQuantity, ColorAwareMulligan, GateRampOnCastable, RitualBurst, ColorlessSnow);
            if (!string.Equals(row.Name, spell.Name, StringComparison.Ordinal) || row.IsCommander)
            {
                return Omit("spell coverage incomplete");
            }

            rows.Add(row);
        }

        if (rows.Count != eligible.Count)
        {
            return Omit("spell coverage incomplete");
        }

        return new AgentCastabilityResult { Value = rows.Average(row => (decimal)row.CastPercent), Rows = rows.AsReadOnly() };
    }

    /// <summary>Wraps the deck-level percentage in sealed Castability evidence, or forwards its omission reason.</summary>
    public static AgentGoalMeasurement CreateMeasurement(
        AgentRunSpec spec,
        AgentDeckRevision revision,
        AgentCastabilityResult result,
        DateTimeOffset observedAt,
        string? cardFactsDigest = null)
    {
        if (result.Value is not decimal value)
        {
            return new AgentGoalMeasurement { OmissionReason = result.OmissionReason };
        }

        return new AgentGoalMeasurement
        {
            Evidence = AgentGoalEvidenceEnvelope.Create(
                spec, revision, AgentGoalKind.Castability, new AgentGoalObservation { Value = value },
                ProducerVersion, observedAt, FixedOptions, localContentHash: cardFactsDigest)
        };
    }

    internal static bool HasScorableCost(SpellRequirement spell, AgentCardFacts facts)
    {
        // Why: Match the analyzer's board-scaled exclusion, and distinguish missing costs from printed {0}.
        return !spell.HasUnscoredBoardScaledCost
            && !string.IsNullOrEmpty(AgentCastabilityManabase.PrintedManaCost(facts));
    }

    private static AgentCastabilityResult Omit(string reason) => new() { OmissionReason = reason };
}
