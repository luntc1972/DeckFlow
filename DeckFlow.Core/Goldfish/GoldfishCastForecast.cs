using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>Budgets the caster's modeled losses without spending resources or sampling chance effects.</summary>
/// <remarks>Counts worst-case losses and one step of draw reactions. Belladonna's gain can offset her own draw.</remarks>
internal static class GoldfishCastForecast
{
    /// <summary>Tracks possible land replacements for reveal draws and bounds the reactions to each land entry.</summary>
    internal readonly record struct RevealLands(int Count, int Loss, int Draws, int TokenEntries)
    {
        /// <summary>Combines reveal bounds across independent events or alternative tutor targets.</summary>
        internal RevealLands WithCount(int count, RevealLands other) =>
            new(count, Math.Max(Loss, other.Loss), Math.Max(Draws, other.Draws), Math.Max(TokenEntries, other.TokenEntries));
    }

    /// <summary>Tracks life loss, draws, and token entries before applying draw reactions.</summary>
    internal readonly record struct Events(int Loss, int Draws, int TokenEntries = 0, RevealLands Reveal = default)
    {
        /// <summary>Combines independent event totals.</summary>
        public static Events operator +(Events left, Events right) =>
            new(left.Loss + right.Loss, left.Draws + right.Draws, left.TokenEntries + right.TokenEntries,
                right.Reveal.Count == 0 ? left.Reveal : left.Reveal.WithCount(left.Reveal.Count + right.Reveal.Count, right.Reveal));

        /// <summary>Repeats an event without resolving it.</summary>
        public static Events operator *(int count, Events events) =>
            new(count * events.Loss, count * events.Draws, count * events.TokenEntries,
                events.Reveal.Count == 0 || count == 0 ? default : events.Reveal with { Count = count * events.Reveal.Count });
    }

    /// <summary>Forecasts an actual cast and the resolution its caller will perform.</summary>
    internal static int LifeLoss(GoldfishPlayer player, int id, TableRemoval.Target target = default,
        int earlierCasts = 0, int earlierDraws = 0, bool removalMode = false, bool fromTop = false, int walkingBallistaX = 1,
        bool creditPairedGains = true) =>
        Measure(player, player.Card(id), player.IsCommander(id), target.Removal, removalMode || target.Controller is not null,
            earlierCasts, earlierDraws, id, fromTop, target, walkingBallistaX, creditPairedGains).Loss;

    /// <summary>Returns modeled life loss from the spell's own resolution or entry.</summary>
    internal static int ResolutionLifeLoss(GoldfishPlayer player, int id) =>
        ResolutionEvents(player, player.Card(id), player.IsCommander(id), removalMode: false, countDraws: false,
            ownCast: true).Loss
        + GoldfishPlayer.MalakirFallbackLoss(player.Card(id));

