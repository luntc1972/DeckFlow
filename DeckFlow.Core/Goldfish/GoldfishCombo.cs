using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>A winning combination identified before simulation.</summary>
public sealed record GoldfishCombo
{
    /// <summary>Creates a combo from its named pieces.</summary>
    public GoldfishCombo(IReadOnlyList<string> cardNames)
        : this(cardNames, GoldfishComboResult.Win)
    {
    }

    /// <summary>Creates a combo from its pieces and modeled results.</summary>
    public GoldfishCombo(IReadOnlyList<string> cardNames, GoldfishComboResult results)
    {
        Results = results;
        CardNames = Array.AsReadOnly(cardNames.ToArray());
    }

    /// <summary>Card names that must all be available to attempt the combo.</summary>
    public IReadOnlyList<string> CardNames { get; }

    /// <summary>The results produced by the listed pieces.</summary>
    public GoldfishComboResult Results { get; }

    /// <summary>Whether the deck contains an engine payoff for the combo.</summary>
    public bool HasPayoff(IReadOnlyList<GoldfishCard> cards) => Payoffs(cards).Any();

    /// <summary>Checks whether the simulator can attempt this combo in the requested game mode.
    /// The caller must verify that the combo pieces are in the deck.</summary>
    public bool CanPlay(IReadOnlyList<GoldfishCard> cards, bool table)
    {
        IReadOnlyList<GoldfishCombo> combos = [this];
        var attempts = GoldfishCombos.BuildAttempts(cards, combos);
        return (table ? GoldfishCombos.AddTableAttempts(attempts, cards, combos) : attempts).Count > 0;
    }

    /// <summary>Finds the cards and minimum charge levels that turn the combo’s output into a payoff.</summary>
    internal IEnumerable<(string Name, int MinimumCharge)> Payoffs(IReadOnlyList<GoldfishCard> cards)
    {
        var creaturePieces = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (GoldfishCard card in cards)
        {
            if (card.IsCreature && CardNames.Contains(card.Name, StringComparer.OrdinalIgnoreCase))
            {
                creaturePieces.Add(card.Name);
            }
        }

        foreach (GoldfishCard card in cards.DistinctBy(card => card.Name, StringComparer.OrdinalIgnoreCase))
        {
            if (!card.IsPermanent && !card.IsLand)
            {
                continue;
            }

            bool otherCreature = !CardNames.Contains(card.Name, StringComparer.OrdinalIgnoreCase)
                || creaturePieces.Any(name => !StringComparer.OrdinalIgnoreCase.Equals(name, card.Name));
            int? minimumCharge = null;
            foreach (Effect effect in card.Effects)
            {
                if (PaysOff(effect, otherCreature))
                {
                    minimumCharge = Math.Min(minimumCharge ?? int.MaxValue, effect.MinimumCharge);
                }
            }

            if (minimumCharge is int charge)
            {
                yield return (card.Name, charge);
            }
        }
    }

    /// <summary>Checks whether this effect can exploit the combo’s output given its creature pieces.</summary>
    private bool PaysOff(Effect effect, bool otherCreature)
    {
        if (effect.RequiresDescendEight || effect.Approximation is not null || effect.SacrificesSource)
        {
            return false;
        }

        bool drains = effect.Amount > 0
            && effect.Kind is EffectKind.OpponentLifeLoss or EffectKind.TargetOpponentLifeLoss;
        if (effect.ActivationCost is { IsPayable: true, Life: 0 } cost && !effect.ActivationTaps
            && (drains || effect.Kind is EffectKind.Draw or EffectKind.RevealLandOrDraw))
        {
            return Results.HasFlag(GoldfishComboResult.ColoredMana)
                || (Results.HasFlag(GoldfishComboResult.Mana)
                    && cost.Symbols.All(symbol => symbol.Colors == ManaColor.Colorless));
        }

        GoldfishComboResult required = effect.Trigger switch
        {
            Trigger.CreatureDies => GoldfishComboResult.CreatureDies,
            Trigger.OtherCreatureDies when otherCreature => GoldfishComboResult.CreatureDies,
            Trigger.CreatureEnters => GoldfishComboResult.CreatureEnters,
            Trigger.OtherCreatureEnters when otherCreature => GoldfishComboResult.CreatureEnters,
            Trigger.SpellCast or Trigger.InstantOrSorceryCast or Trigger.Magecraft => GoldfishComboResult.SpellCast,
            Trigger.CardDrawn => GoldfishComboResult.CardDraw | GoldfishComboResult.CardDrawn,
            Trigger.LifeGained => GoldfishComboResult.LifeGained,
            _ => GoldfishComboResult.None,
        };
        return drains && (Results & required) != 0;
    }
}

/// <summary>Modeled results a Commander Spellbook combo can produce.</summary>
[Flags]
public enum GoldfishComboResult
{
    /// <summary>No modeled result.</summary>
    None = 0,

    /// <summary>A direct win.</summary>
    Win = 1 << 0,

    /// <summary>Unlimited mana with no guaranteed colors.</summary>
    Mana = 1 << 1,

    /// <summary>Unlimited colored mana.</summary>
    ColoredMana = Mana | (1 << 2),

    /// <summary>Unlimited card draw.</summary>
    CardDraw = 1 << 3,

    /// <summary>Unlimited creature death triggers.</summary>
    CreatureDies = 1 << 4,

    /// <summary>Unlimited creature entry triggers.</summary>
    CreatureEnters = 1 << 5,

    /// <summary>Unlimited creature exit triggers, which require a separate death result to count as deaths.</summary>
    CreatureLeaves = 1 << 6,

    /// <summary>Unlimited spell cast triggers.</summary>
    SpellCast = 1 << 7,

    /// <summary>Unlimited card draw triggers.</summary>
    CardDrawn = 1 << 8,

    /// <summary>Unlimited life gain triggers.</summary>
    LifeGained = 1 << 9,
}
