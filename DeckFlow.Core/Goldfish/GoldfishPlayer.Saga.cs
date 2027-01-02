using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishPlayer
{
    internal sealed class SagaState(GoldfishSaga rules)
    {
        internal GoldfishSaga Rules { get; } = rules;
        internal int Lore { get; set; }
        internal int Pending { get; set; }
        internal Mana GrantedMana { get; set; }
        internal GoldfishLandActivation? GrantedActivation { get; set; }
        internal bool ActivationPending { get; set; }
        internal void Complete(GoldfishSagaChapter chapter)
        {
            Pending--;
            if (chapter.Action == GoldfishChapterAction.GrantLandActivation)
            {
                ActivationPending = false;
            }
        }

        internal bool FinalOpportunityUsed { get; set; }
        internal bool Final => Lore >= Rules.Chapters.Count;
    }

    internal sealed partial class Permanent
    {
        internal SagaState? Saga { get; set; }
        internal GoldfishLandActivation? LandActivation => Saga?.GrantedActivation ?? Card.LandActivation;
        internal Mana LandMana => Saga is { GrantedMana.Amount: > 0 } saga
            ? new Mana(saga.GrantedMana.Colors | Card.LandMana.Colors, 1) : Card.LandMana;
    }

    internal bool HasLandSagas => _models.HasLandSagas;

    // This turn-based action precedes the first main-phase decision. Lands played later
    // in that phase get their entry counter only.
    internal void BeginFirstMain()
    {
        if (!_models.HasFirstMainEvents && (!HasLandSagas || !Board.Exists(piece => piece.Saga is not null)))
        {
            return;
        }

        foreach (var piece in Board)
        {
            if (!piece.Removed && piece.Saga is not null)
            {
                AddLore(piece);
            }
        }
        if (_models.HasFirstMainEvents)
        {
            QueueFirstMain();
        }
        ResolveTriggers();
        (Driver as TableGame.Seat)?.Game.StackPilot?.FinishModelAction();
    }

    private void StartSaga(Permanent source, GoldfishSaga saga)
    {
        source.Saga = new SagaState(saga);
        AddLore(source);
    }

    private void AddLore(Permanent source, int count = 1)
    {
        var state = source.Saga!;
        int old = state.Lore;
        state.Lore = (int)Math.Min(int.MaxValue, (long)old + CounterAmount(source.Card, count));
        RecordCounterPlacement(source, state.Lore - old);
        for (int i = old; i < state.Lore && i < state.Rules.Chapters.Count; i++)
        {
            if (_triggers!.EnqueueChapter(this, source, state.Rules.Chapters[i]))
            {
                state.Pending++;
                state.ActivationPending |= state.Rules.Chapters[i].Action == GoldfishChapterAction.GrantLandActivation;
            }
        }
    }

    internal Permanent? ChooseChapterToken(Permanent source)
    {
        var scaled = Board.Find(p => p.Card.ScalingToken is not null && CanCopyToken(source, p));
        if (scaled is not null)
        {
            return scaled;
        }
        foreach (var type in Enum.GetValues<GoldfishTokenType>())
        {
            if (Board.Find(p => p.ResourceToken == type && CanCopyToken(source, p)) is { } resource)
            {
                return resource;
            }
        }
        return null;
    }

    internal bool CanCopyToken(Permanent source, Permanent target) =>
        target.Id < 0 && !target.Removed && Board.Contains(target) && !target.Card.IsSaga
        && (target.Card.ScalingToken is not null || target.ResourceToken.HasValue)
        && GoldfishCounterEngineCards.CanTargetForCounter(source, target);

    internal void ResolveChapter(Permanent source, GoldfishSagaChapter chapter, Permanent? target = null)
    {
        if (chapter.Action == GoldfishChapterAction.CreateToken)
        {
            MakeTokens(chapter.Token!.Value, 1);
            return;
        }
        if (chapter.Action == GoldfishChapterAction.CopyToken)
        {
            if (target is not null && CanCopyToken(source, target))
            {
                if (target.Card.ScalingToken is { } kind)
                {
                    MakeScalingToken(kind);
                }
                else if (target.ResourceToken is { } type)
                {
                    MakeTokens(type, 1);
                }
            }
            return;
        }
        if (chapter.Action == GoldfishChapterAction.SearchToBattlefield)
        {
            SearchFromLand(card => (card.Types & chapter.SearchType) != 0
                && card.PrintedManaCost is { } cost && chapter.PrintedCosts!.Contains(cost), battlefield: true);
            return;
        }
        if (source.Removed || !Board.Contains(source) || source.Saga is not { } state)
        {
            return;
        }

        if (chapter.Action == GoldfishChapterAction.GrantTapMana)
        {
            state.GrantedMana = chapter.Mana;
        }
        else
        {
            state.GrantedActivation = chapter.Activation;
        }
    }

    private void SearchFromLand(Func<GoldfishCard, bool> matches, bool battlefield)
    {
        var search = CaptureLibrarySearch();
        int result = ChooseHighestValueCard(Library.ToArray(), matches);
        if (result >= 0)
        {
            SetAside(Library.IndexOf(result));
            if (!battlefield)
            {
                PutIntoHand(result);
            }
        }
        Shuffle();
        if (battlefield && result >= 0)
        {
            // Place directly, without casting. Queue enters abilities until the chapter
            // and search are complete, including the shuffle and state checks.
            ResolvePlacement(result, queueEntryEffects: true);
        }
        search?.Resolve();
    }

    // Prefer the expiring activation. Its tap cost is excluded from the mana payment
    // in both schedulers. A mana ability resolves immediately, without a new stack frame.
    internal bool RespondBeforeSagaExpires(Permanent source, GoldfishStackPilot? pilot = null)
    {
        if (source.Saga is not { Final: true, Pending: > 0, ActivationPending: false, FinalOpportunityUsed: false } state
            || source.Removed || source.Tapped || !Ready(source) || !Board.Contains(source)
            || Driver.Finished || Policy.PassOnOptionalActions)
        {
            return false;
        }

        if (state.GrantedActivation is { } ability)
        {
            var choice = new LandActivationChoice(source, ability, null, null);
            if (PayLandActivation(choice, spend: false))
            {
                state.FinalOpportunityUsed = true;
                if (pilot is not null)
                {
                    return pilot.CommitLandAbility((TableGame.Seat)Driver, choice) != 0;
                }
                return PayLandActivation(choice, spend: true) && ResolveLandActivation(choice);
            }
        }
        if (state.GrantedMana.Amount > 0)
        {
            state.FinalOpportunityUsed = true;
            Tap(source);
            Mana.Float(state.GrantedMana);
            return true;
        }
        return false;
    }

    internal bool SacrificeCompletedSagas()
    {
        if (!HasLandSagas || !Board.Exists(ReadyToSacrifice))
        {
            return false;
        }
        foreach (var source in Board.Where(ReadyToSacrifice).ToArray())
        {
            Remove(source);
        }
        return true;

        static bool ReadyToSacrifice(Permanent source) =>
            !source.Removed && source.Saga is { Pending: 0, Final: true };
    }
}
