using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishPlayer
{
    private DrawCosts _resolvingCosts;

    // The first entry's payment decision must see any mandatory draw from the same batch.
    internal bool BatchForDrawPayments => _models.HasLifeDrawPayments && _hasAnyTokenEvents;

    /// <summary>Counts direct obligations only. Never credit a future gain to an optional payment.</summary>
    internal struct DrawCosts
    {
        private Dictionary<(Permanent, Effect), int>? _ordinals;
        internal long Cards;
        internal long Life;

        internal void Add(Effect effect)
        {
            if (effect.OptionalDraw)
            {
                return;
            }
            switch (effect.Kind)
            {
                case EffectKind.Draw:
                case EffectKind.SacrificeFoodForDraw:
                    Cards += effect.Amount;
                    // Attached life loss is paid once for the batch, not per card.
                    Life += effect.DrawLifeLoss;
                    break;
                case EffectKind.DrawAndCheckLibrary:
                    Cards += effect.Amount;
                    Life += effect.TriggerLifeLoss;
                    break;
                case EffectKind.LifeLoss:
                    Life += effect.Approximation?.MaximumLifeLoss ?? effect.Amount;
                    break;
                case EffectKind.LoseLifeAndCreateTreasure:
                    Life += effect.TriggerLifeLoss;
                    break;
            }
        }

        internal void AddResolution(GoldfishCard card, int first = 0)
        {
            for (int i = first; i < card.Effects.Count; i++)
            {
                var effect = card.Effects[i];
                if (effect.Trigger == Trigger.Resolution && effect.MinimumCharge == 0)
                {
                    Add(effect);
                }
            }
        }

        internal void AddPending(GoldfishPlayer payer, GoldfishPlayer controller, Effect effect, int? actor, Permanent? source)
        {
            if (controller == payer)
            {
                Add(effect);
                if (source is not null && effect is { Kind: EffectKind.ResolutionSequence, Rewards: { } rewards })
                {
                    // Pending rewards have not advanced the permanent's per-turn count yet.
                    _ordinals ??= [];
                    var key = (source, effect);
                    if (!_ordinals.TryGetValue(key, out int index))
                    {
                        index = source.ResolutionCount(effect, payer.Driver.Turn);
                    }
                    if (index < rewards.Length)
                    {
                        _ordinals[key] = index + 1;
                        if (rewards[index].Kind == GoldfishRewardKind.Draw)
                        {
                            Cards += rewards[index].Count;
                        }
                    }
                }
            }
            else if (payer.Driver is TableGame.Seat seat && actor == seat.Position
                && effect.Trigger is Trigger.OpponentDrawsCard or Trigger.OpponentCastsSpell)
            {
                Life += RivalLoss(effect);
            }
        }
    }

    // Inline cast triggers can finish before the spell resolves. The stack already tracks that spell.
    internal readonly struct DrawReservation(GoldfishPlayer owner, DrawCosts previous) : IDisposable
    {
        public void Dispose()
        {
            if (owner is not null)
            {
                owner._resolvingCosts = previous;
            }
        }
    }

    internal DrawReservation ReserveResolution(GoldfishCard card, int first = 0)
    {
        if (!_models.HasLifeDrawPayments || Driver is TableGame.Seat { Game.StackPilot.UseCardModels: true })
        {
            return default;
        }

        var reservation = new DrawReservation(this, _resolvingCosts);
        _resolvingCosts.AddResolution(card, first);
        return reservation;
    }

    internal bool CanPayForLifeDraw(int cards, int fee, int prospectiveGain = 0, int milling = 0)
    {
        double life = Driver.Life + prospectiveGain;
        // Paying for a replacement at the hand limit forces another discard. With a
        // graveyard shuffle this optional cycle can continue across many cleanups.
        if ((_discardingToHandSize && Hand.Count >= PodRules.HandSize)
            || cards <= 0 || life <= fee || !CanDrawOptionally(cards)
            || Driver is TableGame.Seat { ProtectedUntilUntap: true })
        {
            return false;
        }

        return TryForecastDrawCosts(cards, out var pending)
            && pending.Cards <= Library.Length - milling && life > pending.Life + fee;
    }

    private bool TryForecastDrawCosts(int cards, out DrawCosts pending)
    {
        pending = _resolvingCosts;
        _triggers?.ReserveDrawCosts(this, ref pending);
        pending.Cards += (long)cards + _reservedDraws;

        DrawCosts each = default, second = default;
        AddDrawListeners(this, ref each, ref second);
        if (Driver is TableGame.Seat seat)
        {
            foreach (var rival in seat.Game.Seats)
            {
                if (rival != seat && rival.Loss is null && rival.Player.HasOpponentDrawEvents)
                {
                    AddDrawListeners(rival.Player, ref each, ref second);
                }
            }
        }

        // A mandatory card drawn on every draw cannot end before decking with a finite library.
        if (pending.Cards > 0 && each.Cards > 0)
        {
            return false;
        }
        if (_cardsDrawn < 2 && _cardsDrawn + pending.Cards >= 2)
        {
            pending.Cards += second.Cards;
            pending.Life += second.Life;
        }
        pending.Life += pending.Cards * each.Life;
        return true;
    }

    private void AddDrawListeners(GoldfishPlayer controller, ref DrawCosts each, ref DrawCosts second)
    {
        foreach (var source in controller.Board)
        {
            if (source.Removed || source.Land)
            {
                continue;
            }
            foreach (var effect in source.Card.Effects)
            {
                if (effect.TokenType is not null || !source.IsActive(effect)
                    || !controller.HasDescend(effect.MinimumGraveyardPermanents)
                    || (effect.MinimumArtifacts > 0 && controller.ArtifactCount < effect.MinimumArtifacts)
                    || controller.LifeGainedThisTurn < effect.MinimumLifeGained)
                {
                    continue;
                }
                if (controller != this && effect.Trigger == Trigger.OpponentDrawsCard)
                {
                    each.Life += RivalLoss(effect);
                }
                else if (controller == this && effect.Trigger == Trigger.CardDrawn)
                {
                    each.Add(effect);
                }
                else if (controller == this && effect.Trigger == Trigger.SecondCardDrawn)
                {
                    second.Add(effect);
                }
            }
        }
    }

    private static int RivalLoss(Effect effect) =>
        effect.Kind is EffectKind.TargetOpponentLifeLoss or EffectKind.OpponentLifeLoss ? effect.Amount : 0;
}
