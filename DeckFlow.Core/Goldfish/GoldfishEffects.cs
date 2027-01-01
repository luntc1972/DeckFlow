using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Goldfish.GoldfishStatistics;

namespace DeckFlow.Core.Goldfish;

/// <summary>Applies native and supplied card effects to a goldfish game.</summary>
internal static class GoldfishEffects
{
    private static GoldfishCard Token { get; } = new() { Name = "Creature token", IsCreature = true };

    private static GoldfishCard EvasiveToken { get; } = Token with { IsEvasive = true, HasFlying = true };

    /// <summary>Creates a creature token and announces its entry unless a batch will announce it.</summary>
    internal static GoldfishPlayer.Permanent CreateToken(GoldfishPlayer player, int power, bool evasive = false,
        bool attacking = false, IReadOnlyList<string>? subtypes = null, int? toughness = null,
        ManaColor colors = ManaColor.None, bool inBatch = false)
    {
        int extraFood = player.TookFoodReplacementCount;
        GoldfishPlayer.Permanent token = AddCreatureToken(player, power, evasive, attacking, subtypes, toughness, colors);
        if (!inBatch)
        {
            player.CreatureTokenEntered(token, extraFood);
        }

        return token;
    }

    /// <summary>Places a creature token on the battlefield with its initial characteristics.</summary>
    private static GoldfishPlayer.Permanent AddCreatureToken(GoldfishPlayer player, int power, bool evasive,
        bool attacking, IReadOnlyList<string>? subtypes, int? toughness, ManaColor colors)
    {
        GoldfishCard card = evasive ? EvasiveToken : Token;
        if (subtypes is { Count: > 0 })
        {
            card = card with { CreatureSubtypes = subtypes };
        }

        if (colors != ManaColor.None)
        {
            card = card with { Types = CardType.Creature, CreatureColors = colors };
        }

        var token = new GoldfishPlayer.Permanent(card, -1, player.Driver.Turn, false, attacking, power, player.Driver.OwnTurns)
        { LeavesAtEndOfTurn = attacking, BaseToughness = toughness };
        player.Board.Add(token);
        return token;
    }

    /// <summary>Checks whether the pilot chooses tokens for fabricate.</summary>
    internal static bool FabricatesTokens(GoldfishPlayer player, GoldfishPlayer.Permanent? source) =>
        player.Board.Any(permanent => permanent.Creature && permanent != source)
        || player.Board.Any(permanent => !permanent.Land && permanent.Card.Effects.Any(payoff =>
            payoff.MinimumCharge <= permanent.Charge
            && payoff.Trigger is Trigger.CreatureEnters or Trigger.OtherCreatureEnters));

    /// <summary>Places a batch of creature tokens and announces their entry together when required.</summary>
    private static void CreateCreatureBatch(GoldfishPlayer player, int count, int power, bool evasive = false,
        IReadOnlyList<string>? subtypes = null, int? toughness = null, ManaColor colors = ManaColor.None,
        bool stopOnFinish = false)
    {
        if (count <= 0 || (stopOnFinish && player.Driver.Finished))
        {
            return;
        }

        int extraFood = player.TookFoodReplacementCount;
        if (extraFood == 0 && !player.HasTokenBatchEvents)
        {
            for (int i = 0; i < count && (!stopOnFinish || !player.Driver.Finished); i++)
            {
                GoldfishPlayer.Permanent token = AddCreatureToken(player, power, evasive, false, subtypes, toughness, colors);
                player.CreatureEntered(token, isToken: true);
            }

            return;
        }

        var batch = new GoldfishPlayer.Permanent[count];
        for (int i = 0; i < count; i++)
        {
            batch[i] = AddCreatureToken(player, power, evasive, false, subtypes, toughness, colors);
        }

        player.CreatureTokensEntered(batch, extraFood);
    }

