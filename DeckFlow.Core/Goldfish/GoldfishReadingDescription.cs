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
        _ => string.Join("; ", reading.Effects.Select(effect => Action(effect) + " " + Timing(effect))) + ".",
    });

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
            || GoldfishEffects.RequiresApproximation(effect.Trigger));
        return $"“{reading.Line}” is approximate. {reading.Reason}"
            + string.Concat(effects.Select(effect => $" {Action(effect)} {Timing(effect)}."));
    }

    /// <summary>Describes the modeled action and its amount in plain text.</summary>
    private static string Action(Effect effect, bool estimate = false) => effect.Kind switch
    {
        EffectKind.PerOpponentRewards => string.Join(", then ", effect.EndStepRewards!.Select(r => r.Instruction)),
        EffectKind.Draw when effect.DiscardUnlessDifferentLandNames > 0 =>
            $"draw a card, then discard unless you control {effect.DiscardUnlessDifferentLandNames} differently named lands",
        EffectKind.SourceCounter when effect.CounterManaColor != ManaColor.None =>
            $"put a +1/+1 counter on this and add {effect.CounterManaColor.ToString().ToLowerInvariant()} mana for each counter",
        EffectKind.GraveyardToBattlefield => $"return a target creature with mana value up to {effect.MaximumTargetManaValue} from your graveyard",
        EffectKind.GrantArtifactFlying => "other artifact creatures you control have flying",
        EffectKind.AnimateArtifacts => $"noncreature artifacts you control become {effect.Amount}/{effect.Amount} creatures until end of turn",
        EffectKind.ReorderLibrary => $"look at the top {effect.Amount} cards and reorder them",
        EffectKind.DrawThenTop => "draw a card and put the source on top",
        EffectKind.DrawThenPayOrTop => $"draw {effect.Amount} cards, then pay life or put cards back",
        EffectKind.SearchForCreature => "put a creature with mana value X or less onto the battlefield",
        EffectKind.Draw when effect.MinimumLifeGained > 0 =>
            $"you draw {Amount(effect, estimate, effect.Amount == 1 ? "card" : "cards")} if you've gained {effect.MinimumLifeGained} or more life this turn",
        EffectKind.ReturnAsEnchantment => "return this card as an enchantment",
        EffectKind.LoseLifeAndCreateTreasure => $"you lose {effect.TriggerLifeLoss} life and create a Treasure token",
        EffectKind.TargetOpponentLifeLoss when effect.AmountFromLifeEvent => "target opponent loses that much life",
        EffectKind.Draw => $"you draw {Amount(effect, estimate)}"
            + (effect.DrawLifeLoss > 0 ? $" and lose {effect.DrawLifeLoss} life" : "")
            + (effect.WinIfLibraryEmpty ? ", then win if your library is empty" : ""),
        EffectKind.LifeGain => $"you gain {Amount(effect, estimate, "life")}",
        EffectKind.LifeLoss => $"you lose {Amount(effect, estimate, "life")}",
        EffectKind.OtherCreatureCounter => "put a +1/+1 counter on another creature you control",
        EffectKind.Evolve => "put a +1/+1 counter on this creature if the entering creature is larger",
        EffectKind.TargetCreatureCounter => "put a +1/+1 counter on a creature you control",
        EffectKind.DoubleCreatureCounters => "double the +1/+1 counters on creatures you control",
        EffectKind.LifeForMana => $"you may pay {effect.Amount} life for each {effect.LifePaymentColor.ToString().ToLowerInvariant()} mana symbol",
        EffectKind.Harness => "harness this permanent",
        EffectKind.BlinkOtherPermanent => "if harnessed, blink another controlled nonland permanent",
        EffectKind.ReturnCreatureCard => "if harnessed, return a creature from your graveyard",
        EffectKind.Offspring => "create a 1/1 token copy if offspring was paid",
        EffectKind.Echo => "pay this creature's upkeep cost or sacrifice it",
        EffectKind.SacrificeArtifactForCounter => "sacrifice an artifact to put a +1/+1 counter on a creature",
        EffectKind.MillOpponents => "mill each opponent for each entering permanent",
        EffectKind.GrantTokenMana => $"your tokens can tap for {GoldfishCardRuleReader.RuleName(effect.TokenTapColor)} mana",
        EffectKind.ReplaceTokens => "apply a replacement to token creation",
        EffectKind.DamageByGraveyard => "deal damage to each opponent equal to the number of noncreature, nonland cards in your graveyard",
        EffectKind.Annihilator => $"the defending player sacrifices {effect.Amount} permanents",
        EffectKind.ShuffleGraveyard => "shuffle your graveyard into your library",
        EffectKind.GraveyardToHand => $"sacrifice {effect.ActivationFoodCost} Food to return a target {GoldfishCardRuleReader.RuleName(effect.RecoveryTarget)} card from your graveyard to your hand",
        EffectKind.SacrificeFoodForDraw => $"sacrifice {effect.ActivationFoodCost} Food to draw {effect.Amount}",
        EffectKind.PoisonEachOpponent => "give a poison counter to each opponent",
        EffectKind.InvestigateFromCounters => "investigate for each counter added",
        EffectKind.SourceCounter when effect.DamageEachOpponent > 0 =>
            $"put a +1/+1 counter on this and deal {effect.DamageEachOpponent} damage to each opponent",
        EffectKind.SourceCounter => $"this card gets {Amount(effect, estimate, "+1/+1 counters")}",
        EffectKind.ManaEqualToCharge => "tap to add mana of any one color equal to charge",
        EffectKind.CastFromGraveyard when effect.GraveyardMaximumManaValue is int limit =>
            $"cast a permanent spell with mana value {limit} or less from your graveyard once on your turn",
        EffectKind.CastFromGraveyard => "sacrifice a land to cast a permanent from your graveyard once on your turn",
        EffectKind.ProtectUntilUntap => "phase out your permanents and lock your life total until your next turn",
        EffectKind.AdditionalTrigger => "matching abilities trigger one additional time",
        EffectKind.AddExistingCounter => "add another counter of a kind already on the targeted permanent",
        EffectKind.RemoveTimeCounter => $"enter with {effect.Amount} time counters and remove one during upkeep",
        EffectKind.SacrificeSource => "sacrifice this permanent",
        EffectKind.ReturnAttackers => "return all attacking creatures to their owners' hands",
        EffectKind.ExchangeHand => "may discard your hand and draw that many cards",
        EffectKind.DestroyPermanents when effect.TappedCreaturesOnly => "destroy all tapped creatures",
        EffectKind.DestroyPermanents => "destroy up to one target artifact or enchantment",
        EffectKind.DamagePermanent => $"deal {effect.Amount} damage to up to one target creature or planeswalker",
        EffectKind.DamageOtherOpponents => "deal the same damage to each other opponent",
        EffectKind.SelfHexproof => "hexproof",
        EffectKind.PhaseOutWithAlly => "phase out this and up to one target creature you control",
        EffectKind.HexproofDuringYourTurn => "this and creatures you control have hexproof on your turn",
        EffectKind.SearchToHand => "search your library for a matching card, put it into your hand, then shuffle",
        EffectKind.GrantFlash => "respond to opposing spells with a payable permanent",
        EffectKind.GrantFlashLegendaryOrArtifact => "respond to opposing spells with a payable legendary or artifact permanent",
        EffectKind.AdditionalLegendaryOrArtifactEntry => "repeat supported entry triggers from legends and artifacts",
        EffectKind.SpellsUncounterable => "prevent spells you control from being countered",
        EffectKind.ShuffleExile => "shuffle your library, then exile the top card to play without paying its mana cost this turn",
        EffectKind.Investigate => $"you create {Amount(effect, estimate, "Clue")}",
        EffectKind.NoncreatureTokenPump => $"this creature gets +{effect.Amount}/+{effect.Amount} for each noncreature token you control",
        EffectKind.DiscardMana => "you can "
            + (effect.DiscardManaSeed is { } seed ? $"pay one {seed.Symbols[0].Colors.ToString().ToLowerInvariant()} mana, " : "")
            + (effect.ActivationTaps ? "tap, and " : "")
            + $"discard a card to add {effect.Amount} {effect.DiscardManaColor.ToString().ToLowerInvariant()} mana",
        EffectKind.PowerMana => $"once on your turn, add mana equal to this creature's power in any combination of {effect.PowerManaColors.ToString().ToLowerInvariant()}",
        EffectKind.PlayExiledTop when effect.ThroughNextOwnTurn =>
            "exile the top card of your library and allow it to be played through your next turn",
        EffectKind.CopyControlledSpell => $"tap to copy an instant or sorcery you control after casting at least {effect.Amount} spells this turn",
        EffectKind.CoinTransform when effect.CoinFlip is { } flip => (flip.OwnTurnOnly ? "on your turn, " : "")
            + $"flip a coin, {flip.Lose.Description} on a loss or {flip.Win.Description} on a win",
        EffectKind.OpponentsDiscard => effect.Amount == 1 ? "each opponent discards a card" : $"each opponent discards {effect.Amount} cards",
        EffectKind.DamageAnyTarget => $"deal {effect.Amount} damage to a targeted player and gain {effect.DrainLifeGain} life",
        EffectKind.ArtifactFromTop => "cast an artifact spell from the top of your library once each own turn",
        EffectKind.BeamMeUp => "cast from the graveyard for the alternate cost and return a creature, exiling this card as it leaves the stack",
        EffectKind.TapForEvasion => "a target creature you control cannot be blocked this turn",
        EffectKind.PaidArtifactCreature => $"pay the optional cost to create a {effect.GrantedToken?.Name} artifact creature token",
        EffectKind.GrantEvasion => effect.Evasion?.OptionalAlly == true
            ? "this creature and up to one other target creature can't be blocked this turn"
            : "this creature can't be blocked this turn",
        EffectKind.ResolutionSequence => "apply the next reward each time this ability resolves this turn",
        EffectKind.PayForDrain => "pay to drain each opponent and gain that much life",
        EffectKind.OpposingEntryTapped => "matching opposing permanents enter tapped",
        EffectKind.ChooseLifeModes => "choose one or more modes and lose life for each",
        EffectKind.ChooseResource => "you create your choice of a Clue, Food, or Treasure",
        EffectKind.Food => $"you create {Amount(effect, estimate, "Food")}",
        EffectKind.SpellsCostLess => $"your {SpellGroup(effect.SpellFilter)} cost {Amount(effect, estimate, "less generic mana")}",
        EffectKind.Blood => $"you create {Amount(effect, estimate, "Blood")}",
        EffectKind.Treasure => $"you create {Amount(effect, estimate, "Treasure")}",
        EffectKind.OpponentLifeLoss when effect.EndStepDamage?.Event == GoldfishEndStepEvent.CreatureCounter =>
            $"deal {effect.Amount} damage to each opponent if you put a counter on a creature this turn",
        EffectKind.OpponentLifeLoss when effect.EndStepDamage?.Event == GoldfishEndStepEvent.PlaneswalkerEntry =>
            $"deal {effect.Amount} damage to each opponent if a planeswalker entered under your control this turn",
        EffectKind.OpponentLifeLoss when effect.EndStepDamage is { } gate =>
            $"deal {effect.Amount} damage to each opponent if your artifacts and creatures have at least {gate.MinimumCounters} counters in total",
        EffectKind.OpponentLifeLoss => $"each opponent loses {Amount(effect, estimate, "life")}",
        EffectKind.OpponentDrawTax => $"create a Treasure unless the drawing player pays {{{effect.Amount}}}",
        EffectKind.TargetOpponentLifeLoss when effect.Trigger == Trigger.OpponentDrawsCard =>
            $"the drawing player loses {Amount(effect, estimate, "life")}",
        EffectKind.TargetOpponentLifeLoss => $"one opponent loses {Amount(effect, estimate, "life")}",
        EffectKind.ForeshadowCounter => $"you put {Amount(effect, estimate, "foreshadow counter")} on this enchantment",
        EffectKind.ColoredMana => $"you add {Amount(effect, estimate)} mana of any color",
        EffectKind.Tokens => $"you create {Amount(effect, estimate, $"creature tokens with {effect.TokenPower} power each")}",
        EffectKind.TeamPump => (effect.ExcludesSource ? "your other creatures" : "your creatures")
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
        Trigger.CreatureOrArtifactEnters => "when a creature or artifact enters under your control",
        Trigger.DrawStep => "at the beginning of your draw step",
        Trigger.SelfOrOtherNontokenLegendaryEnters => "when this or another nontoken legendary permanent enters",
        Trigger.HistoricCast => "when you cast a historic spell",
        Trigger.SelfDies => "when this permanent dies",
        Trigger.DiesAsCreature => "when it dies as a creature",
        Trigger.FirstMain => "at the beginning of your first main phase",

        Trigger.CastOrCopyInstantOrSorcery => "when you cast or copy an instant or sorcery spell",
        Trigger.ClassLevel => "when this Class reaches the required level",
        Trigger.LastTimeCounterRemoved => "when this loses its last time counter",
        Trigger.OwnSecondSpell => "when you cast your second spell each turn",
        Trigger.PlayerSecondSpell => "when a player casts their second spell this turn",
        Trigger.EndStep => effect.EachEndStep ? "at each end step" : "at your end step",
        Trigger.SelfAttack => "when this creature attacks",
        Trigger.GraveyardFromAnywhere => "when this card enters your graveyard from anywhere",
        Trigger.TeamAttack => "when your creatures attack",
        Trigger.SpellCast => "when you cast a spell",
        Trigger.LegendarySpellCast => "when you cast a legendary spell",
        Trigger.HistoricCastOnceEachTurn => "when you cast a historic spell, once each turn",
        Trigger.InstantOrSorceryCast => "when you cast an instant or sorcery spell",
        Trigger.NoncreatureCast => "when you cast a noncreature spell",
        Trigger.Landfall => "when a land enters under your control",
        Trigger.Continuous => "while this permanent is on the battlefield",
        Trigger.ArtifactCreatureCombatDamage => "whenever an artifact creature you control deals combat damage to a player",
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
        Trigger.OpponentDrawsCard => "when an opponent draws a card",
        Trigger.OpponentCastsSpell => "when an opponent casts a spell (inactive without opposition)",
        Trigger.ClueSacrificed => "when you sacrifice a Clue",
        Trigger.SelfCountersAdded => "when +1/+1 counters are put on this creature",
        Trigger.OtherPermanentEnters => "when another permanent enters under your control",
        _ => throw new InvalidOperationException($"Unexpected reading trigger {effect.Trigger}."),
    };

    /// <summary>Describes the cost and tap requirement for an activated effect.</summary>
    private static string Activation(Effect effect)
    {
        if (effect.TargetedTap is { } tap)
        {
            return $"when you pay {tap.Cost.Generic} generic mana and tap this permanent";
        }
        if (effect.PrintedActivation?.SacrificeLandAtLife is not null)
        {
            return "when you sacrifice a land";
        }

        if (effect.ActivationForeshadowCost > 0)
        {
            return $"when you remove {effect.ActivationForeshadowCost} foreshadow counters from this enchantment";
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
