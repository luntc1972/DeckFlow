using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>Describes a reading in plain words for display.</summary>
public static class GoldfishReadingDescription
{
    /// <summary>Names the card and describes the effects or outcome.</summary>
    public static string Describe(GoldfishReading reading) => $"{reading.Card}: " + (reading.Outcome switch
    {
        GoldfishReadingOutcome.Approximate => DescribeApproximation(reading),
        GoldfishReadingOutcome.NoEffectThatMatters => $"“{reading.Line}” has no effect that matters to the simulation.",
        GoldfishReadingOutcome.CannotBeExpressed => $"“{reading.Line}” cannot be expressed in the simulation.",
        _ => DescribeExact(reading),
    });

    /// <summary>Describes the effects and library search on an exact line.</summary>
    private static string DescribeExact(GoldfishReading reading)
    {
        IEnumerable<string> actions = reading.Effects.Select(effect => Action(effect) + " " + Timing(effect));
        if (reading.Search is { } search)
        {
            string types = search.Types == CardType.None ? "a card" : $"a card of type {search.Types.ToString().ToLowerInvariant()}";
            string limit = search.MaximumManaValue is int maximum ? $" with mana value {maximum} or less" : "";
            string destination = search.Destination switch
            {
                Destination.Hand => "into your hand",
                Destination.LibraryTop => "on top of your library",
                _ => search.EntersTapped ? "onto the battlefield tapped" : "onto the battlefield",
            };
            actions = actions.Append($"you search your library for {types}{limit} and put it {destination} when the spell resolves or the permanent enters");
        }

        return string.Join("; ", actions) + ".";
    }

    /// <summary>Describes each estimated oracle line and the effects the simulator counts for it.</summary>
    public static IReadOnlyList<string> DescribeEstimates(GoldfishCard card)
    {
        var estimates = new List<string>();
        for (int lineIndex = 0; lineIndex < card.Lines.Count; lineIndex++)
        {
            var line = card.Lines[lineIndex];
            if (line.ApproximationReason is not { } reason)
                continue;

            var effects = card.Effects
                .Where((effect, index) => index < card.EffectLineIndexes.Count && card.EffectLineIndexes[index] == lineIndex)
                .Select(effect => Action(effect, estimate: true) + " " + Timing(effect));
            string counted = string.Join("; ", effects);
            estimates.Add($"Estimate for {card.Name}: “{line.Text}”" + (counted.Length == 0
                ? $" has no counted effect. {reason}"
                : $" is counted as: {counted}. {reason}"));
        }

        return estimates;
    }

    /// <summary>Formats the estimated effect, range, and supporting explanation for a reading.</summary>
    private static string DescribeApproximation(GoldfishReading reading)
    {
        var effects = reading.Effects.Where(effect => effect.Kind is EffectKind.Investigate or EffectKind.Food or EffectKind.Blood or EffectKind.SpellsCostLess
            || GoldfishEffects.RequiresApproximation(effect.Trigger) || effect.SacrificesSource
            || effect.CreatureType is not null || (effect.Kind == EffectKind.Tokens && effect.TokenSubtypes.Length > 0));
        return $"“{reading.Line}” is approximate. {reading.Reason}"
            + string.Concat(effects.Select(effect => $" {Action(effect)} {Timing(effect)}."));
    }

