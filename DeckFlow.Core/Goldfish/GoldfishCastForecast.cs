using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>Budgets the caster's modeled losses without spending resources or sampling chance effects.</summary>
/// <remarks>Counts worst-case losses and one step of draw reactions. Life gained along the way is ignored.</remarks>
internal static class GoldfishCastForecast
{
    /// <summary>Tracks direct life loss and draws before applying the resulting draw reactions.</summary>
    internal readonly record struct Events(int Loss, int Draws)
    {
        /// <summary>Combines independent event totals.</summary>
        public static Events operator +(Events left, Events right) => new(left.Loss + right.Loss, left.Draws + right.Draws);

        /// <summary>Repeats an event without resolving it.</summary>
        public static Events operator *(int count, Events events) => new(count * events.Loss, count * events.Draws);
    }

    /// <summary>Forecasts an actual cast and the resolution its caller will perform.</summary>
    internal static int LifeLoss(GoldfishPlayer player, int id, TableRemoval.Target target = default,
        int earlierCasts = 0, int earlierDraws = 0, bool removalMode = false) =>
        Measure(player, player.Card(id), player.IsCommander(id), target.Removal, removalMode || target.Controller is not null,
            earlierCasts, earlierDraws, id).Loss;

    /// <summary>Returns modeled life loss from the spell's own resolution or entry.</summary>
    internal static int ResolutionLifeLoss(GoldfishPlayer player, int id) =>
        ResolutionEvents(player, player.Card(id), player.IsCommander(id), removalMode: false,
            countDraws: false, handAfterCast: 0).Loss;

    /// <summary>Returns the cast's losses and draws for use in sequential payment forecasts.</summary>
    internal static Events Measure(GoldfishPlayer player, GoldfishCard spell, bool commander = false,
        TableRemoval.Interaction removal = default, bool removalMode = false, int earlierCasts = 0, int earlierDraws = 0,
        int id = -1)
    {
        bool countDraws = HasDrawDrains(player);
        Events events = CastEvents(player, spell, earlierCasts, countDraws);
        if (removal.Kind == TableRemoval.Kind.Sweep && TableChosenSweep.IsVariable(spell)
            && removal.ToughnessLimit is int amount)
        {
            events += new Events(amount, 0);
            if (spell.Name == "Sickening Dreams")
            {
                events += DiscardEvents(player, amount, earlierCasts + 1, countDraws);
            }
        }

        int handAfterCast = player.Hand.Count - (id >= 0 && player.Hand.Contains(id) ? 1 : 0);
        Events resolution = ResolutionEvents(player, spell, commander, removalMode, countDraws, handAfterCast + events.Draws);
        if (removal.Kind == TableRemoval.Kind.None && !TableChosenSweep.IsSpecial(spell))
        {
            removal = spell.TableInteraction;
        }

        if (player.Driver is not TableGame.Seat caster || removal.Kind != TableRemoval.Kind.Sweep || removal.Bounces)
        {
            return IncludeDrawLoss(player, events + resolution, earlierDraws, additionalCasts: earlierCasts + 1);
        }

        // Fixed sweeps resolve after the spell's modeled draws. Chosen sweeps resolve before placement.
        bool chosen = TableChosenSweep.IsSpecial(spell);
        Events beforeSweep = IncludeDrawLoss(player, chosen ? events : events + resolution, earlierDraws,
            additionalCasts: earlierCasts + 1);
        Events afterSweep = chosen ? resolution : default;
        if (!removal.Exile)
        {
            foreach (TableGame.Seat seat in caster.Game.Seats)
            {
                if (seat.Loss is null)
                {
                    afterSweep += seat.Player.ForecastSweepDeaths(seat, removal, own: seat == caster,
                        earlierCasts + 1, countDraws);
                }
            }
        }

        return beforeSweep + IncludeDrawLoss(player, afterSweep, earlierDraws + beforeSweep.Draws, removal,
            additionalCasts: earlierCasts + 1);
    }

    /// <summary>Budgets cast reactions, including the next step from their draws.</summary>
    internal static int CastLifeLoss(GoldfishPlayer player, GoldfishCard spell, int earlierCasts) =>
        IncludeDrawLoss(player, CastEvents(player, spell, earlierCasts, HasDrawDrains(player)), 0,
            additionalCasts: earlierCasts + 1).Loss;

    /// <summary>Budgets the discard-mana activation before its intended spell can be funded.</summary>
    internal static Events DiscardLoss(GoldfishPlayer player) =>
        IncludeDrawLoss(player, DiscardEvents(player, 1, 0, HasDrawDrains(player)), 0);

    /// <summary>Budgets the caster's own death reactions to an alternative counterspell cost.</summary>
    internal static int SacrificeLoss(GoldfishPlayer player, GoldfishPlayer.Permanent victim) =>
        IncludeDrawLoss(player, player.ForecastSacrifice(victim, HasDrawDrains(player)), 0).Loss;

