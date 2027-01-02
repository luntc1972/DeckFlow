namespace DeckFlow.Core.Goldfish;

/// <summary>Executes profiled rules at the corresponding game events.</summary>
internal sealed partial class GoldfishPlayer
{
    // Each physical entry fires once. Snapshot the conditions before any action changes the board.
    private void TriggerEntryRules(Permanent source, int? snapshot = null)
    {
        int charge = source.Charge;
        int triggers = (snapshot ?? EntryTriggerCount(source)) + AdditionalTriggers(source);
        foreach (var rule in source.Card.Rules)
        {
            if (rule.When != GoldfishRuleEvent.Enters || charge < rule.MinimumCharge)
            {
                continue;
            }

            TriggerEntryRule(source, rule, triggers);
        }
    }

    private void TriggerEntryRule(Permanent source, GoldfishCardRule rule, int triggers)
    {
        for (int i = 0; i < triggers; i++)
        {
            if (Driver is TableGame.Seat { Game.StackPilot: { } pilot })
            {
                pilot.CaptureAbility(this, source, rule);
                continue;
            }
            foreach (var action in rule.Actions)
            {
                if (Driver.Finished)
                {
                    return;
                }

                if (action.Action == GoldfishOperation.GraveyardToTop)
                {
                    if (ChooseGraveyardTarget(action) is { } target)
                    {
                        ResolveGraveyardToTop(action, target);
                    }
                }
                else if (action.Choice != "decline")
                {
                    ResolveEntryAction(source, action);
                }
            }
        }
    }

    internal GraveyardTarget? ChooseGraveyardTarget(GoldfishRuleAction action) =>
        ChooseGraveyardTarget(action.Find!.Matches);

    // A card returning to the graveyard after a response is a new object, even when its slot is unchanged.
    internal bool ResolveGraveyardToTop(GoldfishRuleAction action, GraveyardTarget target)
    {
        int id = target.CardId;
        if (!IsCurrentGraveyardTarget(target) || !action.Find!.Matches(Card(id)))
        {
            return false;
        }
        if (action.Choice == "decline" || Policy.PassOnOptionalActions)
        {
            return true;
        }
        if (!TakeFromGraveyard(id))
        {
            return false;
        }
        PutOnTop(id);
        return true;
    }

    internal void ResolveEntryAction(Permanent source, GoldfishRuleAction action)
    {
        if (action.Effect is { } effect)
        {
            GoldfishEffects.ApplyEffect(this, effect, source);
            return;
        }

        switch (action.Action)
        {
            case GoldfishOperation.Mill:
                MillForPlay();
                break;
            case GoldfishOperation.CreateToken when action.Token is { } kind:
                MakeScalingToken(kind);
                break;
            case GoldfishOperation.Scry:
            case GoldfishOperation.Surveil:
                OrderLandCards(action.Count, surveil: action.Action == GoldfishOperation.Surveil);
                break;
            case GoldfishOperation.SearchLibrary:
                SearchForMatchingCard(action.Find!.Matches, putLand: action.To == "battlefieldTapped");
                break;
            case GoldfishOperation.LookAtTop:
                LookAtTop(action);
                break;
            default:
                throw new InvalidOperationException($"Unsupported entry action '{action.Action}'.");
        }
    }

    /// <summary>Apply the selected front-face instructions once per spell or copy, without recasting it.</summary>
    private void ResolveSpellRules(GoldfishCard spell)
    {
        if (spell.Rules.Count == 0 || !spell.IsInstantOrSorcerySpell)
        {
            return;
        }

        foreach (var rule in spell.Rules)
        {
            if (rule.When != GoldfishRuleEvent.SpellResolution)
            {
                continue;
            }

            foreach (var action in rule.Actions)
            {
                if (Driver.Finished)
                {
                    return;
                }
                switch (action.Action)
                {
                    case GoldfishOperation.LookAtTop:
                        LookAtTop(action);
                        break;
                    case GoldfishOperation.CopyNextSpell:
                        ScheduleNextSpellCopy();
                        break;
                    case GoldfishOperation.ExchangeHand:
                        ExchangeHands(action.Count, action.DamageToAcceptingOpponents);
                        break;
                    case GoldfishOperation.BottomAndDraw:
                        int replaced = 0;
                        foreach (int land in Hand.Where(i => Card(i).IsLand).Skip(1).ToArray())
                        {
                            Hand.Remove(land);
                            PutOnBottom(land);
                            replaced++;
                        }
                        Draw(replaced + 1);
                        break;
                    case GoldfishOperation.ProtectPermanents:
                        TableProtection.Grant(this);
                        break;
                    case GoldfishOperation.Proliferate:
                        Proliferate();
                        break;
                    default:
                        throw new InvalidOperationException($"Unsupported spell action '{action.Action}'.");
                }
            }
        }
    }