    /// <summary>Describes the modeled action and its amount in plain text.</summary>
    private static string Action(Effect effect, bool estimate = false) => effect.Kind switch
    {
        EffectKind.Scry => $"you scry {Amount(effect, estimate)}",
        EffectKind.Surveil => $"you surveil {Amount(effect, estimate)}",
        EffectKind.Draw when effect.EndStepRule == EndStepRule.OpponentDraws => "you draw a card",
        EffectKind.Draw => $"you draw {Amount(effect, estimate)}",
        EffectKind.LifeGain => $"you gain {Amount(effect, estimate, "life")}",
        EffectKind.LifeLoss => $"you lose {Amount(effect, estimate, "life")}",
        EffectKind.OtherCreatureCounter => "put a +1/+1 counter on another creature you control",
        EffectKind.Evolve => "put a +1/+1 counter on this creature if the entering creature is larger",
        EffectKind.TargetCreatureCounter => "put a +1/+1 counter on a creature you control",
        EffectKind.DoubleCreatureCounters => "double the +1/+1 counters on creatures you control",
        EffectKind.Echo => "pay this creature's upkeep cost or sacrifice it",
        EffectKind.SacrificeArtifactForCounter => "sacrifice an artifact to put a +1/+1 counter on a creature",
        EffectKind.MillOpponents => "mill each opponent for each entering permanent",
        EffectKind.TokenGreenMana => "your tokens can tap for green mana",
        EffectKind.ReplaceTokenWithAdditionalFood => "create an additional Food with each batch of tokens",
        EffectKind.SacrificeFoodForDraw => "sacrifice three Food tokens to draw a card",
        EffectKind.WinotaAttack => "look at six cards and put an eligible Human onto the battlefield attacking",
        EffectKind.PoisonEachOpponent => "give a poison counter to each opponent",
        EffectKind.InvestigateFromCounters => "investigate for each counter added",
        EffectKind.SourceCounter => $"this card gets {Amount(effect, estimate, "+1/+1 counters")}",
        EffectKind.Investigate => $"you create {Amount(effect, estimate, "Clue")}",
        EffectKind.NoncreatureTokenPump => "this creature gets +1/+1 for each noncreature token you control",
        EffectKind.BogWitchDiscardMana => "you can pay one black mana, tap, and discard a card to add three black mana",
        EffectKind.SkirgeDiscardMana => "you can discard a card to add one black mana",
        EffectKind.RalCoinFlip => "on your turn, flip a coin to return Ral transformed or take one damage",
        EffectKind.OpponentsDiscard => "each opponent discards a card",
        EffectKind.MarthaClueEvasion => "Martha and up to one other target creature can't be blocked this turn",
        EffectKind.BelladonnaTokenEntry => "the first three token entries each turn gain 1 life, draw a card, then give each of your creatures a +1/+1 counter",
        EffectKind.ChooseClueFoodTreasure => "you create your choice of a Clue, Food, or Treasure",
        EffectKind.Food => $"you create {Amount(effect, estimate, "Food")}",
        EffectKind.SpellsCostLess => $"your {SpellGroup(effect.SpellFilter)} cost {Amount(effect, estimate, "less generic mana")}",
        EffectKind.Blood => $"you create {Amount(effect, estimate, "Blood")}",
        EffectKind.Treasure when effect.EndStepRule == EndStepRule.OpponentLandEntries => "you create a Treasure token",
        EffectKind.Treasure => $"you create {Amount(effect, estimate, "Treasure")}",
        EffectKind.OpponentLifeLoss => $"each opponent loses {Amount(effect, estimate, "life")}",
        EffectKind.TargetOpponentLifeLoss => $"one opponent loses {Amount(effect, estimate, "life")}",
        EffectKind.ForeshadowCounter => $"you put {Amount(effect, estimate, "foreshadow counter")} on this enchantment",
        EffectKind.ColoredMana => $"you add {Amount(effect, estimate)} mana of any color",
        EffectKind.Tokens => $"you create {Amount(effect, estimate,
            $"{(effect.TokenSubtypes.Length == 0 ? "" : effect.TokenSubtypes + " ")}creature tokens with {effect.TokenPower} power each")}",
        EffectKind.TeamPump => (effect.ExcludesSource ? "your other " : "your ")
            + (effect.CreatureType is { } type ? $"{type} creatures" : "creatures")
            + $" get +{Amount(effect, estimate, "power")}"
            + (effect.UntilEndOfTurn ? " until end of turn" : effect.Trigger == Trigger.Continuous ? "" : " from lasting counters"),
        _ => throw new InvalidOperationException($"Unexpected reading effect {effect.Kind}."),
    };

    /// <summary>Formats the spell filter for a cost-changing effect.</summary>
    private static string SpellGroup(GoldfishSpellFilter filter) =>
        filter switch
        {
            GoldfishSpellFilter.All => "spells",
            GoldfishSpellFilter.InstantOrSorcery => "instant and sorcery spells",
            _ => $"{filter.ToString().ToLowerInvariant()} spells",
        };

    /// <summary>Formats the base and scaling amount of the described effect.</summary>
    private static string Amount(Effect effect, bool estimate, string unit = "")
    {
        string suffix = unit.Length == 0 ? "" : " " + unit;
        if (!estimate)
        {
            // Team pump has always used its integer amount outside estimate descriptions.
            return (effect.Kind != EffectKind.TeamPump && effect.Approximation is { } reading
                ? FormattableString.Invariant($"{reading.Base}")
                : effect.Amount.ToString()) + suffix;
        }

        if (effect.Approximation is not { } approximation)
            return FormattableString.Invariant($"{effect.Amount}") + suffix;

        decimal baseAmount = approximation.Base * approximation.Chance;
        string fixedAmount = FormattableString.Invariant($"{baseAmount:G29}") + suffix;
        if (approximation.Input is not { } input || approximation.PerInput == 0)
            return fixedAmount;

        string inputDescription = input switch
        {
            GoldfishApproximationInput.TurnsInPlay => "turn this card has been on the battlefield",
            GoldfishApproximationInput.Artifacts => "artifact you control",
            GoldfishApproximationInput.Creatures => "creature you control",
            GoldfishApproximationInput.Lands => "land you control",
            GoldfishApproximationInput.SpellsCastThisTurn => "spell you cast this turn",
            GoldfishApproximationInput.LivingOpponents => "opponent still in the game",
            _ => throw new InvalidOperationException($"Unexpected estimate input {input}."),
        };
        string scaledAmount = FormattableString.Invariant($"{approximation.PerInput * approximation.Chance:G29}");
        return (baseAmount == 0 ? scaledAmount + suffix : fixedAmount + " plus " + scaledAmount)
            + " for each " + inputDescription;
    }

    /// <summary>Describes the event that fires the effect.</summary>
    private static string Timing(Effect effect) => effect.Trigger switch
    {
        Trigger.Resolution => "when the spell resolves or the permanent enters",
        Trigger.TurnStart => "at your upkeep",
        Trigger.CombatStart => "at the beginning of combat on your turn",
        Trigger.EndStep => EndStepTiming(effect),
        Trigger.SelfAttack => "when this creature attacks",
        Trigger.TeamAttack => "when your creatures attack",
        Trigger.SpellCast => "when you cast a spell",
        Trigger.LegendarySpellCast => "when you cast a legendary spell",
        Trigger.HistoricCastOnceEachTurn => "when you cast a historic spell, once each turn",
        Trigger.InstantOrSorceryCast => "when you cast an instant or sorcery spell",
        Trigger.NoncreatureCast => "when you cast a noncreature spell",
        Trigger.Landfall => "when a land enters under your control",
        Trigger.LandEnters => "when this land enters the battlefield",
        Trigger.Magecraft => "when you cast or copy an instant or sorcery spell",
        Trigger.OpponentDraws => "whenever an opponent draws a card at a table",
        Trigger.OpponentSecondDraw => "when an opponent draws their second card of the turn at a table",
        Trigger.OpponentNoncreatureCast => "when an opponent casts a noncreature spell at a table",
        Trigger.OpponentSearches => "when an opponent searches their library at a table",
        Trigger.Continuous => "while this permanent is on the battlefield",
        Trigger.CombatDamage => "when this creature deals combat damage to a player",
        Trigger.EntersOrAttacks => "when this creature enters or attacks",
        Trigger.CreatureDies => "when a creature you control dies",
        Trigger.OtherCreatureDies => "when another creature you control dies",
        Trigger.CreatureEnters => "when a creature enters under your control",
        Trigger.OtherCreatureEnters => "when another creature enters under your control",
        Trigger.OtherNontokenCreatureEnters => "when another nontoken creature enters under your control",
        Trigger.CardDrawn => "when you draw a card",
        Trigger.SecondCardDrawn => "when you draw your second card this turn",
        Trigger.LifeGained => "when you gain life",
        Trigger.CreatureCast => "when you cast a creature spell",
        Trigger.CreatureOrSpacecraftCast => "when you cast a creature or Spacecraft spell",
        Trigger.Activation => Activation(effect),
        Trigger.OpponentLifeLost => "when an opponent loses life",
        Trigger.EntersAndUpkeep => "when this permanent enters or at your upkeep",
        Trigger.CommanderEntersOrAttacks => "when a commander you control enters or attacks",
        Trigger.FirstCharge => "when this permanent first receives charge counters that turn",
        Trigger.OwnCardDiscarded => "when you discard a card",
        Trigger.AnyCardDiscarded => "when a player discards a card",
        Trigger.DiscardBatch => "when a player discards one or more cards",
        Trigger.AnyTokenMade => "when you create a token",
        Trigger.TokenBatchEntered => "when one or more tokens you control enter together",
        Trigger.TokenMade => $"when you create a {effect.TokenType?.ToString() ?? "token"}",
        Trigger.TokenSacrificed => $"when you sacrifice a {effect.TokenType?.ToString() ?? "token"}",
        Trigger.OpponentCastsSpell => "when an opponent casts a spell (inactive without opposition)",
        Trigger.ClueSacrificed => "when you sacrifice a Clue",
        Trigger.SelfCountersAdded => "when +1/+1 counters are put on this creature",
        Trigger.OtherPermanentEnters => "when another permanent enters under your control",
        _ => throw new InvalidOperationException($"Unexpected reading trigger {effect.Trigger}."),
    };

    /// <summary>Describes whose end step is watched and what qualifies the effect.</summary>
    private static string EndStepTiming(Effect effect)
    {
        string timing = effect.WatchesEveryPlayer ? "at each end step" : "at your end step";
        return timing + (effect.EndStepRule switch
        {
            EndStepRule.CreatureCounterPlaced => " if you put a counter on a creature this turn",
            EndStepRule.PlaneswalkerEntered => " if a planeswalker entered the battlefield under your control this turn",
            EndStepRule.ThirtyCounters => " if there are thirty or more counters among artifacts and creatures you control",
            EndStepRule.OpponentDraws => " for each opponent who drew two or more cards this turn",
            EndStepRule.OpponentLandEntries => " for each opponent who had two or more lands enter the battlefield under their control this turn",
            _ => "",
        });
    }

    /// <summary>Describes the cost and tap requirement for an activated effect.</summary>
    private static string Activation(Effect effect)
    {
        if (effect.ActivationForeshadowCost > 0)
        {
            return $"when you remove {effect.ActivationForeshadowCost} foreshadow counters from this enchantment";
        }

        if (effect.SacrificesSource)
        {
            string mana = effect.ActivationCost is { Generic: > 0 } cost ? $"pay {cost.Generic} mana and " : "";
            string tap = effect.ActivationTaps ? "tap and " : "";
            return $"when you {mana}{tap}sacrifice this permanent";
        }

        return (effect.ActivationCost?.Generic, effect.ActivationTaps) switch
        {
            (0, true) => "when you tap this permanent",
            (int mana, true) => $"when you pay {mana} mana and tap this permanent",
            (int mana, false) => $"when you pay {mana} mana to activate this ability",
            _ => throw new InvalidOperationException("Reading activation has no cost."),
        };
    }
}
