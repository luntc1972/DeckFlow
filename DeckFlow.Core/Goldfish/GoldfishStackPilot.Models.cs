using static DeckFlow.Core.Goldfish.GoldfishCard;
using Permanent = DeckFlow.Core.Goldfish.GoldfishPlayer.Permanent;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishStackPilot
{
    // Cleanup only gives priority if discarding produces work. Then repeat cleanup after it resolves.
    internal void Cleanup(TableGame.Seat active)
    {
        while (!_game.Finished && active.Loss is null)
        {
            _advancing = true;
            try
            {
                _root = 0;
                active.Player.DiscardToHandSize();
                if (!_stack.HasPending && !_stack.Stopped)
                {
                    return;
                }
                PassPriority(TurnStep.Cleanup);
            }
            finally
            {
                _advancing = false;
            }
        }
    }

    // Settle events from land plays and model actions before the next main-phase decision.
    internal void FinishModelAction()
    {
        if (!UseCardModels || _advancing || _game.Finished)
        {
            return;
        }
        _advancing = true;
        try
        {
            _root = 0;
            Exit = _stack.AdvanceToEmptyStackDecision(0);
            if (Exit == StackExit.Stopped)
            {
                _game.StopStackPilot();
            }
        }
        finally
        {
            _advancing = false;
        }
    }

    // Policy or the combo planner already paid. Keep the chosen mode, X and protection on this spell.
    internal bool CastModel(TableGame.Seat seat, int cardId, GoldfishCard spell, bool free = false,
        TableRemoval.Target target = default, int counters = 0, bool fromTop = false,
        Permanent? historicPermission = null, Cost? remaining = null, int[]? unavailable = null, bool wins = false)
    {
        if (counters > 0)
        {
            spell = spell with { ManaValue = 2 * counters };
        }
        var model = new ModelSpell(spell, target, counters, wins);

        int Publish()
        {
            int id = _stack.Commit(seat.Position, new Item(cardId, Free: free, Model: model));
            if (id == 0)
            {
                return 0;
            }

            if (RecordTrace && _stack.TryGet(id, out var frame))
            {
                _trace.Add($"Commit {id} parent={frame.CauseId} seat={seat.Position} card={cardId} target=0");
            }

            if (fromTop)
            {
                seat.Player.TakeTopForPlay(historicPermission);
            }
            seat.Player.TakeFromOrigin(cardId, remaining, unavailable);
            if (historicPermission is not null)
            {
                seat.Player.MakeTokens(GoldfishTokenType.Food, 1);
            }
            return id;
        }

        // A spell cast during resolution waits until its parent finishes before anyone gets priority.
        return _advancing ? Publish() != 0 : AdvanceRoot(Publish);
    }

    // Model a board-only combo as a single activation. Its caller checks all pieces again after priority.
    internal bool ComboWindow(TableGame.Seat seat, List<Permanent> pieces)
    {
        if (pieces.Count == 0 || _advancing)
        {
            return false;
        }
        var source = pieces[0];
        return AdvanceRoot(() => _stack.Commit(seat.Position, new Item(source.Id, Source: source, Combo: true)));
    }
}