    /// <summary>Returns the cast's losses and draws for use in sequential payment forecasts.</summary>
    internal static Events Measure(GoldfishPlayer player, GoldfishCard spell, bool commander = false,
        TableRemoval.Interaction removal = default, bool removalMode = false, int earlierCasts = 0, int earlierDraws = 0,
        int id = -1, bool fromTop = false, TableRemoval.Target target = default, int walkingBallistaX = 1,
        bool creditPairedGains = true)
    {
        if (removal.Kind == TableRemoval.Kind.None && !TableChosenSweep.IsSpecial(spell))
        {
            removal = spell.TableInteraction;
        }

        var caster = player.Driver as TableGame.Seat;
        GoldfishCard? sweptEnterprise = caster is not null && removal.Kind == TableRemoval.Kind.Sweep && !removal.Bounces && !removal.Exile
            ? player.SweptEnterpriseC(caster, removal) : null;

        int additionalCasts = earlierCasts + 1;
        int copies = player.ForecastRalCopies(spell, additionalCasts);
        bool forecastDeathExchange = player.MayForecastCrewExchange;
        bool countDraws = HasDrawDrains(player) || spell.HandExchangeDrawCount > 0 || forecastDeathExchange
            || spell.Name == GoldfishPlayer.EnterpriseC || sweptEnterprise is not null;
        bool historicFromTop = !fromTop && (countDraws || player.HasTokenBatchEvents) && player.HistoricTopSource(id) is not null;
        int castFromTop = fromTop || historicFromTop ? 1 : 0;
        Events events = CastEvents(player, spell, earlierCasts, copies, countDraws, out int drawsPerMagecraft);
        if (historicFromTop)
        {
            // The top-card permission creates Food during the cast, before placement.
            events += player.ForecastResourceTokenBatch(additionalCasts, countDraws);
        }
        if (removal.Kind == TableRemoval.Kind.Sweep && TableChosenSweep.IsVariable(spell)
            && removal.ToughnessLimit is int amount)
        {
            events += new Events(amount, 0);
            if (spell.Name == "Sickening Dreams")
            {
                events += DiscardEvents(player, amount, earlierCasts + 1, countDraws);
            }
        }

        Events modeled = ResolutionEvents(player, spell, commander, removalMode, countDraws, ownCast: true);
        events += copies * modeled;
        // The sacrificed crew exchanges the hand before cast listeners and the spell resolves.
        CrewExchange? exchange = forecastDeathExchange ? new CrewExchange(id, earlierDraws, 0) : null;
        events += player.ForecastSpellSacrifice(spell, countDraws, additionalCasts, exchange);

        Events placement = player.ForecastPlacement(spell, commander, copies, id, additionalCasts, countDraws, earlierDraws + events.Draws);
        Events resolution = modeled + placement;
        if (exchange is { } hand)
        {
            exchange = hand with { DrawsBefore = events.Draws + resolution.Draws };
        }

        resolution += player.ForecastResolutionDeaths(spell, countDraws, additionalCasts, walkingBallistaX, exchange);
        resolution += new Events(player.ForecastGiftDraws(spell), 0);
        resolution += player.ForecastSearchReactions(spell, copies);
        resolution += player.ForecastForcedDiscards(spell, commander, copies, id, additionalCasts,
            countDraws, events.Draws + resolution.Draws);
        if (removalMode && caster is not null)
        {
            resolution += player.ForecastRemoval(caster, target, countDraws, additionalCasts, exchange);
        }
        bool valakutDraws = countDraws && spell.Name == GoldfishPlayer.ValakutAwakening;
        int libraryAdjustment = -castFromTop;
        if (valakutDraws)
        {
            // The cast and first copy fire magecraft before the first resolution.
            int laterMagecraftDraws = Math.Max(0, copies - 1) * drawsPerMagecraft;
            int drawsBeforeFirst = earlierDraws + events.Draws + resolution.Draws - laterMagecraftDraws;
            var valakut = ValakutDraws(player, id, copies, player.Library.Length - castFromTop, drawsBeforeFirst, drawsPerMagecraft);
            resolution += new Events(0, valakut.Draws);
            libraryAdjustment += valakut.Bottomed;
        }

        resolution += HandExchangeEvents(player, spell, id, earlierDraws + castFromTop, events.Draws + resolution.Draws,
            additionalCasts, countDraws);
        resolution += CounselEvents(player, spell, additionalCasts, countDraws, earlierDraws + events.Draws + resolution.Draws);

        if (caster is null || removal.Kind != TableRemoval.Kind.Sweep || removal.Bounces)
        {
            int enteringBelladonnaTokens = placement.TokenEntries > 0
                && spell.Effects.Any(effect => effect.Kind == EffectKind.BelladonnaTokenEntry) ? placement.TokenEntries : 0;
            return IncludeDrawLoss(player, events + resolution, earlierDraws, additionalCasts: additionalCasts,
                libraryAdjustment: libraryAdjustment, creditPairedGains: creditPairedGains,
                enteringBelladonnaTokens: enteringBelladonnaTokens, enteringCard: spell.IsPermanent ? spell : null,
                drawsBeforeEntry: events.Draws);
        }

        // Fixed sweeps resolve after the spell's modeled draws. Chosen sweeps resolve before placement.
        bool chosen = TableChosenSweep.IsSpecial(spell);
        Events beforeSweep = IncludeDrawLoss(player, chosen ? events : events + resolution, earlierDraws,
            additionalCasts: additionalCasts, libraryAdjustment: libraryAdjustment, creditPairedGains: creditPairedGains);
        Events afterSweep = chosen ? resolution : default;
        if (sweptEnterprise is not null)
        {
            // The exchange uses the hand before queued deaths or a chosen sweep's placement can draw.
            afterSweep += HandExchangeEvents(player, sweptEnterprise, id, earlierDraws + castFromTop, beforeSweep.Draws,
                additionalCasts, countDraws, removal);
        }

        if (!removal.Exile)
        {
            foreach (TableGame.Seat seat in caster.Game.Seats)
            {
                if (seat.Loss is null)
                {
                    afterSweep += seat.Player.ForecastSweepDeaths(seat, removal, player,
                        additionalCasts, countDraws);
                }
            }
        }

        return beforeSweep + IncludeDrawLoss(player, afterSweep, earlierDraws + beforeSweep.Draws, removal,
            additionalCasts: additionalCasts, libraryAdjustment: libraryAdjustment, earlierTokens: beforeSweep.TokenEntries,
            creditPairedGains: creditPairedGains);
    }

