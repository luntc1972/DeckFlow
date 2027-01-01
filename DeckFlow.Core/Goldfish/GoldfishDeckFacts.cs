using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>Caches deck characteristics consulted repeatedly during play.</summary>
internal sealed class GoldfishDeckFacts
{
    /// <summary>Indexes the deck’s cards and supported abilities for quick checks.</summary>
    internal GoldfishDeckFacts(GoldfishDeck deck)
    {
        Cards = Array.AsReadOnly(deck.Commanders.Concat(deck.Library).ToArray());
        HasManaModels = Cards.Any(c => GoldfishPlayer.ManaModel(c.Name) is not null);
        HasLandEntryEvents = Cards.Any(card => card.Effects.Any(effect => effect.Trigger == Trigger.LandEnters));
        HasMagecraftEvents = Cards.Any(card => card.Effects.Any(effect => effect.Trigger == Trigger.Magecraft));
        // Modeled lands enable graveyard recording for mill and permanent removal.
        HasLandModels = HasLandEntryEvents || Cards.Any(card => GoldfishPlayer.LandModel(card.Name) is not null
            || GoldfishPlayer.IsBasicFetchLand(card)
            || (card.IsLand && card.LandEntry.Kind != GoldfishLandEntryKind.None)
            || card.Effects.Any(effect => effect.Kind == EffectKind.Surveil || effect.SacrificesSource));
        HasSpockModels = Cards.Any(c => GoldfishPlayer.SpockModel(c.Name) is not null);
        HasDoctorModels = Cards.Any(c => GoldfishPlayer.DoctorModel(c.Name) is not null);
        HasRalModels = HasMagecraftEvents || Cards.Any(c => GoldfishPlayer.RalModel(c.Name) is not null);
        HasOpponentSearchEvents = Cards.Any(card => card.Effects.Any(effect => effect.Trigger == Trigger.OpponentSearches));
        HasCreatureCounterEndStepEvents = Cards.Any(card => card.Effects.Any(effect =>
            effect.EndStepRule == EndStepRule.CreatureCounterPlaced));
        HasPlaneswalkerEntryEndStepEvents = Cards.Any(card => card.Effects.Any(effect =>
            effect.EndStepRule == EndStepRule.PlaneswalkerEntered));
        HasConditionedEndStepEntries = HasCreatureCounterEndStepEvents || HasPlaneswalkerEntryEndStepEvents;
        HasEndStepOpponentCounts = Cards.Any(card => card.Effects.Any(effect =>
            effect.EndStepRule is EndStepRule.OpponentDraws or EndStepRule.OpponentLandEntries));
        HasAnyPlayerEndStepEvents = Cards.Any(card => card.Effects.Any(effect =>
            effect.WatchesEveryPlayer && effect.Trigger == Trigger.EndStep));
        HasAnyPlayerUpkeepEvents = Cards.Any(card => card.Effects.Any(effect =>
            effect.WatchesEveryPlayer && effect.Trigger == Trigger.TurnStart));
        HasAnyPlayerCreatureEntryEvents = Cards.Any(card => card.Effects.Any(effect =>
            effect.WatchesEveryPlayer && effect.Trigger is Trigger.CreatureEnters or Trigger.OtherCreatureEnters));
        HasOpponentDrawRules = Cards.Any(card => card.Effects.Any(effect => effect.Trigger == Trigger.OpponentDraws));
        HasOpponentSecondDrawRules = Cards.Any(card => card.Effects.Any(effect => effect.Trigger == Trigger.OpponentSecondDraw));
        HasOpponentNoncreatureCastRules = Cards.Any(card => card.Effects.Any(effect => effect.Trigger == Trigger.OpponentNoncreatureCast));
        HasCounselModels = HasOpponentDrawRules || HasOpponentSecondDrawRules || HasOpponentNoncreatureCastRules
            || Cards.Any(c => GoldfishPlayer.CounselModel(c.Name) is not null);
        HasWalkingBallista = Cards.Any(TableGame.IsWalkingBallista);
        HasMarthaClueEvasion = Cards.Any(card => card.Effects.Any(effect => effect.Kind == EffectKind.MarthaClueEvasion));
        HasCommanderEvents = Cards.Any(card => card.Effects.Any(effect => effect.Trigger == Trigger.CommanderEntersOrAttacks));
        HasFirstChargeEvents = Cards.Any(card => card.Effects.Any(effect => effect.Trigger == Trigger.FirstCharge));
        HasPlayableExile = Cards.Any(card => card.Effects.Any(effect => effect.Kind == EffectKind.PlayExiledTop));
        HasFirstTapUntap = Cards.Any(card => card.UntapsFirstTap);
        HasCounterRules = Cards.Any(card => card.CounterMultiplier > 1 || card.TapCounterBonus > 0);
        HasCostReducers = Cards.Any(card => card.Effects.Any(effect => effect.Kind == EffectKind.SpellsCostLess));
        HasTookFoodReplacement = Cards.Any(card => card.Effects.Any(effect => effect.Kind == EffectKind.ReplaceTokenWithAdditionalFood));
        HasArtifactTokenReplacement = Cards.Any(card => card.Effects.Any(effect => effect.Kind is EffectKind.ReplaceClueFoodTreasure or EffectKind.ReplaceFoodWithFoodAndTreasure));
        HasArtifactBlueMana = Cards.Any(card => card.Effects.Any(effect => effect.Kind == EffectKind.ArtifactBlueMana));
        HasTokenGreenMana = Cards.Any(card => card.Effects.Any(effect => effect.Kind == EffectKind.TokenGreenMana));
        TracksArtifactTokens = HasArtifactTokenReplacement || HasArtifactBlueMana || HasTokenGreenMana || Cards.Any(card => card.Effects.Any(effect =>
            effect.Kind == EffectKind.AnimateArtifacts || effect.TokensEnterTapped));
        HasTokenEvents = Cards.Any(card => card.Effects.Any(effect => effect.Trigger is Trigger.TokenMade or Trigger.TokenSacrificed));
        TracksDescend = Cards.Any(card => card.Effects.Any(effect => effect.RequiresDescendEight));
        HasSkirgeMana = Cards.Any(card => card.Effects.Any(effect => effect.Kind == EffectKind.SkirgeDiscardMana));
        HasBogWitchMana = Cards.Any(card => card.Effects.Any(effect => effect.Kind == EffectKind.BogWitchDiscardMana));
        HasDiscardEvents = Cards.Any(card => card.Effects.Any(effect =>
            effect.Trigger is Trigger.OwnCardDiscarded or Trigger.AnyCardDiscarded or Trigger.DiscardBatch));
        HasAnyTokenEvents = Cards.Any(card => card.Effects.Any(effect => effect.Trigger == Trigger.AnyTokenMade));
        HasOpponentCastEvents = Cards.Any(card => card.Effects.Any(effect => effect.Trigger == Trigger.OpponentCastsSpell));
        HasOpponentDrawEvents = Cards.Any(card => card.Effects.Any(effect => effect.Trigger == Trigger.OpponentDrawsCard));
        HasHistoricCastEvents = Cards.Any(card => card.Effects.Any(effect => effect.Trigger == Trigger.HistoricCastOnceEachTurn));
        HasAltarEntryEvents = Cards.Any(card => card.Effects.Any(effect => effect.Trigger == Trigger.OtherPermanentEnters));
        HasLegendaryCastEvents = Cards.Any(card => card.Effects.Any(effect => effect.Trigger == Trigger.LegendarySpellCast));
        HasTokenBatchEvents = Cards.Any(card => card.Effects.Any(effect => effect.Trigger == Trigger.TokenBatchEntered));
        HasWinotaAttack = Cards.Any(card => card.Effects.Any(effect => effect.Kind == EffectKind.WinotaAttack));
        HasNontokenCreatureEntryEvents = Cards.Any(card => card.Effects.Any(effect => effect.Trigger == Trigger.OtherNontokenCreatureEnters));
        HasForecastCastEvents = Cards.Any(card => card.Effects.Any(effect => ForecastsOwnLifeOrDraw(effect)
            && effect.Trigger is Trigger.SpellCast or Trigger.InstantOrSorceryCast or Trigger.NoncreatureCast or Trigger.CreatureCast
                or Trigger.CreatureOrSpacecraftCast or Trigger.HistoricCastOnceEachTurn or Trigger.LegendarySpellCast or Trigger.Magecraft));
        HasForecastStellaCopies = Cards.Any(card => card.Name == GoldfishPlayer.Stella);
        HasForecastResearchCraft = Cards.Any(card => card.Name == GoldfishPlayer.ResearchCraft);
        HasForecastCreatureEntryEvents = Cards.Any(card => card.Effects.Any(effect => ForecastsOwnLifeOrDraw(effect)
            && effect.Trigger is Trigger.CreatureEnters or Trigger.OtherCreatureEnters or Trigger.OtherNontokenCreatureEnters
                or Trigger.OtherPermanentEnters));
        HasForecastLotho = Cards.Any(card => card.Name == "Lotho, Corrupt Shirriff");
        HasForecastOwnDrawDrain = Cards.Any(card => card.Effects.Any(effect =>
            effect.Trigger is Trigger.CardDrawn or Trigger.SecondCardDrawn && effect.Kind == EffectKind.LifeLoss));
        HasForecastRivalDrawDrain = Cards.Any(card => card.Effects.Any(effect => ForecastsRivalDrain(effect)
            && effect.Trigger is Trigger.OpponentDraws or Trigger.OpponentSecondDraw or Trigger.OpponentDrawsCard));
        HasForecastRivalCastDrain = Cards.Any(card => card.Effects.Any(effect => ForecastsRivalDrain(effect)
            && effect.Trigger is Trigger.OpponentCastsSpell or Trigger.OpponentNoncreatureCast));
        HasForecastRivalDiscardDrain = Cards.Any(card => card.Effects.Any(effect => ForecastsRivalDrain(effect)
            && effect.Trigger is Trigger.AnyCardDiscarded or Trigger.DiscardBatch));
        HasForecastDeathEvents = Cards.Any(card => card.Effects.Any(effect =>
            effect.Trigger is Trigger.CreatureDies or Trigger.OtherCreatureDies
            && (ForecastsOwnLifeOrDraw(effect) || ForecastsRivalDrain(effect))));
        NeedsTriggerQueue = HasNontokenCreatureEntryEvents || HasDiscardEvents || HasAnyTokenEvents || HasHistoricCastEvents || HasOpponentDrawEvents || HasAltarEntryEvents
            || HasLegendaryCastEvents || HasTokenBatchEvents
            || Cards.Any(card => card.Effects.Any(effect =>
            effect.Trigger is >= Trigger.CreatureDies and <= Trigger.CreatureOrSpacecraftCast or Trigger.OpponentLifeLost
                or Trigger.EntersAndUpkeep or Trigger.CommanderEntersOrAttacks or Trigger.FirstCharge or Trigger.SelfCountersAdded
                or >= Trigger.ClueSacrificed and <= Trigger.OpponentCastsSpell
            || effect.Kind is EffectKind.TargetCreatureCounter or EffectKind.Echo or EffectKind.RalCoinFlip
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
        HasHistoricFromTop = Cards.Any(card => card.Effects.Any(effect => effect.Kind == EffectKind.HistoricFromTop));
        HasCombatKeywords = Cards.Any(card => card.Effects.Any(effect => effect.Kind is >= EffectKind.DoubleStrike and <= EffectKind.Fabricate));
        HasActivations = Cards.Any(card => card.Effects.Any(effect => effect.ActivationCost is not null));
        BatchDeaths = Cards.Any(card => card.Effects.Any(effect => effect.Trigger is Trigger.CreatureDies or Trigger.OtherCreatureDies));
        ComboAttempts = GoldfishCombos.BuildAttempts(Cards, deck.Combos);
        TableComboAttempts = GoldfishCombos.AddTableAttempts(ComboAttempts, Cards, deck.Combos);
    }

    internal IReadOnlyList<GoldfishCard> Cards { get; }
    internal bool HasCommanderEvents { get; }
    internal bool HasFirstChargeEvents { get; }
    internal bool HasAdditionalLands { get; }
    internal bool HasUntappedLands { get; }
    internal bool HasLegendaryCreatureMana { get; }

    internal bool HasArtifactBlueMana { get; }
    internal bool HasConvoke { get; }
    internal bool HasWarp { get; }
    internal bool HasCycling { get; }
    internal bool HasFreeWithCommander { get; }
    internal bool HasCreatureTapActivations { get; }
    internal bool HasLandsFromTop { get; }
    internal bool HasHistoricFromTop { get; }
    internal bool HasCombatKeywords { get; }
    internal bool HasActivations { get; }
    internal bool BatchDeaths { get; }
    internal bool HasPlayableExile { get; }
    internal bool HasFirstTapUntap { get; }
    internal bool HasCounterRules { get; }
    internal bool HasCostReducers { get; }
    internal bool HasWalkingBallista { get; }
    internal bool HasMarthaClueEvasion { get; }
    internal bool HasTokenEvents { get; }

    internal bool TracksArtifactTokens { get; }
    internal bool HasArtifactTokenReplacement { get; }
    internal bool HasAnyTokenEvents { get; }
    internal bool HasDiscardEvents { get; }
    internal bool HasManaModels { get; }
    internal bool HasLandModels { get; }

    /// <summary>Whether a land in the deck has a source-specific entry effect.</summary>
    internal bool HasLandEntryEvents { get; }

    /// <summary>Whether a card in the deck listens for magecraft.</summary>
    internal bool HasMagecraftEvents { get; }
    internal bool HasSpockModels { get; }
    internal bool HasDoctorModels { get; }
    internal bool HasRalModels { get; }
    internal bool HasCounselModels { get; }

    /// <summary>Whether the deck reacts to each card an opponent draws at a table.</summary>
    internal bool HasOpponentDrawRules { get; }

    /// <summary>Whether this deck includes a card that listens for opponents searching their libraries.</summary>
    internal bool HasOpponentSearchEvents { get; }

    /// <summary>Whether the deck listens for upkeep on other seats' turns.</summary>
    internal bool HasAnyPlayerUpkeepEvents { get; }

    /// <summary>Whether the deck needs to remember who put a counter on a creature this turn.</summary>
    internal bool HasCreatureCounterEndStepEvents { get; }

    /// <summary>Whether the deck needs to remember planeswalker entries this turn.</summary>
    internal bool HasPlaneswalkerEntryEndStepEvents { get; }

    /// <summary>Whether an end-step condition tracks facts recorded during permanent entry.</summary>
    internal bool HasConditionedEndStepEntries { get; }

    /// <summary>Whether an end-step effect counts opponents' draws or land entries.</summary>
    internal bool HasEndStepOpponentCounts { get; }

    /// <summary>Whether the deck has a modeled effect that watches rival end steps.</summary>
    internal bool HasAnyPlayerEndStepEvents { get; }

    /// <summary>Whether the deck listens for creatures entering under other seats' control.</summary>
    internal bool HasAnyPlayerCreatureEntryEvents { get; }

    /// <summary>Whether the deck reacts to an opponent's second draw at a table.</summary>
    internal bool HasOpponentSecondDrawRules { get; }

    /// <summary>Whether the deck reacts to noncreature spells opponents cast at a table.</summary>
    internal bool HasOpponentNoncreatureCastRules { get; }
    internal bool TracksDescend { get; }
    internal bool HasSkirgeMana { get; }
    internal bool HasBogWitchMana { get; }
    /// <summary>Whether any card can listen to an event fired by its controller's cast.</summary>
    internal bool HasForecastCastEvents { get; }

    /// <summary>Whether Stella can supply copies on a third or later spell.</summary>
    internal bool HasForecastStellaCopies { get; }

    /// <summary>Whether cast forecasts can include draws from Research Craft.</summary>
    internal bool HasForecastResearchCraft { get; }

    /// <summary>Whether a creature arrival can cause a battlefield listener's loss or draw.</summary>
    internal bool HasForecastCreatureEntryEvents { get; }

    /// <summary>Whether the deck can field Lotho's second-spell life payment.</summary>
    internal bool HasForecastLotho { get; }

    /// <summary>Whether the deck can lose life when its controller draws.</summary>
    internal bool HasForecastOwnDrawDrain { get; }

    /// <summary>Whether the deck can drain a rival for drawing.</summary>
    internal bool HasForecastRivalDrawDrain { get; }

    /// <summary>Whether the deck can drain a rival on a cast.</summary>
    internal bool HasForecastRivalCastDrain { get; }

    /// <summary>Whether the deck can drain a rival on a discard.</summary>
    internal bool HasForecastRivalDiscardDrain { get; }

    /// <summary>Recognizes effects that can cost life or start a draw reaction.</summary>
    private static bool ForecastsOwnLifeOrDraw(Effect effect) => effect.DrawLifeLoss > 0
        || effect.Kind is EffectKind.LifeLoss or EffectKind.RalCoinFlip or EffectKind.Draw or EffectKind.SacrificeFoodForDraw
            or EffectKind.DrawWithGainedLife or EffectKind.RevealLandOrDraw or EffectKind.Explore;

    /// <summary>Recognizes effects that can drain the player who triggered them.</summary>
    private static bool ForecastsRivalDrain(Effect effect) =>
        effect.Kind is EffectKind.OpponentLifeLoss or EffectKind.TargetOpponentLifeLoss;

    /// <summary>Whether the deck can listen for creature deaths.</summary>
    internal bool HasForecastDeathEvents { get; }

    internal bool HasOpponentCastEvents { get; }

    internal bool HasOpponentDrawEvents { get; }

    internal bool HasLegendaryCastEvents { get; }

    internal bool HasTokenBatchEvents { get; }
    internal bool HasWinotaAttack { get; }

    internal bool HasNontokenCreatureEntryEvents { get; }
    internal bool HasHistoricCastEvents { get; }
    internal bool HasAltarEntryEvents { get; }
    internal bool HasTokenGreenMana { get; }
    internal bool HasTookFoodReplacement { get; }
    internal bool NeedsTriggerQueue { get; }
    internal IReadOnlyList<GoldfishCombos.Attempt> ComboAttempts { get; }
    internal IReadOnlyList<GoldfishCombos.Attempt> TableComboAttempts { get; }
}
