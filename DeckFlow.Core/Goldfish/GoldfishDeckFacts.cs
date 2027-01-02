using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>Caches deck characteristics consulted repeatedly during play.</summary>
internal sealed class GoldfishDeckFacts
{
    /// <summary>Indexes the deck’s cards and supported abilities for quick checks.</summary>
    internal GoldfishDeckFacts(GoldfishDeck deck, GoldfishCardRules cardRules)
    {
        CardRules = cardRules;
        Cards = Array.AsReadOnly(deck.Commanders.Concat(deck.Library).Select(cardRules.BindSparseRules).ToArray());
        HasPowerMana = Cards.Any(card => card.Effects.Any(effect => effect.Kind == EffectKind.PowerMana));
        HasCopyActivations = Cards.Any(card => card.Effects.Any(effect => effect.Kind == EffectKind.CopyControlledSpell));
        HasOwnSecondSpellEvents = Cards.Any(card => card.Effects.Any(effect => effect.Trigger == Trigger.OwnSecondSpell));
        HasChargeMana = Cards.Any(card => card.ChargeMana);
        HasManaModels = HasChargeMana || Cards.Any(c => c.DamageManaColors != ManaColor.None || c.Ritual is not null);
        HasFetchLands = Cards.Any(c => cardRules.LandFetch(c) is not null);
        HasLandSagas = Cards.Any(card => card.Saga is not null);
        HasPostcombatLandActivations = Cards.Any(c => c.LandActivation?.Policy?.AfterCombat == true);
        HasLandModels = HasLandSagas || HasFetchLands || Cards.Any(c => cardRules.LandEntry(c) is not null
            || cardRules.LandTrigger(c.Name) is not null || c.LandActivation is not null || c.LandChannel is not null);
        HasCombatDamageTakenRules = Cards.Any(c => c.Rules.Any(rule => rule.When == GoldfishRuleEvent.CreatureDealsCombatDamageToYou));
        HasCreatureEntryRules = Cards.Any(c => c.Rules.Any(rule => rule.When == GoldfishRuleEvent.OtherCreatureEnters));
        HasAdditionalEntryTriggers = Cards.Any(card => card.AdditionalEntryTriggers > 0);
        HasFlashGrants = Cards.Any(card => card.GrantsFlash || card.GrantsRestrictedFlash);
        HasEntryReplacements = Cards.Any(c => c.TapsOpposingCreatures || c.Effects.Any(e => e.Kind == EffectKind.OpposingEntryTapped));
        HasAdditionalTriggers = Cards.Any(c => c.Effects.Any(e => e.Kind == EffectKind.AdditionalTrigger));
        HasVanishing = Cards.Any(c => c.Effects.Any(e => e.Kind == EffectKind.RemoveTimeCounter));
        HasCounterCastEvents = Cards.Any(c => c.Effects.Any(e => e.Kind == EffectKind.AddExistingCounter));
        HasMagecraftRules = Cards.Any(c => c.Rules.Any(rule => rule.When == GoldfishRuleEvent.CastOrCopyInstantOrSorcery)
            || c.Effects.Any(e => e.Trigger == Trigger.CastOrCopyInstantOrSorcery));
        HasCastRules = Cards.Any(c => c.Rules.Any(rule => rule.When == GoldfishRuleEvent.CastSpell && rule.Controller != "opponent"));
        HasRivalCastRules = Cards.Any(c => c.Rules.Any(rule => rule.When == GoldfishRuleEvent.CastSpell && rule.Controller != "you"));
        HasRivalSearchRules = Cards.Any(c => c.Rules.Any(rule => rule.When == GoldfishRuleEvent.OpponentSearchesLibrary));
        HasRivalDrawStepRules = Cards.Any(c => c.Rules.Any(rule => rule.When == GoldfishRuleEvent.OpponentDrawStep));
        HasRivalSecondDrawRules = Cards.Any(c => c.Rules.Any(rule => rule.When == GoldfishRuleEvent.OpponentDrawsSecondCard));
        HasOpponentCastRules = Cards.Any(c => c.Rules.Any(rule => rule.When == GoldfishRuleEvent.OpponentCastsSpell));
        HasContinuousRules = Cards.Any(c => c.Rules.Any(rule => rule.When == GoldfishRuleEvent.Continuous
            && rule.Actions.Any(action => action.Action == GoldfishOperation.GrantIndestructible)));
        HasArtifactCombatGrant = Cards.Any(c => c.Effects.Any(e => e.Trigger == Trigger.ArtifactCreatureCombatDamage));
        HasTapForEvasion = Cards.Any(c => c.Effects.Any(e => e.TargetedTap is not null));
        HasGraveyardReturnCost = Cards.Any(c => c.Effects.Any(e => e.Kind == EffectKind.BeamMeUp));
        // Keep activation order independent of library slots in paired swap simulations.
        TransmuteSources = Cards.Where(card => card.TransmuteCost is not null)
            .OrderByDescending(card => card.ManaValue)
            .ThenBy(card => card.Name, StringComparer.Ordinal)
            .Select(card => card.Name)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        HasCopyOrLoyaltyEvents = HasCounterCastEvents || HasCopyActivations || Cards.Any(c => c.ReturnedPlaneswalker is not null || c.Storm is not null || c.LoyaltyModes.Count > 0
            || c.Rules.Any(rule => rule.Actions.Any(action => action.Action == GoldfishOperation.CopyNextSpell)));
        HasFlashback = Cards.Any(card => card.FlashbackCost is not null);
        HasHandExchange = Cards.Any(card => card.Rules.Any(rule => rule.Actions is [{ Action: GoldfishOperation.ExchangeHand }]));
        HasVariableSweeps = Cards.Any(card => card.VariableSweep is not null);
        HasLifePayments = Cards.Any(c => c.Effects.Any(e => e.Kind == EffectKind.LifeForMana));
        HasCounterDamage = Cards.Any(TableGame.IsCounterDamageSource);
        HasPrecombatEvasion = Cards.Any(card => card.Effects.Any(effect => effect.Evasion?.BeforeCombat == true));
        HasCommanderEvents = Cards.Any(card => card.Effects.Any(effect => effect.Trigger == Trigger.CommanderEntersOrAttacks));
        HasFirstChargeEvents = Cards.Any(card => card.Effects.Any(effect => effect.Trigger == Trigger.FirstCharge));
        HasPlayableExile = Cards.Any(card => card.Effects.Any(effect => effect.Kind is EffectKind.PlayExiledTop or EffectKind.ShuffleExile)
            || card.Rules.Any(rule => rule.Actions.Any(action => action.ExileToPlay)));
        HasFirstTapUntap = Cards.Any(card => card.UntapsFirstTap);
        HasCounterRules = Cards.Any(card => card.CounterMultiplier > 1 || card.TapCounterBonus > 0);
        HasCostReducers = Cards.Any(card => card.Effects.Any(effect => effect.Kind == EffectKind.SpellsCostLess));
        TokenReplacements = Cards.SelectMany(card => card.Effects)
            .Where(effect => effect.Trigger == Trigger.Continuous && effect.Replacement is not null)
            .Select(effect => effect.Replacement!).Distinct()
            .OrderBy(rule => rule.Order).ThenBy(rule => rule.Inputs).ThenBy(rule => rule.Outputs).ToArray();
        HasBatchAdditions = TokenReplacements.Any(rule => rule.Batch);
        HasArtifactTapMana = Cards.Any(card => card.Effects.Any(effect => effect.Kind == EffectKind.ArtifactTapMana));
        HasTokenTapMana = Cards.Any(card => card.Effects.Any(effect => effect.Kind == EffectKind.GrantTokenMana));
        HasArtifactManaGroups = Cards.Any(card => card.Rules.Any(rule =>
            rule.Actions[0].Action == GoldfishOperation.TapArtifactsForMana));
        TracksArtifactTokens = Cards.Any(card => card.Saga is { Land: false }) || HasArtifactManaGroups || TokenReplacements.Any(rule => !rule.Batch) || HasArtifactTapMana || HasTokenTapMana || Cards.Any(card => card.Effects.Any(effect =>
            effect.Kind == EffectKind.AnimateArtifacts || effect.TokensEnterTapped));
        HasTokenEvents = Cards.Any(card => card.Effects.Any(effect => effect.Trigger is Trigger.TokenMade or Trigger.TokenSacrificed));
        _descendThresholds = Cards.SelectMany(card => card.Effects).Select(effect => effect.MinimumGraveyardPermanents)
            .Where(count => count > 0).Distinct().Order().ToArray();
        HasDiscardMana = Cards.Any(card => card.Effects.Any(effect => effect.Kind == EffectKind.DiscardMana));
        HasDiscardEvents = Cards.Any(card => card.Effects.Any(effect =>
            effect.Trigger is Trigger.OwnCardDiscarded or Trigger.AnyCardDiscarded or Trigger.DiscardBatch));
        HasAnyTokenEvents = Cards.Any(card => card.Effects.Any(effect => effect.Trigger == Trigger.AnyTokenMade));
        HasOpponentCastEvents = Cards.Any(card => card.Effects.Any(effect => effect.Trigger == Trigger.OpponentCastsSpell));
        HasLifeDrawPayments = Cards.Any(card => card.Effects.Any(effect =>
            effect.Kind is EffectKind.DrawWithGainedLife or EffectKind.SurveilThenDraw || effect.OptionalDraw && effect.DrawLifeLoss > 0));
        HasOpponentDrawEvents = Cards.Any(card => card.Effects.Any(effect => effect.Trigger == Trigger.OpponentDrawsCard));
        HasHistoricFromTop = Cards.Any(card => card.Effects.Any(effect => effect.Kind is EffectKind.HistoricFromTop or EffectKind.ArtifactFromTop));
        HasHistoricCastEvents = Cards.Any(card => card.Effects.Any(effect => effect.Trigger is Trigger.HistoricCastOnceEachTurn or Trigger.HistoricCast));
        HasFirstMainEvents = Cards.Any(card => card.Effects.Any(effect => effect.Trigger == Trigger.FirstMain));
        HasLegendaryEntryEvents = Cards.Any(card => card.Effects.Any(effect => effect.Trigger == Trigger.SelfOrOtherNontokenLegendaryEnters));
        HasArtifactEntryRules = Cards.Any(card => card.Rules.Any(rule => rule.When == GoldfishRuleEvent.ArtifactEnters));
        HasCreatureOrArtifactEntry = Cards.Any(card => card.Effects.Any(effect => effect.Trigger == Trigger.CreatureOrArtifactEnters));
        HasSecondSpellEvents = Cards.Any(card => card.Effects.Any(effect => effect.Trigger == Trigger.PlayerSecondSpell));
        HasGrantedDeathReturn = Cards.Any(card => card.SpellMode?.Action == GoldfishSpellAction.GrantDeathReturn);
        HasDeathReturn = HasGrantedDeathReturn || Cards.Any(card => card.Effects.Any(effect => effect.Kind == EffectKind.ReturnAsEnchantment));
        HasOtherPermanentEntryEvents = Cards.Any(card => card.Effects.Any(effect => effect.Trigger == Trigger.OtherPermanentEnters));
        HasLegendaryCastEvents = Cards.Any(card => card.Effects.Any(effect => effect.Trigger == Trigger.LegendarySpellCast));
        HasTokenBatchEvents = Cards.Any(card => card.Effects.Any(effect => effect.Trigger == Trigger.TokenBatchEntered));
        HasAttackEntries = Cards.Any(card => card.Rules.Any(rule => rule.AttackEntry));
        HasNontokenCreatureEntryEvents = Cards.Any(card => card.Effects.Any(effect => effect.Trigger == Trigger.OtherNontokenCreatureEnters));
        HasSelfDeathTriggers = Cards.Any(card => card.Effects.Any(effect => effect.Trigger == Trigger.SelfDies));
        HasReanimation = Cards.Any(card => card.Reanimation is not null);
        HasLevels = Cards.Any(c => c.Effects.Any(e => e.Kind == EffectKind.GainLevel));
        HasHandGrant = Cards.Any(c => c.Effects.Any(e => e.Kind == EffectKind.NoMaximumHandSize));
        HasCounterStorage = Cards.Any(c => c.Effects.Any(e => e.Kind == EffectKind.StoreCounters));
        HasTurnEvents = Cards.Any(card => card.Effects.Any(effect => effect.EndStepDamage?.Event is not null));
        HasEachEndStep = Cards.Any(card => card.Effects.Any(effect => effect.EachEndStep));
        HasDrawStepEvents = Cards.Any(card => card.Effects.Any(effect => effect.Trigger == Trigger.DrawStep));
        HasRestrictedMana = Cards.Any(card => card.RestrictedSpellMana.Amount > 0);
        HasCounterTransform = Cards.Any(card => card.CounterTransformFace is not null);
        HasGraveyardDamage = Cards.Any(card => card.Effects.Any(e => e.Kind == EffectKind.DamageByGraveyard)
            || card.CounterTransformFace?.Effects.Any(e => e.Kind == EffectKind.DamageByGraveyard) == true);
        NeedsTriggerQueue = Cards.Any(card => card.Effects.Any(effect => effect.RequiresHarness))
            || HasOwnSecondSpellEvents || HasPowerMana || HasLevels || HasCounterStorage || HasAdditionalTriggers || HasMagecraftRules || HasVanishing || HasCounterCastEvents
            || HasCounterTransform || HasLegendaryEntryEvents || HasDrawStepEvents || Cards.Any(card => card.VariableSearch is not null)
            || HasSelfDeathTriggers || HasFirstMainEvents || HasReanimation || HasLandSagas || HasCombatDamageTakenRules || HasNontokenCreatureEntryEvents || HasDiscardEvents || HasAnyTokenEvents || HasHistoricCastEvents || HasHistoricFromTop
            || HasArtifactEntryRules || HasCreatureOrArtifactEntry || HasSecondSpellEvents || HasDeathReturn
            || HasOpponentDrawEvents || HasOtherPermanentEntryEvents || HasLegendaryCastEvents || HasTokenBatchEvents || HasCreatureEntryRules
            || Cards.Any(card => card.Effects.Any(effect =>
            effect.Trigger is >= Trigger.CreatureDies and <= Trigger.CreatureOrSpacecraftCast or Trigger.OpponentLifeLost
                or Trigger.ArtifactCreatureCombatDamage
                or Trigger.EntersAndUpkeep or Trigger.CommanderEntersOrAttacks or Trigger.FirstCharge or Trigger.SelfCountersAdded
                or >= Trigger.ClueSacrificed and <= Trigger.OpponentCastsSpell
            || effect.Kind == EffectKind.PayForDrain || effect.MinimumArtifacts > 0
            || effect.Kind is EffectKind.ExtraDrawCounters or EffectKind.MoveCounters
            || effect.Kind is EffectKind.TargetCreatureCounter or EffectKind.Echo or EffectKind.CoinTransform
            || (effect.Kind is EffectKind.Discover or EffectKind.RevealLandOrDraw
                && effect.Trigger is not (Trigger.Resolution or Trigger.Activation))));
        HasAdditionalLands = Cards.Any(card => card.Effects.Any(effect => effect.Kind == EffectKind.AdditionalLand));
        HasUntappedLands = Cards.Any(card => card.Effects.Any(effect => effect.Kind == EffectKind.UntappedLands));
        HasLegendaryCreatureMana = Cards.Any(card => card.Effects.Any(effect => effect.Kind == EffectKind.LegendaryCreatureMana));
        HasConvoke = Cards.Any(card => card.HasConvoke);
        HasWarp = Cards.Any(card => card.WarpCost is not null);
        HasCycling = Cards.Any(card => card.CyclingCost is not null);
        HasFreeWithCommander = Cards.Any(card => card.FreeWithCommander);
        HasCreatureTapActivations = Cards.Any(card => card.Effects.Any(effect => effect.ActivationSubtype is not null));
        HasLandsFromTop = Cards.Any(card => card.Effects.Any(effect => effect.Kind == EffectKind.LandsFromTop));
        HasCombatKeywords = Cards.Any(card => card.LandActivation?.Animation?.Infect == true
            || card.Effects.Any(effect => effect.Kind is >= EffectKind.DoubleStrike and <= EffectKind.Fabricate));
        HasGraveyardShuffle = Cards.Any(card => card.ShufflesGraveyard);
        HasGraveyardCasting = Cards.Any(c => c.Effects.Any(e => e.Kind == EffectKind.CastFromGraveyard));
        HasMilledCardPermission = Cards.Any(c => c.Rules.Any(r => r.Actions[0].Action == GoldfishOperation.Mill));
        HasChargeOutput = Cards.Any(c => c.Effects.Any(e => e.Kind == EffectKind.ManaEqualToCharge));
        HasTurnHexproof = Cards.Any(c => c.Effects.Any(e => e.Kind == EffectKind.HexproofDuringYourTurn));
        HasGraveyardRecovery = Cards.Any(card => card.VariableSearch is { Graveyard: true }
            || card.Effects.Any(effect => effect.Kind is EffectKind.GraveyardToHand or EffectKind.GraveyardToBattlefield or EffectKind.ReturnCreatureCard));
        HasActivatedSacrifice = Cards.Any(card => card.Effects.Any(effect =>
            effect.PrintedActivation is { SacrificeSelf: true } or { SacrificeLandAtLife: not null }));
        HasActivations = Cards.Any(card => card.Effects.Any(effect => effect.ActivationCost is not null));
        BatchDeaths = Cards.Any(card => card.Effects.Any(effect => effect.Trigger is Trigger.CreatureDies or Trigger.OtherCreatureDies));
        ComboAttempts = GoldfishCombos.BuildAttempts(Cards, deck.Combos, cardRules.ComboPolicy);
        TableComboAttempts = GoldfishCombos.AddTableAttempts(ComboAttempts, Cards, deck.Combos, cardRules.ComboPolicy);
    }