    /// <summary>Checks deck facts before inspecting any draw listeners.</summary>
    private static bool HasDrawDrains(GoldfishPlayer player)
    {
        if (player.ForecastsOwnDrawDrain)
        {
            return true;
        }

        if (player.Driver is TableGame.Seat caster && caster.Game.HasForecastDrawDrains)
        {
            foreach (TableGame.Seat seat in caster.Game.Seats)
            {
                if (seat != caster && seat.Loss is null && seat.Player.ForecastsRivalDrawDrain)
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Counts self and opponent losses caused by recording the cast.</summary>
    private static Events CastEvents(GoldfishPlayer player, GoldfishCard spell, int earlierCasts, bool countDraws)
    {
        Events events = player.ForecastOwnCast(spell, earlierCasts + 1, countDraws);
        if (player.SpellsCastThisTurn + earlierCasts == 1 && player.ForecastsLotho)
        {
            events += new Events(1, 0);
        }

        if (player.Driver is TableGame.Seat caster && caster.Game.HasForecastCastDrains)
        {
            foreach (TableGame.Seat rival in caster.Game.Seats)
            {
                if (rival != caster && rival.Loss is null && rival.Player.ForecastsRivalCastDrain)
                {
                    int loss = rival.Player.QueuedLifeLoss(Trigger.OpponentCastsSpell, own: false);
                    if (!spell.IsCreature)
                    {
                        loss += rival.Player.QueuedLifeLoss(Trigger.OpponentNoncreatureCast, own: false);
                    }
                    events += new Events(loss, 0);
                }
            }
        }

        return events;
    }

    /// <summary>Counts direct discard reactions and draws by the player paying the discard cost.</summary>
    private static Events DiscardEvents(GoldfishPlayer player, int amount, int additionalCasts, bool countDraws)
    {
        Events events = player.ForecastDiscard(amount, own: true, additionalCasts, countDraws);
        if (player.Driver is TableGame.Seat caster && caster.Game.HasForecastDiscardDrains)
        {
            foreach (TableGame.Seat rival in caster.Game.Seats)
            {
                if (rival != caster && rival.Loss is null && rival.Player.ForecastsRivalDiscardDrain)
                {
                    events += rival.Player.ForecastDiscard(amount, own: false);
                }
            }
        }

        return events;
    }

    /// <summary>Counts one round of draw reactions, limited to the cards available to draw.</summary>
    private static Events IncludeDrawLoss(GoldfishPlayer player, Events events, int earlierDraws,
        TableRemoval.Interaction swept = default, int additionalCasts = 0)
    {
        int draws = Math.Min(events.Draws, Math.Max(0, player.Library.Length - earlierDraws));
        if (draws == 0)
        {
            return events with { Draws = 0 };
        }

        int loss = events.Loss + player.ForecastOwnDrawLoss(draws, earlierDraws, swept, additionalCasts);
        if (player.Driver is TableGame.Seat caster && caster.Game.HasForecastDrawDrains)
        {
            foreach (TableGame.Seat rival in caster.Game.Seats)
            {
                if (rival != caster && rival.Loss is null && rival.Player.ForecastsRivalDrawDrain)
                {
                    loss += rival.Player.ForecastRivalDrawLoss(player, draws, earlierDraws, swept);
                }
            }
        }

        return new Events(loss, draws);
    }

    /// <summary>Counts the modeled resolution or entry losses and draws of the spell itself.</summary>
    private static Events ResolutionEvents(GoldfishPlayer player, GoldfishCard card, bool commander, bool removalMode,
        bool countDraws, int handAfterCast)
    {
        int? entryCharge = null;
        Events events = default;
        for (int index = 0; index < card.Effects.Count; index++)
        {
            Effect effect = card.Effects[index];
            bool modeledResolution = effect.Trigger == Trigger.Resolution
                && card.TableInteraction.Fallback == TableRemoval.Modal.None;
            bool loss = card.IsPermanent ? player.FiresOnEntry(card, effect, ref entryCharge, commander)
                : modeledResolution || (effect.Trigger == Trigger.EntersOrAttacks
                    && effect is { Kind: EffectKind.LifeLoss, Approximation: not null });
            bool draw = countDraws && (modeledResolution || (card.IsPermanent && player.ForecastsEntryDraw(card, effect, commander)));
            int direct = loss || draw ? EffectLifeLoss(effect) : 0;
            if ((loss || draw) && effect.Kind == EffectKind.DrawWithGainedLife)
            {
                direct += player.DrawWithLifeCost(effect.Amount);
            }
            events += new Events(direct, draw ? player.ForecastDrawAmount(effect) : 0);
        }

        if (countDraws)
        {
            int draws = 0;
            if (card.HandExchangeDrawCount > 0 && player.CanExchangeHand(handAfterCast + events.Draws, card.HandExchangeDrawCount))
            {
                draws = card.HandExchangeDrawCount;
            }
            if (!removalMode && card.TableInteraction.Fallback == TableRemoval.Modal.DrawTwo)
            {
                draws += 2;
            }
            events += new Events(0, draws);
        }

        return events;
    }

    /// <summary>Returns the known worst-case direct loss of an effect.</summary>
    internal static int EffectLifeLoss(Effect effect) => effect.Kind == EffectKind.LifeLoss
        ? effect.Approximation?.MaximumLifeLoss ?? effect.Amount : effect.DrawLifeLoss;
}