    /// <summary>Applies the active effects on the requested card that match the event.</summary>
    internal static void Apply(GoldfishPlayer player, GoldfishCard card, Trigger trigger, GoldfishPlayer.Permanent? source, int damage = 0, bool free = false)
    {
        bool poisonedOpponents = false;
        foreach (Effect effect in card.Effects)
        {
            if (!Matches(effect.Trigger, trigger) || player.Driver.Finished
                || (source?.Charge ?? 0) < effect.MinimumCharge || (free && effect.AmountFromX))
            {
                continue;
            }

            ApplyEffect(player, effect, source, damage, deferPoisonOutcome: true);
            poisonedOpponents |= effect.Kind == EffectKind.PoisonEachOpponent;
        }

        if (poisonedOpponents)
        {
            player.Driver.ResolvePoisonOutcome();
        }
    }

    /// <summary>Applies a source's magecraft effects with the cast or copy's trigger multiplier.</summary>
    internal static void ApplyMagecraft(GoldfishPlayer player, GoldfishPlayer.Permanent source, int repetitions)
    {
        foreach (Effect effect in source.Card.Effects)
        {
            if (effect.Trigger != Trigger.Magecraft || !source.IsActive(effect) || player.Driver.Finished)
            {
                continue;
            }

            // Keep doubled fixed draws and Treasures in the same batch as the original card models.
            if (repetitions > 1 && effect.Approximation is null && effect.Kind is EffectKind.Draw or EffectKind.Treasure)
            {
                ApplyEffect(player, effect with
                {
                    Amount = effect.Amount * repetitions,
                }, source);
                continue;
            }

            for (int i = 0; i < repetitions && !player.Driver.Finished; i++)
            {
                ApplyEffect(player, effect, source);
            }
        }
    }

