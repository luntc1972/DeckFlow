using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>Plays supported spell, magecraft, loyalty and library decisions for the Ral package.</summary>
internal sealed partial class GoldfishPlayer
{
    private const string Stella = "Stella Lee, Wild Card";

    private int _delayedSpellCopies;
    private int _delayedCopyTurn = -1;
    private int _ralDiscountUntil;
    private Dictionary<Permanent, int>? _ralUsed;

    /// <summary>Describes the actual modeled choices. Other printed modes remain subject to line coverage.</summary>
    internal static string? RalModel(string name) => name switch
    {
        "Ral, Monsoon Mage // Ral, Leyline Prodigy" => "Transformed loyalty discount and targeted damage with conditional draw.",
        Stella => "Playable exile on the second spell for this turn and tap for copies.",
        "Vivi Ornitier" => "Produce blue or red mana once per own turn.",
        _ => null,
    };

    /// <summary>Applies the temporary transformed Ral discount before cost payment.</summary>
    internal int RalDiscount(GoldfishCard card) =>
        _ralDiscountUntil > Driver.OwnTurns && card.IsInstantOrSorcerySpell ? 1 : 0;

    /// <summary>Tracks delayed copies that expire at the end of this turn.</summary>
    private void ScheduleNextSpellCopy()
    {
        _delayedSpellCopies = _delayedCopyTurn == Driver.Turn ? _delayedSpellCopies + 1 : 1;
        _delayedCopyTurn = Driver.Turn;
    }

    /// <summary>Handles cast events only. Copies cannot count as new casts or consume other delayed copies.</summary>
    private void CastRal(int id, List<PendingLoyalty>? loyalty, Permanent? modeTarget, int sweepX,
        GraveyardTarget? reanimation, int? playerTarget, int priorCasts, TableRemoval.Target interaction, GoldfishCard? announced)
    {
        GoldfishCard card = announced ?? Card(id);
        TriggerCastEmblems();

        bool spell = card.IsInstantOrSorcerySpell;
        int copies = 0;
        if (spell)
        {
            copies = _delayedCopyTurn == Driver.Turn ? _delayedSpellCopies : 0;
            _delayedSpellCopies = 0;
        }

        foreach (var source in Board.ToArray())
        {
            if (Driver.Finished || source.Land || source.Removed)
            {
                continue;
            }

            if (loyalty is not null)
            {
                foreach (var pending in loyalty)
                {
                    if (pending.Source == source)
                    {
                        AddSourceCounters(source, pending.Action);
                    }
                }
            }

            // Legacy cast effects and standalone loyalty counters use battlefield order.
            // The stack schedules the same trigger through the normal noncreature-cast event.
            if (_models.HasCounterCastEvents && !card.IsCreature
                && Driver is not TableGame.Seat { Game.StackPilot: { UseCardModels: true } })
            {
                foreach (var effect in source.Card.Effects)
                {
                    if (effect.Kind == EffectKind.AddExistingCounter && source.IsActive(effect)
                        && ChooseCounterPermanent(source) is { } target)
                    {
                        int extra = AdditionalTriggers(source, spell);
                        for (int i = 0; i <= extra; i++)
                        {
                            AddExistingCounter(source, target);
                        }
                    }
                }
            }

            switch (source.Card.Name)
            {
                case Stella when SpellsCastThisTurn == 2:
                    ExilePlayableTop();
                    break;
                case Stella when spell && SpellsCastThisTurn >= 3 && Ready(source) && !source.Tapped:
                    Tap(source);
                    copies++;
                    break;
            }
        }

        if (!spell || Driver.Finished)
        {
            return;
        }

        TriggerMagecraft();
        int storm = _stormEmblems + (card.Storm is null ? 0 : 1);
        for (int i = 0; i < copies + storm && !Driver.Finished; i++)
        {
            // Each instance of storm triggers once. The other copy effects remain separate triggers.
            bool stormTrigger = i >= copies;
            int count = stormTrigger ? priorCasts : 1;
            if (Driver is TableGame.Seat { Game.StackPilot: { UseCardModels: true } stack })
            {
                if (!stack.CaptureNextSpellCopy(this, id, card, count))
                {
                    break;
                }
                continue;
            }

            int[]? targets = ChooseStormTargets(card, playerTarget, count, originalPending: true);
            for (int j = count - 1; j >= 0 && !Driver.Finished; j--)
            {
                TriggerMagecraft();
                if (interaction.IsModal || interaction.Removal.SubtypeSweep is not null)
                {
                    if (interaction.IsLegal)
                    {
                        interaction.Resolve();
                    }
                    continue;
                }
                ResolveModeledCopy(id, card, modeTarget, sweepX, reanimation, targets?[j] ?? playerTarget);
            }
        }
    }