    /// <summary>Budgets cast reactions, including the next step from their draws.</summary>
    internal static int CastLifeLoss(GoldfishPlayer player, GoldfishCard spell, int earlierCasts)
    {
        int additionalCasts = earlierCasts + 1;
        int copies = player.ForecastRalCopies(spell, additionalCasts);
        return IncludeDrawLoss(player, CastEvents(player, spell, earlierCasts, copies, HasDrawDrains(player), out _), 0,
            additionalCasts: additionalCasts).Loss;
    }

    /// <summary>Budgets the discard-mana activation before its intended spell can be funded.</summary>
    internal static Events DiscardLoss(GoldfishPlayer player) =>
        IncludeDrawLoss(player, DiscardEvents(player, 1, 0, HasDrawDrains(player)), 0);

    /// <summary>Budgets the caster's own death reactions to an alternative counterspell cost.</summary>
    internal static int SacrificeLoss(GoldfishPlayer player, GoldfishPlayer.Permanent victim) =>
        IncludeDrawLoss(player, player.ForecastSacrifice(victim, victim.Card.Name == GoldfishPlayer.EnterpriseC || HasDrawDrains(player)), 0).Loss;

    /// <summary>Budgets Revenant's payment and draw alongside reactions to its entry, without crediting life gain.</summary>
    internal static int RevenantSurveilLoss(GoldfishPlayer player, Events entryReactions) =>
        IncludeDrawLoss(player, new Events(3, 1) + entryReactions, 0, creditPairedGains: false).Loss;

    /// <summary>Budgets life lost to reactions from drawing the specified cards now.</summary>
    internal static int ImmediateDrawLoss(GoldfishPlayer player, int draws) =>
        HasDrawDrains(player) ? IncludeDrawLoss(player, new Events(0, draws), earlierDraws: 0).Loss : 0;