    /// <summary>Resolves one modeled effect using the source and details of the triggering event.</summary>
    internal static void ApplyEffect(GoldfishPlayer player, Effect effect, GoldfishPlayer.Permanent? source, int eventAmount = 0,
        int? casterPosition = null, GoldfishPlayer.Permanent? eventTarget = null, bool deferPoisonOutcome = false)
    {
        if (effect.RequiresDescendEight && !player.HasDescendEight)
        {
            return;
        }

        int fixedAmount = effect.Amount;
        if (effect.EndStepRule != EndStepRule.None)
        {
            if (!player.MeetsEndStepCondition(effect.EndStepRule))
            {
                return;
            }

            if (effect.EndStepRule is EndStepRule.OpponentDraws or EndStepRule.OpponentLandEntries)
            {
                fixedAmount *= player.CountEndStepOpponents(effect.EndStepRule);
                if (fixedAmount == 0)
                {
                    return;
                }
            }
        }

        if (effect.Approximation is { } approximation)
        {
            fixedAmount = player.ResolveAmount(approximation, source);
            if (fixedAmount == 0)
            {
                return;
            }
        }
        else if (effect.AmountFromSourcePower)
        {
            if (source is null || source.Removed || !player.Board.Contains(source))
            {
                return;
            }

            fixedAmount = Math.Clamp(Power(player, source), 0, GoldfishPlayer.CounterLimit);
            if (fixedAmount == 0)
            {
                return;
            }
        }

        int amount = effect.AmountFromLifeEvent || effect.AmountFromDamage ? eventAmount : fixedAmount;
        switch (effect.Kind)
        {
            case EffectKind.AnimateArtifacts:
                foreach (var artifact in player.Board)
                {
                    if (artifact.Artifact && !artifact.Creature)
                    {
                        artifact.AnimatedBasePower = fixedAmount;
                    }
                }
                break;
            case EffectKind.RevealLands:
                player.RevealLands(amount, effect.LandsEnterTapped);
                break;
            case EffectKind.ExilePermanents:
                player.ExilePermanents(amount);
                break;
            case EffectKind.PlayExiledTop:
                player.ExilePlayableTop();
                break;
            case EffectKind.CommanderCounter:
                var commander = player.Board.Find(permanent => permanent.Id == eventAmount);
                if (commander is not null)
                {
                    AddPowerCounters(player, commander, amount);
                }
                break;
            case EffectKind.OtherCreatureCounter:
            case EffectKind.TargetCreatureCounter:
            case EffectKind.SacrificeArtifactForCounter:
                if (eventTarget is not null && (effect.Kind != EffectKind.OtherCreatureCounter || eventTarget != source)
                    && player.Board.Contains(eventTarget) && eventTarget.Creature && !eventTarget.Removed
                    && (source is null || GoldfishCounterEngineCards.CanTargetForCounter(source, eventTarget)))
                {
                    AddPowerCounters(player, eventTarget, amount);
                }
                break;
            case EffectKind.MarthaClueEvasion:
                if (eventTarget is not null && !player.CanTargetMarthaAlly(eventTarget))
                {
                    break;
                }

                if (source is not null && !source.Removed)
                {
                    source.TemporaryUnblockable = true;
                }

                if (eventTarget is not null)
                {
                    eventTarget.TemporaryUnblockable = true;
                }
                break;
            case EffectKind.BelladonnaTokenEntry:
                if (source is not null)
                {
                    ResolveBelladonnaToken(player, source);
                }
                break;
            case EffectKind.ChooseClueFoodTreasure:
                player.MakeTokens(player.ChooseClueFoodTreasure(), amount);
                break;
            case EffectKind.MillOpponents:
                player.Driver.MillAltarOpponents(eventAmount);
                break;
            case EffectKind.Echo:
                if (source is { Removed: false, EchoPaid: false } && source.EnteredOnOwnerTurn == player.Driver.OwnTurns - 1)
                {
                    source.EchoPaid = player.Mana.Pay(new Cost { Generic = amount });
                    if (!source.EchoPaid)
                    {
                        player.Remove(source);
                    }
                }
                break;
            case EffectKind.DoubleCreatureCounters:
                foreach (var creature in player.Board)
                {
                    if (creature.Creature && !creature.Removed && creature.PowerCounters > 0)
                    {
                        AddPowerCounters(player, creature, creature.PowerCounters, resolve: false);
                    }
                }

                player.ResolveTriggers();
                break;
            case EffectKind.Evolve:
                if (source is not null && player.Board.Contains(source) && GoldfishCounterEngineCards.CanEvolve(player, source, eventTarget))
                {
                    AddPowerCounters(player, source, amount);
                }
                break;
            case EffectKind.Scry:
            case EffectKind.Surveil:
                player.OrderLandCards(amount, surveil: effect.Kind == EffectKind.Surveil);
                break;
            case EffectKind.InvestigateFromCounters:
                player.Investigate(eventAmount);
                break;
            case EffectKind.Investigate:
                player.Investigate(amount);
                break;
            case EffectKind.Food:
                player.MakeTokens(GoldfishTokenType.Food, amount);
                break;
            case EffectKind.Blood:
                player.MakeTokens(GoldfishTokenType.Blood, amount);
                break;
            case EffectKind.RalCoinFlip:
                if (source is not null)
                {
                    player.ResolveRalFlip(source);
                }
                break;
            case EffectKind.PoisonEachOpponent:
                player.Driver.PoisonOpponents(amount);
                if (!deferPoisonOutcome)
                {
                    player.Driver.ResolvePoisonOutcome();
                }
                break;
            case EffectKind.Proliferate:
                player.Proliferate();
                break;
            case EffectKind.Explore:
                if (source is { Creature: true, Removed: false })
                {
                    player.Explore(source);
                }
                break;
            case EffectKind.RevealTop:
                player.RevealTop();
                break;
            case EffectKind.RevenantSurveil:
                player.SurveilForRevenant();
                break;
            case EffectKind.DrawWithGainedLife:
                if (player.CanPayForLifeDraw(amount))
                {
                    player.Driver.ChangeLife(-amount, checkForLoss: true);
                    player.Draw(amount);
                }
                break;
            case EffectKind.Draw:
            case EffectKind.SacrificeFoodForDraw:
                if ((effect.MinimumLifeGained == 0 || player.LifeGainedThisTurn >= effect.MinimumLifeGained)
                    && (!effect.OptionalDraw || player.CanDrawOptionally(amount)))
                {
                    player.Draw(amount, lifeLoss: effect.DrawLifeLoss);
                }
                if (!player.Driver.Finished && effect.LandFollowup is { } lands)
                {
                    ApplyEffect(player, lands, source);
                }
                break;
            case EffectKind.TargetCharge:
                if (GoldfishStation.ChooseChargeTarget(player) is { } target)
                {
                    player.AddCharge(target, amount);
                }
                break;
            case EffectKind.SourceCounter:
                if (source is { Removed: false })
                {
                    AddPowerCounters(player, source, amount);
                }
                break;
            case EffectKind.ForeshadowCounter:
                if (source is { Removed: false })
                {
                    int counters = player.CounterAmount(source.Card, amount);
                    source.ForeshadowCounters += counters;
                    player.RecordCreatureCounterPlacement(source, counters);
                }
                break;
            case EffectKind.LandsFromHand:
                for (int i = 0; i < amount && !player.Driver.Finished; i++)
                {
                    if (!player.Policy.PutLandFromHand(effect.LandsEnterTapped))
                    {
                        break;
                    }
                }
                break;
            case EffectKind.Charge:
                if (source is not null)
                {
                    player.AddCharge(source, amount);
                }
                break;
            case EffectKind.Tokens:
                string[] subtypes = effect.TokenSubtypes.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                CreateCreatureBatch(player, fixedAmount, effect.TokenPower, subtypes: subtypes,
                    toughness: effect.Toughness, colors: effect.TokenColors);
                break;
            case EffectKind.Prowess:
                if (source is { Creature: true, Removed: false })
                {
                    source.TemporaryPower += amount;
                    source.TemporaryToughness += amount;
                }
                break;
            case EffectKind.Afterlife:
                CreateCreatureBatch(player, amount, 1, evasive: true, stopOnFinish: true);
                break;
            case EffectKind.Fabricate:
                if (source is { Removed: false })
                {
                    if (FabricatesTokens(player, source))
                    {
                        CreateCreatureBatch(player, amount, 1, stopOnFinish: true);
                    }
                    else
                    {
                        AddPowerCounters(player, source, amount);
                    }
                }
                break;
            case EffectKind.ColoredMana:
                player.Mana.Float(new Mana(ManaColor.White | ManaColor.Blue | ManaColor.Black | ManaColor.Red | ManaColor.Green, fixedAmount));
                break;
            case EffectKind.OpponentDrawTax:
                if (player.Driver is TableGame.Seat collector && casterPosition is int payer)
                {
                    collector.ResolveOpponentDrawTax(payer, fixedAmount);
                }
                break;
            case EffectKind.Treasure:
                player.MakeTokens(GoldfishTokenType.Treasure, fixedAmount, effect.TokensEnterTapped);
                break;
            case EffectKind.LifeGain:
                player.GainLife(amount);
                break;
            case EffectKind.LifeLoss:
                player.Driver.ChangeLife(-(double)amount, checkForLoss: true);
                break;
            case EffectKind.OpponentsDiscard:
                player.MakeOpponentsDiscard(amount);
                break;
            case EffectKind.OpponentLifeLoss:
            case EffectKind.TargetOpponentLifeLoss:
                player.Drain(effect, amount, casterPosition);
                break;
            case EffectKind.RevealLandOrDraw:
                player.RevealTop(allowFreeCast: false);
                break;
            case EffectKind.Discover:
                player.Discover(amount);
                break;
            case EffectKind.TeamPump:
                foreach (var permanent in player.Board)
                {
                    if (permanent.Creature && PumpApplies(effect, permanent, source))
                    {
                        if (effect.UntilEndOfTurn)
                        {
                            permanent.TemporaryPower += fixedAmount;
                            permanent.TemporaryToughness += effect.Toughness ?? fixedAmount;
                        }
                        else
                        {
                            AddPowerCounters(player, permanent, fixedAmount, resolve: false);
                            permanent.ToughnessAdjustment += (effect.Toughness ?? fixedAmount) - fixedAmount;
                        }
                    }
                }

                player.ResolveTriggers();
                break;
        }
    }