    internal bool WantsHandExchange(int handSize, int draw) => handSize < draw && _remaining >= draw;

    private void ExchangeHands(int count, int damage)
    {
        using var scope = _triggers?.DeferUntilRuleCompletes();
        if (Driver is TableGame.Seat seat)
        {
            seat.Game.ExchangeHands(seat, count, damage);
        }
        // Abstract rivals have no modeled hands to exchange and therefore decline.
        else if (WantsHandExchange(Hand.Count, count))
        {
            DiscardCards(Hand.Count);
            Draw(count);
        }
    }

    /// <summary>Move the first match into hand without drawing or searching.</summary>
    private void LookAtTop(GoldfishRuleAction action)
    {
        int limit = Math.Min(_remaining, action.Count);
        Span<int> bottom = stackalloc int[limit];
        int count = 0;
        bool found = false;
        for (int i = 0; i < limit; i++)
        {
            // The bottom placement takes precedence over exile if the library is short.
            if (action.ExileToPlay && i == 1 && limit >= 3)
            {
                ExilePlayableTop();
                continue;
            }
            int id = TopCard;
            RemoveTop();
            if (!found && (action.Find is null || action.Find.Matches(Card(id))))
            {
                PutIntoHand(id);
                found = true;
            }
            else
            {
                bottom[count++] = id;
            }
        }

        if (action.BottomInOrder)
        {
            // Index zero is the bottom. Draw the inspected cards in their original order.
            bottom[..count].Reverse();
        }
        else
        {
            _shuffle.Shuffle(bottom[..count]);
        }
        Array.Copy(_library, 0, _library, count, _remaining);
        bottom[..count].CopyTo(_library);
        _remaining += count;
    }

    internal void ResolveRuleAction(Permanent source, GoldfishRuleAction action, int times, GoldfishPlayer? caster = null)
    {
        if (action.Choice == "decline")
        {
            return;
        }

        int amount = action.Count * times;
        if (action.Effect is { } effect)
        {
            GoldfishEffects.ApplyEffect(this, times == 1 ? effect : effect with { Amount = amount }, source);
            return;
        }

        switch (action.Action)
        {
            case GoldfishOperation.AddSourceCounters:
                if (!source.Removed && Board.Contains(source))
                {
                    AddSourceCounters(source, action);
                }
                break;
            case GoldfishOperation.SacrificeToken when action.Resource is { } resource:
                TrySacrificeTokens(resource, amount);
                break;
            case GoldfishOperation.CreateToken when action.Resource is { } token:
                MakeTokens(token, amount);
                break;
            case GoldfishOperation.DrainCaster when caster?.Driver is TableGame.Seat seat:
                Driver.DrainOpponents(true, amount, seat.Position);
                GainLife(amount);
                break;
            case GoldfishOperation.Recruit:
                Recruit();
                break;
            default:
                throw new InvalidOperationException($"Unsupported rule action '{action.Action}'.");
        }
    }

    private readonly record struct PendingLoyalty(Permanent Source, GoldfishRuleAction Action);

    private List<PendingLoyalty>? TriggerCastRules(GoldfishCard spell, bool opponent)
    {
        List<PendingLoyalty>? loyalty = null;
        // Capture sources and charge eligibility before effects can change the board.
        List<(Permanent Source, GoldfishCardRule Rule)>? triggers = null;
        foreach (var source in Board)
        {
            if (source.Removed || source.Land || source.Card.Rules.Count == 0)
            {
                continue;
            }

            foreach (var rule in source.Card.Rules)
            {
                if (rule.When == GoldfishRuleEvent.CastSpell && source.Charge >= rule.MinimumCharge
                    && (rule.Controller == "any" || rule.Controller == (opponent ? "opponent" : "you"))
                    && rule.Spell!.Matches(spell))
                {
                    int count = 1 + AdditionalTriggers(source, !opponent && spell.IsInstantOrSorcerySpell);
                    for (int i = 0; i < count; i++)
                    {
                        if (Driver is TableGame.Seat { Game.StackPilot: { UseCardModels: true } stack })
                        {
                            stack.CaptureAbility(this, source, rule);
                            continue;
                        }

                        // Standalone loyalty triggers share battlefield order with native counter effects.
                        // Keep multi-action rules intact so an independent draw can survive source removal.
                        if (!opponent && _models.HasCopyOrLoyaltyEvents && rule.Actions is [{ Counter: GoldfishSourceCounter.Loyalty } action])
                        {
                            (loyalty ??= []).Add(new(source, action));
                        }
                        else
                        {
                            (triggers ??= []).Add((source, rule));
                        }
                    }
                }
            }
        }

        if (triggers is not null)
        {
            // Grow sources before choosing the strongest creature.
            ResolveCastTriggers(triggers, growSources: true);
            ResolveCastTriggers(triggers, growSources: false);
        }
        return loyalty;
    }