    internal GoldfishCardRules CardRules { get; }

    internal IReadOnlyList<GoldfishCard> Cards { get; }
    internal bool HasCommanderEvents { get; }
    internal bool HasFirstChargeEvents { get; }
    internal bool HasAdditionalLands { get; }
    internal bool HasUntappedLands { get; }
    internal bool HasLegendaryCreatureMana { get; }

    internal bool HasArtifactTapMana { get; }
    internal bool HasConvoke { get; }
    internal bool HasWarp { get; }
    internal bool HasCycling { get; }
    internal bool HasFreeWithCommander { get; }
    internal bool HasCreatureTapActivations { get; }
    internal bool HasLandsFromTop { get; }
    internal bool HasHistoricFromTop { get; }
    internal bool HasCombatKeywords { get; }
    internal bool HasGraveyardShuffle { get; }
    internal bool HasGraveyardCasting { get; }
    internal bool HasMilledCardPermission { get; }
    internal bool HasChargeOutput { get; }
    internal bool HasTurnHexproof { get; }
    internal bool HasRestrictedMana { get; }
    internal bool HasCounterTransform { get; }
    internal bool HasGraveyardDamage { get; }
    internal bool HasSelfDeathTriggers { get; }
    internal bool HasGraveyardRecovery { get; }
    internal bool HasReanimation { get; }
    internal bool HasActivatedSacrifice { get; }
    internal bool HasActivations { get; }
    internal bool BatchDeaths { get; }
    internal bool HasPlayableExile { get; }
    internal bool HasFirstTapUntap { get; }
    internal bool HasCounterRules { get; }
    internal bool HasCostReducers { get; }
    internal bool HasCounterDamage { get; }
    internal bool HasPrecombatEvasion { get; }
    internal bool HasTokenEvents { get; }

