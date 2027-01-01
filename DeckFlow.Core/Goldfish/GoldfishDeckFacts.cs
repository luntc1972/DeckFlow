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
        HasEnterpriseC = Cards.Any(c => c.Name == GoldfishPlayer.EnterpriseC);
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
        foreach (var card in Cards)
        {
            if (!card.IsPermanent)
            {
                continue;
            }

            foreach (var effect in card.Effects)
            {
                HasForecastEntryLifePayments |= effect.Kind is EffectKind.LifeLoss or EffectKind.DrawWithGainedLife
                    || effect.DrawLifeLoss > 0;
                HasForecastEntryDiscards |= effect.Kind == EffectKind.OpponentsDiscard;
            }

            if (HasForecastEntryLifePayments && HasForecastEntryDiscards)
            {
                break;
            }
        }
        HasForecastLandfall = Cards.Any(card => card.Effects.Any(effect =>
            effect.Trigger == Trigger.Landfall && ForecastsOwnLifeDrawOrTokens(effect)));
        HasForecastCastEvents = Cards.Any(card => card.Effects.Any(effect =>
            (ForecastsOwnLifeOrDraw(effect) || (HasForecastLandfall && effect.Kind == EffectKind.LandsFromHand))
            && effect.Trigger is Trigger.SpellCast or Trigger.InstantOrSorceryCast or Trigger.NoncreatureCast or Trigger.CreatureCast
                or Trigger.CreatureOrSpacecraftCast or Trigger.HistoricCastOnceEachTurn or Trigger.LegendarySpellCast or Trigger.Magecraft));
        HasForecastCastTokens = Cards.Any(card => card.Effects.Any(effect => GoldfishPlayer.MakesForecastTokens(effect)
            && effect.Trigger is Trigger.SpellCast or Trigger.InstantOrSorceryCast or Trigger.NoncreatureCast or Trigger.CreatureCast
                or Trigger.CreatureOrSpacecraftCast or Trigger.HistoricCastOnceEachTurn or Trigger.LegendarySpellCast or Trigger.Magecraft));
        HasForecastCastTreasure = HasForecastCastTokens && Cards.Any(card => card.Effects.Any(effect =>
            effect.Kind == EffectKind.Treasure && effect.Trigger is Trigger.SpellCast or Trigger.InstantOrSorceryCast
                or Trigger.NoncreatureCast or Trigger.CreatureCast or Trigger.CreatureOrSpacecraftCast
                or Trigger.HistoricCastOnceEachTurn or Trigger.LegendarySpellCast or Trigger.Magecraft));
        HasForecastStellaCopies = Cards.Any(card => card.Name == GoldfishPlayer.Stella);
        HasForecastResearchCraft = Cards.Any(card => card.Name == GoldfishPlayer.ResearchCraft);
        HasForecastRevealTop = Cards.Any(card => card.Effects.Any(effect => effect.Kind == EffectKind.RevealTop));
        HasForecastCommanderLandEntries = HasForecastLandfall && Cards.Any(card => card.Effects.Any(effect =>
            effect.Trigger == Trigger.CommanderEntersOrAttacks && GoldfishPlayer.ForecastsListenerLands(effect)));
        HasForecastCreatureEntryEvents = Cards.Any(card => card.Effects.Any(effect =>
            (ForecastsOwnLifeDrawOrTokens(effect) || (HasForecastLandfall && GoldfishPlayer.ForecastsListenerLands(effect)))
            && effect.Trigger is Trigger.CreatureEnters or Trigger.OtherCreatureEnters or Trigger.OtherNontokenCreatureEnters
                or Trigger.OtherPermanentEnters));
        HasOptionalLifeDraw = Cards.Any(card => card.Effects.Any(effect => effect.Kind == EffectKind.DrawWithGainedLife));
        HasForecastLifeGainReaction = Cards.Any(card => card.Effects.Any(effect =>
            effect.Trigger == Trigger.LifeGained && ForecastsRivalDrain(effect)));
        HasForecastRivalControlledEntry = Cards.Any(card => card.Effects.Any(effect =>
            effect.Trigger is (Trigger.CreatureEnters or Trigger.OtherCreatureEnters) && ForecastsRivalReaction(effect)));
        HasForecastRivalEntryReaction = Cards.Any(card => card.Effects.Any(effect =>
            effect.WatchesEveryPlayer && effect.Trigger is (Trigger.CreatureEnters or Trigger.OtherCreatureEnters)
            && ForecastsRivalReaction(effect)));
        HasForecastGiftDrawReaction = Cards.Any(card => card.Effects.Any(effect =>
            effect.Trigger is Trigger.CardDrawn or Trigger.SecondCardDrawn && ForecastsRivalReaction(effect)));
        HasForecastLotho = Cards.Any(card => card.Name == "Lotho, Corrupt Shirriff");
        HasForecastOwnDrawReaction = Cards.Any(card => card.Effects.Any(effect =>
            effect.Trigger is Trigger.CardDrawn or Trigger.SecondCardDrawn && (effect.Kind == EffectKind.LifeLoss || GoldfishPlayer.MakesForecastTokens(effect))));
        HasForecastRivalDrawDrain = Cards.Any(card => card.Effects.Any(effect => ForecastsRivalReaction(effect)
            && effect.Trigger is Trigger.OpponentDraws or Trigger.OpponentSecondDraw or Trigger.OpponentDrawsCard));
        HasForecastRivalCastDrain = Cards.Any(card => card.Effects.Any(effect => ForecastsRivalReaction(effect)
            && effect.Trigger is Trigger.OpponentCastsSpell or Trigger.OpponentNoncreatureCast));
        HasForecastRivalDiscardDrain = Cards.Any(card => card.Effects.Any(effect => ForecastsRivalReaction(effect)
            && effect.Trigger is Trigger.OwnCardDiscarded or Trigger.AnyCardDiscarded or Trigger.DiscardBatch));
        HasForecastDeathTokens = Cards.Any(card => card.Effects.Any(effect =>
            effect.Trigger is (Trigger.CreatureDies or Trigger.OtherCreatureDies) && GoldfishPlayer.MakesForecastTokens(effect)));
        HasForecastDeathEvents = Cards.Any(card => card.Effects.Any(effect =>
            effect.Trigger is Trigger.CreatureDies or Trigger.OtherCreatureDies
            && (ForecastsOwnLifeOrDraw(effect) || ForecastsRivalReaction(effect))));
        NeedsTriggerQueue = HasNontokenCreatureEntryEvents || HasDiscardEvents || HasAnyTokenEvents || HasHistoricCastEvents || HasOpponentDrawEvents || HasAltarEntryEvents
            || HasLegendaryCastEvents || HasTokenBatchEvents
            || Cards.Any(card => card.Effects.Any(effect =>
            effect.Trigger is >= Trigger.CreatureDies and <= Trigger.CreatureOrSpacecraftCast or Trigger.OpponentLifeLost
                or Trigger.EntersAndUpkeep or Trigger.CommanderEntersOrAttacks or Trigger.FirstCharge or Trigger.SelfCountersAdded
                or >= Trigger.ClueSacrificed and <= Trigger.OpponentCastsSpell
            || effect.Kind is EffectKind.TargetCreatureCounter or EffectKind.Echo or EffectKind.RalCoinFlip
            || (effect.Kind is EffectKind.Discover or EffectKind.RevealTop or EffectKind.RevealLandOrDraw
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

    /// <summary>Whether the deck can put Enterprise-C onto the battlefield.</summary>
    internal bool HasEnterpriseC { get; }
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

    /// <summary>Whether cast or copy listeners in this deck can produce tokens.</summary>
    internal bool HasForecastCastTokens { get; }

    /// <summary>Whether Stella can supply copies on a third or later spell.</summary>
    internal bool HasForecastStellaCopies { get; }

    /// <summary>Whether cast forecasts can include draws from Research Craft.</summary>
    internal bool HasForecastResearchCraft { get; }

    /// <summary>Whether a creature arrival can cause an own listener's loss, draw, or token batch.</summary>
    internal bool HasForecastCreatureEntryEvents { get; }

    /// <summary>Whether the deck can field Lotho's second-spell life payment.</summary>
    internal bool HasForecastLotho { get; }

    /// <summary>Whether an own draw can cost life directly or make tokens.</summary>
    internal bool HasForecastOwnDrawReaction { get; }

    /// <summary>Whether the deck can drain a rival for drawing.</summary>
    internal bool HasForecastRivalDrawDrain { get; }

    /// <summary>Whether the deck can drain a rival on a cast.</summary>
    internal bool HasForecastRivalCastDrain { get; }

    /// <summary>Whether the deck can drain a rival on a discard.</summary>
    internal bool HasForecastRivalDiscardDrain { get; }

    /// <summary>Recognizes effects that can cost life or start a draw reaction.</summary>
    private static bool ForecastsOwnLifeOrDraw(Effect effect) => effect.DrawLifeLoss > 0
        || effect.Kind is EffectKind.LifeLoss or EffectKind.RalCoinFlip or EffectKind.Draw or EffectKind.SacrificeFoodForDraw
            or EffectKind.DrawWithGainedLife or EffectKind.RevealTop or EffectKind.RevealLandOrDraw or EffectKind.Explore;

    /// <summary>Recognizes an own listener that affects the forecast directly or via token entries.</summary>
    private static bool ForecastsOwnLifeDrawOrTokens(Effect effect) =>
        ForecastsOwnLifeOrDraw(effect) || GoldfishPlayer.MakesForecastTokens(effect);

    /// <summary>Whether this deck can lose life, draw, or make tokens when a land enters.</summary>
    internal bool HasForecastLandfall { get; }

    /// <summary>Whether casting a ritual can make Treasure.</summary>
    internal bool HasForecastCastTreasure { get; }

    /// <summary>Whether commander entry listeners can place lands that trigger landfall.</summary>
    internal bool HasForecastCommanderLandEntries { get; }

    /// <summary>Whether the deck can reveal a card that becomes a land entry or a draw.</summary>
    internal bool HasForecastRevealTop { get; }

    /// <summary>Whether this deck can drain the pilot when a rival creature enters.</summary>
    internal bool HasForecastRivalEntryReaction { get; }

    /// <summary>Whether this deck can drain a rival when its own creature enters.</summary>
    internal bool HasForecastRivalControlledEntry { get; }

    /// <summary>Whether a life-gain trigger can pay life to draw cards.</summary>
    internal bool HasOptionalLifeDraw { get; }

    /// <summary>Whether this deck can drain a rival after gaining life.</summary>
    internal bool HasForecastLifeGainReaction { get; }

    /// <summary>Whether this deck can drain a rival after drawing its own card.</summary>
    internal bool HasForecastGiftDrawReaction { get; }

    /// <summary>Recognizes rival effects that can drain directly or through a life gain listener.</summary>
    private bool ForecastsRivalReaction(Effect effect) =>
        ForecastsRivalDrain(effect) || (HasForecastLifeGainReaction && effect.Kind == EffectKind.LifeGain);

    /// <summary>Recognizes effects that can drain the player who triggered them.</summary>
    private static bool ForecastsRivalDrain(Effect effect) =>
        effect.Kind is EffectKind.OpponentLifeLoss or EffectKind.TargetOpponentLifeLoss;

    /// <summary>Whether the deck can listen for creature deaths.</summary>
    internal bool HasForecastDeathEvents { get; }

    /// <summary>Flags decks whose fetched permanents can cost life even without a listener.</summary>
    internal bool HasForecastEntryLifePayments { get; }

    /// <summary>Flags decks whose fetched permanents can trigger discard drains on entry.</summary>
    internal bool HasForecastEntryDiscards { get; }

    /// <summary>Whether a creature death can create tokens in this deck.</summary>
    internal bool HasForecastDeathTokens { get; }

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