    /// <summary>Creates Bella's available token choice for the current game state.</summary>
    private static void ResolveBelladonnaToken(GoldfishPlayer player, GoldfishPlayer.Permanent source)
    {
        if (source.LastBelladonnaTurn != player.Driver.Turn)
        {
            source.LastBelladonnaTurn = player.Driver.Turn;
            source.BelladonnaResolutions = 0;
        }

        switch (++source.BelladonnaResolutions)
        {
            case 1:
                player.GainLife(1);
                break;
            case 2:
                player.Draw(1);
                break;
            case 3:
                foreach (var creature in player.Board)
                {
                    if (creature.Creature && !creature.Removed)
                    {
                        AddPowerCounters(player, creature, 1);
                    }
                }
                break;
        }
    }

    /// <summary>Adjusts power counters, credits their placer, and notifies the permanent's side of positive placements.</summary>
    internal static void AddPowerCounters(GoldfishPlayer player, GoldfishPlayer.Permanent creature, int amount,
        bool notify = true, bool resolve = true, GoldfishPlayer? counterPlacer = null)
    {
        amount = player.CounterAmount(creature.Card, amount);
        creature.PowerCounters += amount;
        creature.Power += amount;
        (counterPlacer ?? player).RecordCreatureCounterPlacement(creature, amount);
        if (notify && amount > 0)
        {
            player.NotifyPowerCountersAdded(creature, amount, resolve);
        }
    }

