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
        ManaColor colors = ManaColor.None, bool inBatch = false, bool prowess = false)
    {
        var additions = inBatch ? default : player.CreatureBatchAdditions();
        GoldfishPlayer.Permanent token = AddCreatureToken(player, power, evasive, attacking, subtypes, toughness, colors, prowess);
        if (!inBatch)
        {
            player.CreatureTokenEntered(token, additions);
        }

        return token;
    }

    /// <summary>Places a creature token on the battlefield with its initial characteristics.</summary>
    private static GoldfishPlayer.Permanent AddCreatureToken(GoldfishPlayer player, int power, bool evasive,
        bool attacking, IReadOnlyList<string>? subtypes, int? toughness, ManaColor colors, bool prowess = false)
    {
        GoldfishCard card = evasive ? EvasiveToken : Token;
        if (prowess)
        {
            card = card with { Effects = [new Effect(EffectKind.Prowess, Trigger.NoncreatureCast, 1)] };
        }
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

    /// <summary>Places a batch of creature tokens and announces their entry together when required.</summary>
    private static void CreateCreatureBatch(GoldfishPlayer player, int count, int power, bool evasive = false,
        IReadOnlyList<string>? subtypes = null, int? toughness = null, ManaColor colors = ManaColor.None,
        bool stopOnFinish = false)
    {
        if (count <= 0 || (stopOnFinish && player.Driver.Finished))
        {
            return;
        }

        var additions = player.CreatureBatchAdditions();
        if (additions.Empty && !player.HasTokenBatchEvents && (count == 1 || !player.BatchForDrawPayments))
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

        player.CreatureTokensEntered(batch, additions);
    }

    /// <summary>Applies the active effects on the requested card that match the event.</summary>
    internal static void Apply(GoldfishPlayer player, GoldfishCard card, Trigger trigger, GoldfishPlayer.Permanent? source,
        int damage = 0, bool free = false, int? defendingSeat = null, int entryCount = 1)
    {
        bool poisonedOpponents = false;
        for (int index = 0; index < card.Effects.Count; index++)
        {
            var effect = card.Effects[index];
            if (!Matches(effect.Trigger, trigger) || player.Driver.Finished
                || (effect.Kind == EffectKind.Offspring && source?.OffspringPaid != true)
                || (source?.Charge ?? 0) < effect.MinimumCharge || (free && effect.AmountFromX))
            {
                continue;
            }

            int? defender = effect.Kind is EffectKind.Annihilator or EffectKind.DamageOtherOpponents ? defendingSeat : null;
            bool entry = trigger == Trigger.Resolution && source is not null && card.IsEntryTrigger(index);
            // EntersOrAttacks matches this event too. Its reveal must wait for every attacker to be declared.
            bool attack = trigger == Trigger.SelfAttack;
            int count = entry ? entryCount : 1;
            for (int i = 0; i < count && !player.Driver.Finished; i++)
            {
                if ((entry || attack) && source is not null && player.SoloTriggers is { } solo)
                {
                    if (!solo.BeginEvent())
                    {
                        break;
                    }
                    solo.Enqueue(player, source, index, null, damage, defender);
                    continue;
                }
                if ((entry || defender is not null || attack) && source is not null
                    && player.Driver is TableGame.Seat { Game.StackPilot: { UseCardModels: true } pilot })
                {
                    pilot.CaptureEffect(player, source, index, null, damage, defender);
                    continue;
                }
                using var pending = trigger == Trigger.Resolution && index + 1 < card.Effects.Count
                    ? player.ReserveResolution(card, index + 1) : default;
                ApplyEffect(player, effect, source, damage, casterPosition: defender, deferPoisonOutcome: true);
                poisonedOpponents |= effect.Kind == EffectKind.PoisonEachOpponent;
            }
        }

        if (poisonedOpponents)
        {
            player.Driver.ResolvePoisonOutcome();
        }
    }

    /// <summary>Resolves one modeled effect using the source and details of the triggering event.</summary>
    internal static void ApplyEffect(GoldfishPlayer player, Effect effect, GoldfishPlayer.Permanent? source, int eventAmount = 0,
        int? casterPosition = null, GoldfishPlayer.Permanent? eventTarget = null, bool deferPoisonOutcome = false)
    {
        if (!player.HasDescend(effect.MinimumGraveyardPermanents)
            || effect.EndStepDamage?.MeetsCondition(player) == false
            || (effect.MinimumArtifacts > 0 && player.ArtifactCount < effect.MinimumArtifacts))
        {
            return;
        }

        int fixedAmount = effect.Amount;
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
            case EffectKind.PerOpponentRewards:
                player.ResolveEndStepRewards(effect.EndStepRewards!);
                break;
            case EffectKind.ReturnAsEnchantment:
                if (source is not null)
                {
                    player.ReturnAsEnchantment(source, eventAmount);
                }
                break;
            case EffectKind.LoseLifeAndCreateTreasure:
                player.Driver.ChangeLife(-effect.TriggerLifeLoss, checkForLoss: true);
                player.MakeTokens(GoldfishTokenType.Treasure, amount);
                break;
            case EffectKind.ShuffleGraveyard:
                player.ShuffleGraveyard();
                break;
            case EffectKind.Annihilator:
                player.ResolveAnnihilator(amount, casterPosition);
                break;
            case EffectKind.AnimateArtifacts:
                List<GoldfishPlayer.Permanent>? detached = null;
                foreach (var artifact in player.Board)
                {
                    if (artifact.Artifact && !artifact.Creature)
                    {
                        if (artifact.EquippedCreature is { AnimatedByCounterEquipment: true } host)
                        {
                            (detached ??= []).Add(host);
                        }
                        artifact.AnimatedBasePower = fixedAmount;
                    }
                }
                // Apply animation to every artifact before checking any former wearers.
                if (detached is not null)
                {
                    foreach (var host in detached)
                    {
                        player.CheckDetachedWearer(host);
                    }
                }
                break;
            case EffectKind.RevealLands:
                player.RevealLands(amount, effect.LandsEnterTapped);
                break;
            case EffectKind.ExilePermanents:
                player.ExilePermanents(amount);
                break;
            case EffectKind.SearchToHand:
                player.SearchForMatchingCard(effect.PrintedActivation!.Find!.Matches);
                break;
            case EffectKind.ShuffleExile:
                player.Shuffle();
                player.ExilePlayableTop(playFree: true);
                break;
            case EffectKind.PlayExiledTop:
                player.ExilePlayableTop(throughNextOwnTurn: effect.ThroughNextOwnTurn);
                break;
            case EffectKind.CommanderCounter:
                var commander = player.Board.Find(permanent => permanent.Id == eventAmount);
                if (commander is not null)
                {
                    AddPowerCounters(player, commander, amount);
                }
                break;
            case EffectKind.DrawCounters:
            case EffectKind.ExtraDrawCounters:
            case EffectKind.MoveCounters:
                if (source is not null && eventTarget is not null && player.LegalCounterRecipient(source, eventTarget, effect))
                {
                    player.ResolveCounterGrant(source, eventTarget, effect);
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
            case EffectKind.ProtectUntilUntap:
                if (player.Driver is TableGame.Seat owner)
                {
                    owner.Game.ProtectUntilUntap(owner);
                }
                break;
            case EffectKind.ReturnAttackers:
                if (player.Driver is TableGame.Seat defender)
                {
                    defender.Game.ReturnAttackers();
                }
                break;
            case EffectKind.ExchangeHand:
                player.ExchangeHand();
                break;
            case EffectKind.DestroyPermanents when effect.TappedCreaturesOnly:
                player.DestroyTappedCreatures();
                break;
            case EffectKind.DestroyPermanents:
            case EffectKind.DamagePermanent:
                if (eventTarget is null && player.Driver is not TableGame.Seat { Game.StackPilot: { UseCardModels: true } })
                {
                    eventTarget = player.ChoosePermanentTarget(effect);
                }
                if (eventTarget is not null && player.LegalPermanentTarget(effect, eventTarget) is { } victim)
                {
                    if (effect.Kind == EffectKind.DamagePermanent && source is not null)
                    {
                        TableCombat.DamagePermanent(player, source, victim.Controller!.Player, eventTarget, effect.Amount);
                    }
                    else if (effect.Kind == EffectKind.DestroyPermanents)
                    {
                        victim.Resolve();
                    }
                }
                break;
            case EffectKind.DamageOtherOpponents:
                if (casterPosition is int damagedSeat && source is not null)
                {
                    player.DamageOtherOpponents(source, eventAmount, damagedSeat);
                }
                break;
            case EffectKind.PhaseOutWithAlly:
                if (source is null)
                {
                    break;
                }
                if (player.Driver is not TableGame.Seat { Game.StackPilot: { UseCardModels: true } })
                {
                    eventTarget ??= player.ChoosePhaseAlly(source, effect);
                }
                if (eventTarget is not null && !player.CanPhaseAlly(source, eventTarget))
                {
                    break;
                }
                player.PhaseOut(source);
                if (eventTarget is not null)
                {
                    player.PhaseOut(eventTarget);
                }
                break;
            case EffectKind.GrantEvasion:
                if (source is null || (eventTarget is not null && !player.CanTargetForEvasion(source, eventTarget)))
                {
                    break;
                }

                if (!source.Removed && player.Board.Contains(source))
                {
                    source.TemporaryUnblockable = true;
                }

                if (eventTarget is not null)
                {
                    eventTarget.TemporaryUnblockable = true;
                }
                break;
            case EffectKind.ResolutionSequence:
                if (source is not null && effect.Rewards is { } ordered)
                {
                    int ordinal = source.NextResolution(effect, player.Driver.Turn);
                    if (ordinal < ordered.Length)
                    {
                        ResolveReward(player, ordered[ordinal]);
                    }
                }
                break;
            case EffectKind.Harness:
                if (source is { Removed: false } && player.Board.Contains(source))
                {
                    source.Harnessed = true;
                }
                break;
            case EffectKind.BlinkOtherPermanent:
                if (source is not null && eventTarget is not null)
                {
                    player.BlinkOtherPermanent(source, eventTarget);
                }
                break;
            case EffectKind.Offspring:
                if (source is { OffspringPaid: true })
                {
                    player.CreateOffspring(source);
                }
                break;
            case EffectKind.ChooseLifeModes:
                player.ResolveLifeModes(effect, eventAmount);
                break;
            case EffectKind.PayForDrain:
                if (player.Mana.Pay(effect.TriggerPayment!, reserve: player.Policy.TableReserve())
                    && player.Driver.DrainOpponents(false, amount, null) is int lost && lost > 0)
                {
                    player.GainLife(lost);
                }
                break;
            case EffectKind.ChooseResource:
                player.MakeTokens(player.ChooseResource(effect.Choices!), amount);
                break;
            case EffectKind.MillOpponents:
                player.Driver.MillOpponents(eventAmount);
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
            case EffectKind.InvestigateFromCounters:
                player.Investigate(eventAmount);
                if (source is not null && eventAmount > 0)
                {
                    player.CheckMandatoryInvestigation(source);
                }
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
            case EffectKind.CoinTransform:
                if (source is not null && effect.CoinFlip is { } flip)
                {
                    player.ResolveCoinTransform(source, flip);
                }
                break;
            case EffectKind.PoisonEachOpponent:
                player.Driver.PoisonOpponents(amount);
                if (!deferPoisonOutcome)
                {
                    player.Driver.ResolvePoisonOutcome();
                }
                break;
            case EffectKind.RemoveTimeCounter:
                if (source is not null)
                {
                    player.RemoveTimeCounter(source);
                }
                break;
            case EffectKind.SacrificeSource:
                if (source is { Removed: false } && player.Board.Contains(source))
                {
                    player.Remove(source);
                }
                break;
            case EffectKind.AddExistingCounter:
                if (source is not null && eventTarget is not null)
                {
                    player.AddExistingCounter(source, eventTarget);
                }
                break;
            case EffectKind.Proliferate:
                player.Proliferate();
                break;
            case EffectKind.Explore:
                if (source is not null)
                {
                    player.Explore(source);
                }
                break;
            case EffectKind.RevealTop:
                player.RevealTop();
                break;
            case EffectKind.SurveilThenDraw:
                player.SurveilThenDraw(amount, effect.DrawLifeLoss);
                break;
            case EffectKind.DrawWithGainedLife:
                if (player.CanPayForLifeDraw(amount, amount))
                {
                    player.Driver.ChangeLife(-amount, checkForLoss: true);
                    player.Draw(amount);
                }
                break;
            case EffectKind.ReorderLibrary:
                if (source is not null)
                {
                    player.ReorderLibrary(source, effect.Amount);
                }
                break;
            case EffectKind.DrawThenTop:
                if (source is not null)
                {
                    player.DrawThenTop(source);
                }
                break;
            case EffectKind.DrawThenPayOrTop:
                player.DrawThenPayOrTop(effect);
                break;
            case EffectKind.Draw:
            case EffectKind.SacrificeFoodForDraw:
                if ((effect.MinimumLifeGained == 0 || player.LifeGainedThisTurn >= effect.MinimumLifeGained)
                    && (!effect.OptionalDraw || (effect.DrawLifeLoss > 0
                        ? player.CanPayForLifeDraw(amount, effect.DrawLifeLoss) : player.CanDrawOptionally(amount))))
                {
                    player.Draw(amount, lifeLoss: effect.DrawLifeLoss, winIfEmpty: effect.WinIfLibraryEmpty);
                    if (!player.Driver.Finished && effect.DiscardUnlessDifferentLandNames > 0
                        && player.Policy.DistinctLandNames() < effect.DiscardUnlessDifferentLandNames)
                    {
                        player.DiscardCards(1);
                    }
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
            case EffectKind.CounterTransform:
                if (source is not null && !source.Removed && player.Board.Contains(source))
                {
                    AddPowerCounters(player, source, amount, resolve: false);
                    // Another pending instance may already have transformed this same object.
                    if (source.PowerCounters >= effect.TransformAt && source.Card.CounterTransformFace is { } reverse)
                    {
                        source.SetFace(reverse, permanent: true);
                    }
                    player.ResolveTriggers();
                }
                break;
            case EffectKind.DamageByGraveyard:
                if (source is not null)
                {
                    int damage = player.Graveyard.Count(id => !player.Card(id).IsCreature && !player.Card(id).IsLand);
                    if (damage > 0)
                    {
                        if (player.Driver is TableGame.Seat controller)
                        {
                            TableCombat.DamageOtherOpponents(controller, source, damage, defender: null);
                        }
                        else
                        {
                            player.Driver.DrainOpponents(false, damage, null);
                        }
                    }
                }
                break;
            case EffectKind.SourceCounter when effect.CounterManaColor != ManaColor.None:
                if (source is not null)
                {
                    if (!source.Removed && player.Board.Contains(source))
                    {
                        AddPowerCounters(player, source, amount, resolve: false);
                    }
                    // A departed source keeps the counters it had when last on the battlefield.
                    player.Mana.Float(new Mana(effect.CounterManaColor, (int)Math.Min(int.MaxValue, source.CounterCount)));
                }
                break;
            case EffectKind.SourceCounter:
                if (source is { Removed: false })
                {
                    AddPowerCounters(player, source, amount, resolve: effect.DamageEachOpponent == 0);
                }
                if (effect.DamageEachOpponent > 0)
                {
                    player.Drain(effect, effect.DamageEachOpponent, null);
                }
                break;
            case EffectKind.ForeshadowCounter:
                if (source is { Removed: false })
                {
                    source.ForeshadowCounters += player.CounterAmount(source.Card, amount);
                    player.RecordCounterPlacement(source, amount);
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
            case EffectKind.PaidArtifactCreature:
                if (effect.GrantedToken is { } cardToken && effect.PrintedMana is { } payment
                    && player.Mana.Pay(payment, reserve: player.Policy.TableReserve()))
                {
                    var additions = player.CreatureBatchAdditions();
                    var created = new GoldfishPlayer.Permanent(cardToken, -1, player.Driver.Turn, false, false,
                        cardToken.Power, player.Driver.OwnTurns);
                    player.Board.Add(created);
                    player.CreatureTokenEntered(created, additions);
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
                    bool tokens = player.Board.Any(permanent => permanent.Creature && permanent != source)
                        || player.Board.Any(permanent => !permanent.Land && permanent.Card.Effects.Any(payoff =>
                            payoff.MinimumCharge <= permanent.Charge
                            && payoff.Trigger is Trigger.CreatureEnters or Trigger.OtherCreatureEnters));
                    if (tokens)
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
            case EffectKind.HistoricFromTop:
                player.MakeTokens(effect.TokenType!.Value, fixedAmount);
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
            case EffectKind.DamageAnyTarget:
                if (casterPosition is int damageTarget)
                {
                    player.Driver.DealDamageAndGainLife(damageTarget, amount, effect.DrainLifeGain);
                    player.ResolveTriggers();
                }
                break;
            case EffectKind.OpponentLifeLoss when effect.EndStepDamage is not null
                && player.Driver is TableGame.Seat seat && source is not null:
                TableCombat.DamageOtherOpponents(seat, source, amount, defender: null);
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

    internal static void ResolveReward(GoldfishPlayer player, GoldfishReward reward)
    {
        switch (reward.Kind)
        {
            case GoldfishRewardKind.GainLife:
                player.GainLife(reward.Count);
                break;
            case GoldfishRewardKind.Draw:
                player.Draw(reward.Count);
                break;
            case GoldfishRewardKind.CreateToken:
                player.MakeTokens(reward.Token!.Value, reward.Count);
                break;
            case GoldfishRewardKind.TeamCounters:
                foreach (var creature in player.Board.Where(p => p.Creature && !p.Removed).ToArray())
                {
                    AddPowerCounters(player, creature, reward.Count, resolve: false);
                }
                player.ResolveTriggers();
                break;
        }
    }

    /// <summary>Adjusts power counters and notifies listeners when positive counters are placed.</summary>
    internal static void AddPowerCounters(GoldfishPlayer player, GoldfishPlayer.Permanent creature, int amount, bool notify = true,
        bool resolve = true, GoldfishPlayer? counterPlacer = null)
    {
        amount = player.CounterAmount(creature.Card, amount);
        (counterPlacer ?? player).RecordCounterPlacement(creature, amount);
        creature.PowerCounters += amount;
        creature.Power += amount;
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
        private readonly IReadOnlyList<GoldfishPlayer.Permanent> _teamPumps;
        private readonly GoldfishPlayer.Permanent? _firstFlightSource;
        private readonly bool _multipleFlightSources;
        private readonly int _noncreatureTokens;

        internal BoardStats(GoldfishPlayer player)
        {
            _player = player;
            List<GoldfishPlayer.Permanent>? pumps = null;
            foreach (var source in player.Board)
            {
                bool pumpsTeam = false;
                var effects = source.Card.Effects;
                for (int i = 0; i < effects.Count; i++)
                {
                    var effect = effects[i];
                    if (!source.Land && !pumpsTeam && effect.Trigger == Trigger.Continuous
                        && effect.Kind is EffectKind.TeamPump or EffectKind.NoncreatureTokenPump && source.IsActive(effect))
                    {
                        pumpsTeam = true;
                    }
                    if (effect.Kind == EffectKind.GrantArtifactFlying && source.IsActive(effect))
                    {
                        // A grant excludes its source. Two distinct sources therefore cover every artifact.
                        _firstFlightSource ??= source;
                        _multipleFlightSources |= _firstFlightSource != source;
                    }
                }
                if (pumpsTeam)
                {
                    (pumps ??= []).Add(source);
                }
            }
            // Capture source membership now. Stat still evaluates the active effects at each read.
            _teamPumps = pumps is null ? Array.Empty<GoldfishPlayer.Permanent>() : pumps;
            _noncreatureTokens = player.NoncreatureTokenCount();
        }

        /// <summary>Computes a creature's current power from base statistics, counters, and applicable modifiers.</summary>
        internal int Power(GoldfishPlayer.Permanent creature) => Stat(_player, creature, false, _teamPumps, _noncreatureTokens);

        /// <summary>Computes a creature's current toughness from base statistics, counters, and applicable modifiers.</summary>
        internal int Toughness(GoldfishPlayer.Permanent creature) => Stat(_player, creature, true, _teamPumps, _noncreatureTokens);

        /// <summary>Checks if the permanent has flying from its own profile or an active grant.</summary>
        internal bool HasFlying(GoldfishPlayer.Permanent creature) =>
            creature.Card.HasFlying || (creature.Artifact
                && (_multipleFlightSources || (_firstFlightSource is not null && _firstFlightSource != creature)));
    }

    /// <summary>Calculates the selected combat statistic and applies relevant continuous pumps.</summary>
    private static int Stat(GoldfishPlayer player, GoldfishPlayer.Permanent attacker, bool toughness,
        IReadOnlyList<GoldfishPlayer.Permanent>? teamPumps = null, int? noncreatureTokens = null)
    {
        int startingToughness = attacker.BaseToughness ?? attacker.StartingPower;
        int startingPower = attacker.AnimatedBasePower ?? attacker.StartingPower;
        if (!toughness && attacker.Creature && attacker.Card.Rules.Count != 0)
        {
            startingPower += player.ArtifactPowerBonus(attacker);
        }
        int power = toughness
            ? (attacker.AnimatedBasePower ?? startingToughness) + attacker.PowerCounters + attacker.ToughnessAdjustment + attacker.TemporaryToughness
            : startingPower + (attacker.Power - attacker.StartingPower) + attacker.TemporaryPower;
        if (attacker.Card.PowerFromLandNames && (!toughness || attacker.BaseToughness is null))
        {
            power += player.Policy.DistinctLandNames();
        }

        var sources = teamPumps ?? player.Board;
        for (int i = 0; i < sources.Count; i++)
        {
            var permanent = sources[i];
            if (permanent.Land)
            {
                continue;
            }

            var effects = permanent.Card.Effects;
            for (int j = 0; j < effects.Count; j++)
            {
                var effect = effects[j];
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
                    power += effect.Amount * (noncreatureTokens ?? player.NoncreatureTokenCount());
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
            || (creature.Creature && creature.Card.IsCreatureType(creatureType)));
}