    internal bool TracksArtifactTokens { get; }
    internal IReadOnlyList<GoldfishTokenReplacement> TokenReplacements { get; }
    internal bool HasAnyTokenEvents { get; }
    internal bool HasDiscardEvents { get; }
    internal bool HasManaModels { get; }
    internal bool HasChargeMana { get; }
    internal bool HasLandSagas { get; }
    internal bool HasPostcombatLandActivations { get; }
    internal bool HasLandModels { get; }
    internal bool HasFetchLands { get; }
    internal bool HasCombatDamageTakenRules { get; }
    internal bool HasCreatureEntryRules { get; }
    internal bool HasAdditionalEntryTriggers { get; }
    internal bool HasFlashGrants { get; }
    internal bool HasEntryReplacements { get; }
    internal bool HasAdditionalTriggers { get; }
    internal bool HasVanishing { get; }
    internal bool HasCounterCastEvents { get; }
    internal bool HasMagecraftRules { get; }
    internal bool HasCastRules { get; }
    internal bool HasRivalCastRules { get; }
    internal bool HasRivalSearchRules { get; }
    internal bool HasRivalDrawStepRules { get; }
    internal bool HasRivalSecondDrawRules { get; }
    internal bool HasOpponentCastRules { get; }
    internal bool HasContinuousRules { get; }
    internal bool HasArtifactCombatGrant { get; }
    internal bool HasTapForEvasion { get; }
    internal bool HasGraveyardReturnCost { get; }
    internal IReadOnlyList<string> TransmuteSources { get; }
    internal bool HasLevels { get; }
    internal bool HasHandGrant { get; }
    internal bool HasCounterStorage { get; }
    internal bool HasCopyOrLoyaltyEvents { get; }
    internal bool HasFlashback { get; }
    internal bool HasHandExchange { get; }
    internal bool HasVariableSweeps { get; }
    internal bool HasLifePayments { get; }
    private readonly int[] _descendThresholds;
    internal bool TracksDescend => _descendThresholds.Length > 0;