    /// <summary>Identifies triggers whose external readings require a modeled approximation.</summary>
    internal static bool RequiresApproximation(Trigger trigger) =>
        trigger is Trigger.TokenMade or Trigger.TokenSacrificed or Trigger.OpponentCastsSpell;

    /// <summary>Checks whether a modeled ability listens to the event being fired.</summary>
    internal static bool Matches(Trigger ability, Trigger trigger) =>
        ability == trigger || (ability == Trigger.EntersOrAttacks && trigger is Trigger.Resolution or Trigger.SelfAttack)
        || (ability == Trigger.EntersAndUpkeep && trigger == Trigger.TurnStart);

    /// <summary>Computes a creature's current power from base statistics, counters, and applicable modifiers.</summary>
    internal static int Power(GoldfishPlayer player, GoldfishPlayer.Permanent attacker) => Stat(player, attacker, toughness: false);

    /// <summary>Computes a creature's current toughness from base statistics, counters, and applicable modifiers.</summary>
    internal static int Toughness(GoldfishPlayer player, GoldfishPlayer.Permanent creature) => Stat(player, creature, toughness: true);

    /// <summary>Checks if the permanent has flying from its own profile or an active grant.</summary>
    internal static bool HasFlying(GoldfishPlayer player, GoldfishPlayer.Permanent creature) =>
        creature.Card.HasFlying || (creature.Artifact && player.Board.Any(source => source != creature
            && source.Card.Effects.Any(effect => effect.Kind == EffectKind.GrantArtifactFlying && source.IsActive(effect))));

    /// <summary>Reuses battlefield-wide modifiers when reading statistics for several permanents.</summary>
    internal sealed class BoardStats
    {
        private readonly GoldfishPlayer _player;
        private readonly List<GoldfishPlayer.Permanent> _teamPumps = [];
        private readonly List<GoldfishPlayer.Permanent> _artifactFlight = [];
        private readonly int _noncreatureTokens;