    internal void ResolveModeledCopy(int id, GoldfishCard card, Permanent? modeTarget, int sweepX,
        GraveyardTarget? reanimation, int? playerTarget = null)
    {
        if (!LegalReanimationTarget(card, reanimation) || !LegalSpellTarget(card, modeTarget))
        {
            return;
        }
        ResolvePlayerHexproof(card);
        if (card.Storm is { ChooseNewTargets: true })
        {
            ResolvePlayerLifeChange(card, playerTarget);
            return;
        }
        if (card.Reanimation is { } rule && reanimation is not null)
        {
            ResolveReanimation(rule, null, reanimation, 1);
            return;
        }
        if (card.TableInteraction.SubtypeSweep is not null)
        {
            // Table copies resolve their announced choice with the other interactions.
            if (Driver is GoldfishGame)
            {
                Driver.ResolveSweep(card);
            }
            return;
        }
        if (card.VariableSearch is { } search)
        {
            ResolveVariableSearch(search, sweepX);
            return;
        }
        if (card.VariableSweep is not null)
        {
            ResolveVariableSweep(card, sweepX);
            return;
        }
        if (card.SpellMode is not null)
        {
            if (card.Search is not null)
            {
                Policy.Search.Resolve(card);
            }
            ResolveSpellMode(card, modeTarget);
            return;
        }
        GoldfishEffects.Apply(this, card, Trigger.Resolution, null);
        ResolveSpellRules(card);
    }

    /// <summary>Triggers magecraft for each cast or copy, accounting for the controller's trigger multipliers.</summary>
    internal void TriggerMagecraft()
    {
        if (_models.HasMagecraftRules)
        {
            QueueTrigger(Trigger.CastOrCopyInstantOrSorcery);
        }
        // A permanent on the battlefield can carry rules absent from this player's starting deck.
        foreach (var source in Board.ToArray())
        {
            if (Driver.Finished || source.Land || source.Removed || source.Card.Rules.Count == 0)
            {
                continue;
            }
            foreach (var rule in source.Card.Rules)
            {
                if (rule.When != GoldfishRuleEvent.CastOrCopyInstantOrSorcery || source.Charge < rule.MinimumCharge)
                {
                    continue;
                }
                var action = rule.Actions[0];
                int times = 1 + AdditionalTriggers(source, instantOrSorcery: true);
                for (int i = 0; i < times && !Driver.Finished; i++)
                {
                    if (Driver is TableGame.Seat { Game.StackPilot: { UseCardModels: true } pilot })
                    {
                        pilot.CaptureRule(this, source, action, this);
                    }
                    else if (action.Action == GoldfishOperation.DamageOpponent)
                    {
                        Driver.DrainOpponents(true, action.Count, null);
                    }
                    else
                    {
                        ResolveRuleAction(source, action, 1);
                    }
                }
            }
        }
        ResolveTriggers();
    }

    /// <summary>Moves a card under the library without counting a draw.</summary>
    private void BottomRalCard(int id)
    {
        Array.Copy(_library, 0, _library, 1, _remaining);
        _library[0] = id;
        _remaining++;
    }

    /// <summary>Chooses mana and one loyalty ability per permanent each own turn.</summary>
    private void ActivateRal()
    {
        if (!_inOwnTurn)
        {
            return;
        }

        foreach (var p in Board.ToArray())
        {
            if (Driver.Finished || p.Removed || p.Land)
            {
                continue;
            }

            if (p.Card.LoyaltyModes.Count > 0)
            {
                TryActivateLoyalty(p);
                continue;
            }
            if (_ralUsed?.GetValueOrDefault(p, -1) == Driver.Turn)
            {
                continue;
            }

            switch (p.Card.Name)
            {
                case "Vivi Ornitier":
                    int amount = GoldfishEffects.Power(this, p);
                    if (amount <= 0)
                    {
                        continue;
                    }
                    Mana.Float(new Mana(ManaColor.Blue | ManaColor.Red, amount));
                    break;
                case "Ral, Leyline Prodigy":
                    if (p.LoyaltyCounters >= 2 && Board.Exists(c => c != p && (c.Card.PermanentColors & ManaColor.Blue) != 0))
                    {
                        p.LoyaltyCounters -= 2;
                        Driver.DrainOpponents(true, 2, null);
                        Draw(1);
                    }
                    else
                    {
                        p.LoyaltyCounters++;
                        RecordCounterPlacement(p, 1);
                        _ralDiscountUntil = Driver.OwnTurns + 1;
                    }
                    break;
                default:
                    continue;
            }

            if (p.Card.IsPlaneswalker && (p.AnimatedByCounterEquipment
                ? GoldfishEffects.Toughness(this, p) <= 0 : p.LoyaltyCounters == 0))
            {
                Remove(p);
            }
            else
            {
                (_ralUsed ??= new())[p] = Driver.Turn;
            }
        }
    }
}