    internal int DeckDescendShortfall(int permanents)
    {
        foreach (int threshold in _descendThresholds)
        {
            if (threshold > permanents)
            {
                return threshold - permanents;
            }
        }
        return 0;
    }

    internal bool HasDiscardMana { get; }
    internal bool HasOpponentCastEvents { get; }

    internal bool HasLifeDrawPayments { get; }
    internal bool HasOpponentDrawEvents { get; }

    internal bool HasLegendaryCastEvents { get; }

    internal bool HasTokenBatchEvents { get; }
    internal bool HasAttackEntries { get; }

    internal bool HasNontokenCreatureEntryEvents { get; }
    internal bool HasHistoricCastEvents { get; }
    internal bool HasArtifactEntryRules { get; }
    internal bool HasLegendaryEntryEvents { get; }
    internal bool HasCreatureOrArtifactEntry { get; }
    internal bool HasPowerMana { get; }
    internal bool HasCopyActivations { get; }
    internal bool HasOwnSecondSpellEvents { get; }
    internal bool HasSecondSpellEvents { get; }
    internal bool HasGrantedDeathReturn { get; }
    internal bool HasDeathReturn { get; }
    internal bool HasOtherPermanentEntryEvents { get; }
    internal bool HasTokenTapMana { get; }
    internal bool HasArtifactManaGroups { get; }
    internal bool HasBatchAdditions { get; }
    internal bool HasFirstMainEvents { get; }
    internal bool HasEachEndStep { get; }
    internal bool HasTurnEvents { get; }
    internal bool HasDrawStepEvents { get; }
    internal bool NeedsTriggerQueue { get; }
    internal IReadOnlyList<GoldfishCombos.Attempt> ComboAttempts { get; }
    internal IReadOnlyList<GoldfishCombos.Attempt> TableComboAttempts { get; }
}