        /// <summary>Collects active battlefield modifiers in board order.</summary>
        internal BoardStats(GoldfishPlayer player)
        {
            _player = player;
            bool hasNoncreatureTokenPump = false;
            foreach (var source in player.Board)
            {
                bool pumpsStats = false;
                bool grantsArtifactFlying = false;
                foreach (Effect effect in source.Card.Effects)
                {
                    if (!source.Land && effect.Trigger == Trigger.Continuous
                        && effect.Kind is EffectKind.TeamPump or EffectKind.NoncreatureTokenPump
                        && source.IsActive(effect))
                    {
                        pumpsStats = true;
                        hasNoncreatureTokenPump |= effect.Kind == EffectKind.NoncreatureTokenPump;
                    }
                    else if (effect.Kind == EffectKind.GrantArtifactFlying && source.IsActive(effect))
                    {
                        grantsArtifactFlying = true;
                    }
                }

                if (pumpsStats)
                {
                    _teamPumps.Add(source);
                }

                if (grantsArtifactFlying)
                {
                    _artifactFlight.Add(source);
                }
            }

            _noncreatureTokens = hasNoncreatureTokenPump ? player.NoncreatureTokenCount() : 0;
        }

        /// <summary>Computes a creature's current power from base statistics, counters, and applicable modifiers.</summary>
        internal int Power(GoldfishPlayer.Permanent creature) => Stat(_player, creature, false, _teamPumps, _noncreatureTokens);

        /// <summary>Computes a creature's current toughness from base statistics, counters, and applicable modifiers.</summary>
        internal int Toughness(GoldfishPlayer.Permanent creature) => Stat(_player, creature, true, _teamPumps, _noncreatureTokens);

        /// <summary>Checks if the permanent has flying from its own profile or an active grant.</summary>
        internal bool HasFlying(GoldfishPlayer.Permanent creature) =>
            creature.Card.HasFlying || (creature.Artifact && _artifactFlight.Any(source => source != creature));
    }

    /// <summary>Calculates the selected combat statistic and applies relevant continuous pumps.</summary>
    private static int Stat(GoldfishPlayer player, GoldfishPlayer.Permanent attacker, bool toughness,
        IReadOnlyList<GoldfishPlayer.Permanent>? teamPumps = null, int? noncreatureTokens = null)
    {
        int startingToughness = attacker.BaseToughness ?? attacker.StartingPower;
        int startingPower = attacker.AnimatedBasePower ?? attacker.StartingPower;
        if (!toughness && player.HasSpockModels)
        {
            startingPower += player.SpockPower(attacker);
        }
        int power = toughness
            ? (attacker.AnimatedBasePower ?? startingToughness) + attacker.PowerCounters + attacker.ToughnessAdjustment + attacker.TemporaryToughness
            : startingPower + (attacker.Power - attacker.StartingPower) + attacker.TemporaryPower;
        if (attacker.Card.PowerFromLandNames && (!toughness || attacker.BaseToughness is null))
        {
            power += player.Policy.DistinctLandNames();
        }

        foreach (var permanent in teamPumps ?? player.Board)
        {
            if (permanent.Land)
            {
                continue;
            }

            foreach (Effect effect in permanent.Card.Effects)
            {
                if (effect.Trigger != Trigger.Continuous || !permanent.IsActive(effect))
                {
                    continue;
                }

                if (effect.Kind == EffectKind.TeamPump && PumpApplies(effect, attacker, permanent))
                {
                    power += toughness ? effect.Toughness ?? effect.Amount : effect.Amount;
                }
                else if (effect.Kind == EffectKind.NoncreatureTokenPump && permanent == attacker)
                {
                    power += noncreatureTokens ?? player.NoncreatureTokenCount();
                }
            }
        }

        return power;
    }

    /// <summary>Checks whether the permanent is among the targets of the modeled pump.</summary>
    private static bool PumpApplies(Effect effect, GoldfishPlayer.Permanent creature, GoldfishPlayer.Permanent? source) =>
        (!effect.ExcludesSource || creature != source)
        && (!effect.SpacecraftOnly || (creature.Creature && creature.Card.Types.HasFlag(CardType.Spacecraft)))
        && (effect.CreatureType is not { } creatureType
            || (creature.Creature && GoldfishWinota.IsCreatureType(creature.Card, creatureType)));
}
