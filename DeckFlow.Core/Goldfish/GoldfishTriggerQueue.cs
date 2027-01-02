namespace DeckFlow.Core.Goldfish;

/// <summary>Queues and resolves simulator triggers within the current turn's event budget.</summary>
internal sealed partial class GoldfishTriggerQueue(bool shared = false, Action? afterDrain = null, GoldfishStackPilot? stackPilot = null)
{
    internal const int Limit = 1_000;
    /// <summary>Stores a pending effect, its source and controller, and the details of the triggering event.</summary>
    private readonly record struct Entry(
        GoldfishPlayer Controller, GoldfishPlayer.Permanent Source, int EffectIndex, GoldfishPlayer.Permanent? Subject, int Amount,
        int Parent, int? CasterPosition, GoldfishSagaChapter? Chapter = null, GoldfishSearch.EntryTrigger? EntrySearch = null,
        GoldfishPlayer.GraveyardTarget? GraveyardTarget = null, GoldfishCard.Effect? Captured = null,
        GoldfishPlayer.GraveyardTarget? DeathReturn = null,
        GoldfishStackPilot.ModelAbility Transformation = GoldfishStackPilot.ModelAbility.None);

    private readonly Queue<Entry> _pending = new();
    private Queue<Entry>? _deferredCasts;
    private int _castDepth;
    private int _ruleDepth;

    /// <summary>Keep queued triggers from interrupting the actions of a single ability.</summary>
    internal RuleScope DeferUntilRuleCompletes()
    {
        _ruleDepth++;
        return new RuleScope(this);
    }

    internal readonly struct RuleScope(GoldfishTriggerQueue? queue) : IDisposable
    {
        public void Dispose()
        {
            if (queue is not null && --queue._ruleDepth == 0)
            {
                queue.Resolve();
            }
        }
    }

    /// <summary>Opens a scope that defers opposing reactions through the current cast sequence.</summary>
    internal CastScope DeferCastTriggers()
    {
        _castDepth++;
        return new CastScope(this);
    }

    /// <summary>Owns the lifetime of one deferred-cast scope.</summary>
    internal readonly struct CastScope(GoldfishTriggerQueue? queue) : IDisposable
    {
        /// <summary>Releases opponent cast triggers at the end of the outer cast sequence.</summary>
        public void Dispose() => queue?.FinishCast();
    }

    /// <summary>Releases deferred reactions after the outermost cast scope ends.</summary>
    private void FinishCast()
    {
        if (--_castDepth != 0 || _deferredCasts is not { Count: > 0 })
        {
            return;
        }

        while (_deferredCasts.TryDequeue(out Entry entry))
        {
            _pending.Enqueue(entry);
        }

        Resolve();
    }
    private readonly List<Entry> _paths = new();
    private int _path = -1;
    private int _used;

    internal void ReserveDrawCosts(GoldfishPlayer payer, ref GoldfishPlayer.DrawCosts costs)
    {
        if (stackPilot is not null)
        {
            stackPilot.ReserveDrawCosts(payer, ref costs);
            return;
        }
        _solo?.ReserveDrawCosts(payer, ref costs);
        Reserve(_pending, payer, ref costs);
        if (_deferredCasts is not null)
        {
            Reserve(_deferredCasts, payer, ref costs);
        }

        static void Reserve(Queue<Entry> queue, GoldfishPlayer payer, ref GoldfishPlayer.DrawCosts costs)
        {
            foreach (var entry in queue)
            {
                ReserveEntry(entry, payer, ref costs);
            }
        }
    }

    private static void ReserveEntry(Entry entry, GoldfishPlayer payer, ref GoldfishPlayer.DrawCosts costs)
    {
        if (entry.EffectIndex >= 0)
        {
            costs.AddPending(payer, entry.Controller, entry.Captured ?? entry.Source.Card.Effects[entry.EffectIndex], entry.CasterPosition, entry.Source);
        }
    }

    internal bool HasRoom => _used < Limit;
    internal int RemainingTriggers => stackPilot?.RemainingTriggers ?? Limit - _used;
    // Mandatory batches must attempt the first excess event so the solo pilot
    // can report incomplete work. Optional choices still use the exact budget.
    internal int EventProbeLimit => _solo is null ? RemainingTriggers : _solo.Finished ? 0 : RemainingTriggers + 1;
    internal bool CanSubmitEvent => _solo is null ? HasRoom : !_solo.Finished;
    internal bool IsResolving => _path >= 0;

    /// <summary>Charges a table reaction directly without displacing an already reserved cast trigger.</summary>
    internal bool TryReserveImmediateReaction()
    {
        stackPilot?.RejectLegacyDispatch();
        if (!HasRoom)
        {
            return false;
        }

        _used++;
        return true;
    }