    private void ResolveCastTriggers(List<(Permanent Source, GoldfishCardRule Rule)> triggers, bool growSources)
    {
        foreach (var (source, rule) in triggers)
        {
            if (rule.GrowsSource != growSources)
            {
                continue;
            }

            ResolveCastRule(source, rule);
        }
    }

    internal void ResolveCastRule(Permanent source, GoldfishCardRule rule)
    {
        foreach (var action in rule.Actions)
        {
            if (Driver.Finished)
            {
                return;
            }

            switch (action.Action)
            {
                case GoldfishOperation.AddSourceCounters:
                    if (!source.Removed)
                    {
                        AddSourceCounters(source, action);
                    }
                    break;
                case GoldfishOperation.AddPowerCounters:
                    if (Board.Where(p => p.Creature && !p.Removed).MaxBy(p => p.Power) is { } target)
                    {
                        GoldfishEffects.AddPowerCounters(this, target, action.Count);
                    }
                    break;
                default:
                    ResolveRuleAction(source, action, 1);
                    break;
            }
        }
    }

    private void AddSourceCounters(Permanent source, GoldfishRuleAction action)
    {
        switch (action.Counter)
        {
            case GoldfishSourceCounter.Power:
                GoldfishEffects.AddPowerCounters(this, source, action.Count);
                break;
            case GoldfishSourceCounter.Charge:
                AddCharge(source, action.Count);
                break;
            case GoldfishSourceCounter.Loyalty:
                source.LoyaltyCounters += action.Count;
                RecordCounterPlacement(source, action.Count);
                break;
            default:
                throw new InvalidOperationException("Missing source counter type.");
        }
    }

    internal int ArtifactPowerBonus(Permanent source)
    {
        int perArtifact = 0;
        foreach (var rule in source.Card.Rules)
        {
            if (rule.When == GoldfishRuleEvent.Continuous && source.Charge >= rule.MinimumCharge)
            {
                foreach (var action in rule.Actions)
                {
                    if (action.Action == GoldfishOperation.AddPowerPerArtifact)
                    {
                        perArtifact += action.Count;
                    }
                }
            }
        }

        return perArtifact == 0 ? 0 : perArtifact * ArtifactCount;
    }

    internal bool GrantsIndestructible(Permanent target)
    {
        if (!_models.HasContinuousRules)
        {
            return false;
        }

        foreach (var source in Board)
        {
            if (source.Removed || source.Card.Rules.Count == 0)
            {
                continue;
            }

            foreach (var rule in source.Card.Rules)
            {
                if (rule.When != GoldfishRuleEvent.Continuous || source.Charge < rule.MinimumCharge)
                {
                    continue;
                }

                foreach (var action in rule.Actions)
                {
                    if (action.Action == GoldfishOperation.GrantIndestructible && action.Recipient!.Matches(target, source))
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    /// <summary>Finds a matching card and shuffles the remainder, even on a failed search.</summary>
    internal void SearchForMatchingCard(Func<GoldfishCard, bool> matches, bool putLand = false)
    {
        var search = CaptureLibrarySearch();
        int selected = -1;
        for (int i = _remaining - 1; i >= 0; i--)
        {
            if (matches(Card(_library[i])) && (selected < 0 || Policy.Compare(_library[i], _library[selected]) < 0))
            {
                selected = i;
            }
        }

        if (selected >= 0)
        {
            int id = _library[selected];
            SetAside(selected);
            if (putLand)
            {
                EnterLand(id, forceTapped: true);
            }
            else
            {
                PutIntoHand(id);
            }
        }

        Shuffle();
        search?.Resolve();
    }

    /// <summary>Handles opponent cast rules before the spell can change the board or produce mana.</summary>
    private void ApplyOpponentCastRules(TableGame.Seat caster, GoldfishCard card, GoldfishCard.Cost? pending, ReadOnlySpan<int> unavailable)
    {
        GoldfishPlayer rival = caster.Player;
        TriggerOpponentCastRules(rival, "any", pending, unavailable);
        if (card.IsCreature || Driver.Finished)
        {
            return;
        }
        TriggerOpponentCastRules(rival, "noncreature", pending, unavailable);
        if (rival.NoncreatureSpellsCastThisTurn == 1)
        {
            TriggerOpponentCastRules(rival, "firstNoncreatureEachTurn", pending, unavailable);
        }
    }

    private void Recruit()
    {
        Draw(1);
        if (Hand.Count == 0)
        {
            return;
        }

        int discarded = Policy.Discard();
        RecordGraveyardCard(discarded);
        Driver.CardsDiscarded(this, 1);
        ResolveTriggers();
        if (!Card(discarded).IsLand)
        {
            GoldfishEffects.CreateToken(this, 1, colors: GoldfishCard.ManaColor.White, subtypes: ["Human", "Soldier"]);
        }
    }
}