    /// <summary>Checks deck facts before forecasting life loss from draws.</summary>
    private static bool HasDrawDrains(GoldfishPlayer player)
    {
        if (player.ForecastsOwnDrawReaction)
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
    private static Events CastEvents(GoldfishPlayer player, GoldfishCard spell, int earlierCasts, int copies,
        bool countDraws, out int drawsPerMagecraft)
    {
        Events events = player.ForecastOwnCast(spell, earlierCasts + 1, copies, countDraws, out drawsPerMagecraft);
        if (player.SpellsCastThisTurn + earlierCasts == 1 && player.ForecastsLotho)
        {
            events += new Events(1, 0) + player.ForecastResourceTokenBatch(earlierCasts + 1, countDraws);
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
    private static Events DiscardEvents(GoldfishPlayer player, int amount, int additionalCasts, bool countDraws,
        TableRemoval.Interaction swept = default)
    {
        if (amount <= 0)
        {
            return default;
        }

        Events events = player.ForecastDiscard(amount, own: true, additionalCasts, countDraws, swept);
        if (player.Driver is TableGame.Seat caster && caster.Game.HasForecastDiscardDrains)
        {
            foreach (TableGame.Seat rival in caster.Game.Seats)
            {
                if (rival != caster && rival.Loss is null && rival.Player.ForecastsRivalDiscardDrain)
                {
                    events += rival.Player.ForecastDiscard(amount, own: false, 0, false, swept);
                }
            }
        }

        return events;
    }

    /// <summary>Counts one round of draw reactions, limited to the cards available to draw.</summary>
    internal static Events IncludeDrawLoss(GoldfishPlayer player, Events events, int earlierDraws,
        TableRemoval.Interaction swept = default, int additionalCasts = 0, int libraryAdjustment = 0, int earlierTokens = 0,
        bool creditPairedGains = true, int enteringBelladonnaTokens = 0, GoldfishCard? enteringCard = null, int drawsBeforeEntry = 0)
    {
        RevealLands reveal = events.Reveal;
        if (reveal.Count == 0)
        {
            return ApplyDrawLoss(player, events, earlierDraws, swept, additionalCasts, libraryAdjustment, earlierTokens,
                creditPairedGains, enteringBelladonnaTokens, enteringCard, drawsBeforeEntry);
        }

        events = events with { Reveal = default };
        Events worst = ApplyDrawLoss(player, events, earlierDraws, swept, additionalCasts, libraryAdjustment, earlierTokens,
            creditPairedGains, enteringBelladonnaTokens, enteringCard, drawsBeforeEntry);
        int maxLands = Math.Min(reveal.Count, player.Library.Length + libraryAdjustment - earlierDraws - drawsBeforeEntry);
        for (int lands = 1; lands <= maxLands; lands++)
        {
            // A reveal that puts in a land replaces its draw and uses a library card before landfall can draw.
            Events branch = new(events.Loss + lands * reveal.Loss, events.Draws + lands * (reveal.Draws - 1),
                events.TokenEntries + lands * reveal.TokenEntries);
            branch = ApplyDrawLoss(player, branch, earlierDraws, swept, additionalCasts, libraryAdjustment - lands,
                earlierTokens, creditPairedGains, enteringBelladonnaTokens, enteringCard, drawsBeforeEntry);
            if (branch.Loss > worst.Loss || (branch.Loss == worst.Loss && branch.Draws > worst.Draws))
            {
                worst = branch;
            }
        }

        return worst;
    }

    /// <summary>Counts draw reactions for one outcome of the forecast events.</summary>
    private static Events ApplyDrawLoss(GoldfishPlayer player, Events events, int earlierDraws, TableRemoval.Interaction swept,
        int additionalCasts, int libraryAdjustment, int earlierTokens, bool creditPairedGains, int enteringBelladonnaTokens,
        GoldfishCard? enteringCard, int drawsBeforeEntry)
    {
        var (belladonnaDraws, pairedGains) = events.TokenEntries > 0
            ? player.ForecastBelladonna(events.TokenEntries, earlierTokens, swept, enteringBelladonnaTokens) : default;
        int available = Math.Max(0, player.Library.Length + libraryAdjustment - earlierDraws);
        int draws = Math.Min(events.Draws + belladonnaDraws, available);
        if (draws == 0)
        {
            return events with { Draws = 0 };
        }

        int loss = DrawLoss(player, draws, earlierDraws, swept, additionalCasts, enteringCard, drawsBeforeEntry);
        if (creditPairedGains && pairedGains > 0)
        {
            // Her gain precedes her draw. It cannot reduce the loss budget for independent effects.
            int otherDraws = Math.Min(events.Draws + belladonnaDraws - pairedGains, available);
            int otherLoss = otherDraws == 0 ? 0
                : DrawLoss(player, otherDraws, earlierDraws, swept, additionalCasts, enteringCard, drawsBeforeEntry);
            loss = Math.Max(otherLoss, loss - pairedGains);
        }

        return events with { Loss = events.Loss + loss, Draws = draws };
    }

    /// <summary>Counts own and rival life-loss reactions to the specified draws.</summary>
    private static int DrawLoss(GoldfishPlayer player, int draws, int earlierDraws, TableRemoval.Interaction swept,
        int additionalCasts, GoldfishCard? enteringCard, int drawsBeforeEntry)
    {
        int loss = player.ForecastOwnDrawLoss(draws, earlierDraws, swept, additionalCasts, enteringCard, drawsBeforeEntry);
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

        return loss;
    }

    /// <summary>Counts a card's modeled resolution and entry effects.</summary>
    internal static Events ResolutionEvents(GoldfishPlayer player, GoldfishCard card, bool commander, bool removalMode,
        bool countDraws, bool ownCast = false)
    {
        bool skipPrintedEntry = ownCast && card.IsPermanent && !countDraws;
        int? entryCharge = null;
        Events events = default;
        for (int index = 0; index < card.Effects.Count; index++)
        {
            Effect effect = card.Effects[index];
            if ((effect.RequiresDescendEight && !player.HasDescendEight)
                || (skipPrintedEntry && effect.Approximation is null && !(effect.FromReading && effect.Kind == EffectKind.LifeLoss)))
            {
                continue;
            }

            if (player.ForecastEffectApplies(card, effect, commander, ref entryCharge))
            {
                int loss = effect.Kind == EffectKind.DrawWithGainedLife
                    ? player.DrawWithLifeCost(effect.Amount) : EffectLifeLoss(effect);
                // Placement keeps the reveal's draw and landfall outcomes together until draw reactions are counted.
                int draws = countDraws && effect.Kind != EffectKind.RevealTop ? player.ForecastDrawAmount(effect) : 0;
                events += new Events(loss, draws);
            }
        }

        if (countDraws && !removalMode && card.TableInteraction.Fallback == TableRemoval.Modal.DrawTwo)
        {
            events += new Events(0, 2);
        }

        return events;
    }

    /// <summary>Records the triggering cast and draw counts for a crew exchange.</summary>
    internal readonly record struct CrewExchange(int CastId, int EarlierDraws, int DrawsBefore);

    /// <summary>Counts the original's hand replacement and the reactions to discarding it.</summary>
    internal static Events HandExchangeEvents(GoldfishPlayer player, GoldfishCard card, int id, int earlierDraws,
        int drawsBefore, int additionalCasts, bool countDraws, TableRemoval.Interaction swept = default)
    {
        bool crewExchange = card.Name == GoldfishPlayer.EnterpriseC;
        int drawCount = card.HandExchangeDrawCount;
        if (!crewExchange && drawCount <= 0)
        {
            return default;
        }

        int discardCount = player.Hand.Count - (id >= 0 && player.Hand.Contains(id) ? 1 : 0) + drawsBefore;
        int cardsBefore = earlierDraws + drawsBefore;
        if (crewExchange)
        {
            drawCount = player.CanExchangeCrewHand(discardCount, id, cardsBefore) ? discardCount : 0;
        }
        else if (!player.CanExchangeHand(discardCount, drawCount, cardsBefore))
        {
            drawCount = 0;
        }

        return drawCount > 0
            ? new Events(0, drawCount) + DiscardEvents(player, discardCount, additionalCasts, countDraws, swept) : default;
    }

    /// <summary>Counts Counsel's fallback payment and a returned creature's entry.</summary>
    private static Events CounselEvents(GoldfishPlayer player, GoldfishCard card, int additionalCasts, bool countDraws, int priorDraws)
    {
        if (card.Name is not (GoldfishPlayer.Reanimate or GoldfishPlayer.AnimateDead))
        {
            return new Events(GoldfishPlayer.MalakirFallbackLoss(card), 0);
        }

        int id = player.ReanimationTarget();
        if (id < 0)
        {
            return default;
        }

        int loss = card.Name == GoldfishPlayer.Reanimate ? (int)player.Card(id).ManaValue : 0;
        return new Events(loss, 0) + player.ForecastPutPermanent(id, additionalCasts, countDraws, priorDraws: priorDraws);
    }

    /// <summary>Bounds Valakut's draws by treating every card drawn as a land.</summary>
    private static (int Draws, int Bottomed) ValakutDraws(GoldfishPlayer player, int id, int copies, int remaining,
        int drawsBeforeFirst, int drawsPerMagecraft)
    {
        int lands = player.Hand.Count(held => held != id && player.Card(held).IsLand);
        int bottomed = 0;
        int draws = 0;
        for (int index = 0; index <= copies; index++)
        {
            int before = index == 0 ? drawsBeforeFirst : index < copies ? drawsPerMagecraft : 0;
            if (before > remaining)
            {
                break;
            }

            lands += before;
            int spare = GoldfishPlayer.ValakutLandsToReplace(lands);
            remaining += spare - before;
            int actual = Math.Min(spare + 1, remaining);
            remaining -= actual;
            lands += actual - spare;
            bottomed += spare;
            draws += actual;
            if (actual <= spare)
            {
                break;
            }
        }

        return (draws, bottomed);
    }

    /// <summary>Returns the known worst-case direct loss of an effect.</summary>
    internal static int EffectLifeLoss(Effect effect) => effect.Kind == EffectKind.LifeLoss
        ? effect.Approximation?.MaximumLifeLoss ?? effect.Amount : effect.DrawLifeLoss;
}