    /// <summary>Resets the trigger budget at the beginning of a turn.</summary>
    internal void BeginTurn()
    {
        _used = 0;
        _solo?.BeginTurn();
    }

    /// <summary>Checks the trigger budget and accounts for an event in solo simulation.</summary>
    internal bool BeginEvent()
    {
        if (!HasRoom)
        {
            _solo?.ExhaustBudget();
            return false;
        }

        // One-deck mode budgets events, including events with no listeners.
        if (!shared)
        {
            _used++;
        }

        return true;
    }

    /// <summary>Allows direct pairs with a modeled exit or a mandatory loop draw.</summary>
    private bool IsSupportedCycle(int path, GoldfishPlayer.Permanent source, int index)
    {
        Entry parent = _paths[_path];
        if (index < 0 || parent.EffectIndex < 0 || parent.Parent != path || parent.Controller != _paths[path].Controller)
        {
            return false;
        }

        var previous = parent.Captured ?? parent.Source.Card.Effects[parent.EffectIndex];
        var current = source.Card.Effects[index];
        if (shared && ((GoldfishPlayer.IsTokenCounter(previous) && GoldfishPlayer.IsCounterInvestigation(current))
            || (GoldfishPlayer.IsTokenCounter(current) && GoldfishPlayer.IsCounterInvestigation(previous))))
        {
            return true;
        }

        // DrawWithGainedLife only pays when life and library suffice. Each repetition consumes cards.
        static bool EnablesDraw(GoldfishCard.Effect effect) => effect.MinimumGraveyardPermanents > 0
            || (effect is { Kind: GoldfishCard.EffectKind.LifeGain, Trigger: GoldfishCard.Trigger.CardDrawn, Amount: > 0 }
                && effect == new GoldfishCard.Effect(effect.Kind, effect.Trigger, effect.Amount));

        return (EnablesDraw(previous) && current.Kind == GoldfishCard.EffectKind.DrawWithGainedLife)
            || (EnablesDraw(current) && previous.Kind == GoldfishCard.EffectKind.DrawWithGainedLife);
    }

    /// <summary>Schedules an effect unless the current trigger path would repeat it.</summary>
    internal void Enqueue(GoldfishPlayer controller, GoldfishPlayer.Permanent source, int index, GoldfishPlayer.Permanent? subject, int amount,
        int? casterPosition = null)
    {
        // Reuse listener matching, but give the stack sole ownership of scheduling and budget.
        if (stackPilot is not null)
        {
            stackPilot.CaptureEffect(controller, source, index, subject, amount, casterPosition);
            return;
        }

        if (shared && !HasRoom)
        {
            return;
        }

        for (int path = _path; _solo is null && path >= 0;)
        {
            Entry ancestor = _paths[path];
            if (source == ancestor.Source && index == ancestor.EffectIndex)
            {
                if (IsSupportedCycle(path, source, index))
                {
                    break;
                }

                return;
            }

            path = ancestor.Parent;
        }

        GoldfishPlayer.GraveyardTarget? graveyard = null;
        if (index >= 0 && source.Card.Effects[index] is { Kind: GoldfishCard.EffectKind.GraveyardToBattlefield } recovery)
        {
            graveyard = controller.ChooseRecoveryTarget(recovery);
            if (graveyard is null)
            {
                return;
            }
        }
        // Transforming in place changes the printed face, but the captured trigger still resolves.
        var captured = index >= 0 && source.Card.CounterTransformFace is not null ? source.Card.Effects[index] : null;
        if (index >= 0 && source.Card.Effects[index].Kind == GoldfishCard.EffectKind.ReturnCreatureCard)
        {
            graveyard = controller.ChooseReanimationTarget();
            if (graveyard is null)
            {
                return;
            }
        }
        if (index >= 0 && source.Card.Effects[index].Kind == GoldfishCard.EffectKind.BlinkOtherPermanent)
        {
            subject = controller.ChooseBlinkTarget(source);
        }
        if (casterPosition is not null && _castDepth > 0)
        {
            // Why: A cast can queue reactions before its payment, answers and combo step have settled.
            (_deferredCasts ??= new()).Enqueue(new Entry(controller, source, index, subject, amount, -1, casterPosition, GraveyardTarget: graveyard, Captured: captured));
        }
        else
        {
            _pending.Enqueue(new Entry(controller, source, index, subject, amount, _path, casterPosition, GraveyardTarget: graveyard, Captured: captured));
        }
        if (shared)
        {
            _used++;
        }
    }

    // A crossed chapter is an immutable trigger, independent of the permanent's
    // current face or zone. Count it as pending only after scheduling succeeds.
    internal bool EnqueueChapter(GoldfishPlayer controller, GoldfishPlayer.Permanent source, GoldfishSagaChapter chapter) =>
        stackPilot is not null ? stackPilot.CaptureChapter(controller, source, chapter)
            : EnqueueCaptured(new Entry(controller, source, int.MinValue,
                chapter.Action == GoldfishChapterAction.CopyToken ? controller.ChooseChapterToken(source) : null,
                0, _path, null, Chapter: chapter));

    internal void EnqueueDeathReturn(GoldfishPlayer controller, GoldfishPlayer.Permanent source, GoldfishPlayer.GraveyardTarget target)
    {
        if (stackPilot is not null)
        {
            stackPilot.CaptureDeathReturn(controller, source, target);
            return;
        }
        EnqueueCaptured(new Entry(controller, source, int.MinValue, null, 0, _path, null, DeathReturn: target));
    }

    internal void EnqueueEntrySearch(GoldfishPlayer controller, GoldfishPlayer.Permanent source, GoldfishSearch.EntryTrigger search)
    {
        if (stackPilot is not null)
        {
            stackPilot.CaptureEntrySearch(controller, source, search);
            return;
        }
        EnqueueCaptured(new Entry(controller, source, int.MinValue, null, 0, _path, null, EntrySearch: search));
    }

    internal void EnqueueTransformation(GoldfishPlayer controller, GoldfishPlayer.Permanent source,
        GoldfishStackPilot.ModelAbility ability) =>
        EnqueueCaptured(new Entry(controller, source, int.MinValue, null, 0, _path, null, Transformation: ability));

    private bool EnqueueCaptured(Entry entry)
    {
        if (!BeginEvent())
        {
            return false;
        }
        _pending.Enqueue(entry);
        if (shared)
        {
            _used++;
        }
        return true;
    }

    /// <summary>Queues a single-action rule with the same budget and cycle protection as native listeners.</summary>
    internal void EnqueueRule(GoldfishPlayer controller, GoldfishPlayer.Permanent source, int ruleIndex)
    {
        if (BeginEvent())
        {
            // Negative indices distinguish each card rule from the source's native effects.
            Enqueue(controller, source, ~ruleIndex, null, 0);
        }
    }

    /// <summary>Drains queued effects without recursively starting another resolution pass.</summary>
    internal void Resolve()
    {
        if (_path >= 0 || _ruleDepth > 0 || _solo is { Busy: true })
        {
            return;
        }
        if (stackPilot is not null)
        {
            if (_pending.Count > 0 || _deferredCasts is { Count: > 0 })
            {
                stackPilot.RejectLegacyDispatch();
            }
            return;
        }

        if (_solo is not null)
        {
            _solo.Drain();
            return;
        }

        while (_pending.TryDequeue(out Entry entry))
        {
            if (entry.Controller.Driver.Finished)
            {
                Abandon(entry);
                continue;
            }

            _path = _paths.Count;
            _paths.Add(entry);
            ResolveEntry(entry);
        }

        _path = -1;
        _paths.Clear();
        afterDrain?.Invoke();
    }

    private static void Abandon(Entry entry)
    {
        if (entry.Chapter is not null)
        {
            entry.Source.Saga!.Complete(entry.Chapter);
        }
    }

    private static void ResolveEntry(Entry entry)
    {
        if (entry.Chapter is { } chapter)
        {
            entry.Controller.RespondBeforeSagaExpires(entry.Source);
            entry.Controller.ResolveChapter(entry.Source, chapter, entry.Subject);
            entry.Source.Saga!.Complete(entry.Chapter);
            entry.Controller.SacrificeCompletedSagas();
            return;
        }
        if (entry.Transformation != GoldfishStackPilot.ModelAbility.None)
        {
            entry.Controller.ResolveTransformation(entry.Source, entry.Transformation);
            return;
        }
        if (entry.DeathReturn is { } death)
        {
            entry.Controller.ReturnTapped(death);
            return;
        }
        if (entry.EntrySearch is { } search)
        {
            search.Resolve(entry.Controller);
            return;
        }
        if (entry.EffectIndex < 0)
        {
            var rule = entry.Source.Card.Rules[~entry.EffectIndex];
            entry.Controller.ResolveRuleAction(entry.Source, rule.Actions[0], 1);
            return;
        }

        var effect = entry.Captured ?? entry.Source.Card.Effects[entry.EffectIndex];
        if (entry.GraveyardTarget is { } target)
        {
            if (effect.Kind == GoldfishCard.EffectKind.ReturnCreatureCard)
            {
                entry.Controller.ReturnCreatureCard(target);
            }
            else
            {
                entry.Controller.ResolveRecovery(effect, target);
            }
            return;
        }
        GoldfishEffects.ApplyEffect(entry.Controller, effect, entry.Source, entry.Amount, entry.CasterPosition, entry.Subject);
    }
}
