using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishPlayer
{
    private List<GraveyardTarget>? _milledCards;
    internal IReadOnlyList<GraveyardTarget> MilledCards => _milledCards is null ? Array.Empty<GraveyardTarget>() : _milledCards;

    // A temporary permission survives removal of its source. A continuous permission
    // instead names the granting permanent and may impose an additional sacrifice.
    internal sealed record GraveyardCastCost(GraveyardTarget Target, Permanent? Source = null, Permanent? Land = null,
        bool Flashback = false, Cost? Reserve = null, Permanent? ReturnCreature = null, bool PersistentReserve = true);

    private HashSet<int>? _flashbackSpells;

    internal bool ExileOnStackExit(int id) => _flashbackSpells?.Remove(id) == true;

    // The policy offers flashback as a main-phase play. A milled card may already be playable
    // for its regular cost without the exile replacement. Prefer that permission.
    internal bool CanOfferFlashback => _models.HasFlashback && (Driver is not TableGame.Seat seat
        || (_inOwnTurn && seat.MainPhase && seat.Loss is null && (seat.Game.StackPilot?.CanActivateAtDecision(seat) ?? true)));

    internal GraveyardCastCost? FlashbackPermission(int id)
    {
        if (id < CommanderCount || !CanOfferFlashback || Card(id).FlashbackCost is null
            || !Graveyard.Contains(id) || MilledPermission(id) is not null)
        {
            return null;
        }
        return new(CurrentGraveyardTarget(id), Flashback: true);
    }

    private void MillForPlay()
    {
        int id = TopCard;
        if (id < 0)
        {
            return;
        }

        RecordSlotAccess(id);
        MillFromTop(1);
        if (Graveyard.Contains(id))
        {
            (_milledCards ??= []).Add(CurrentGraveyardTarget(id));
        }
    }

    internal bool CanPlayMilled(GraveyardTarget target) => _inOwnTurn && IsCurrentGraveyardTarget(target);

    internal GraveyardCastCost? MilledPermission(int id)
    {
        if (_milledCards is not null)
        {
            foreach (var target in _milledCards)
            {
                if (target.CardId == id && CanPlayMilled(target))
                {
                    return new(target);
                }
            }
        }
        return null;
    }

    internal int ChooseMilledLand()
    {
        int modal = -1;
        if (_milledCards is not null)
        {
            foreach (var target in _milledCards)
            {
                if (!CanPlayMilled(target))
                {
                    continue;
                }
                int id = target.CardId;
                if (Card(id).IsLand)
                {
                    return id;
                }
                if (modal < 0 && Card(id).HasLandFace)
                {
                    modal = id;
                }
            }
        }
        return modal;
    }

    internal bool PlayMilledLand(int id)
    {
        if (MilledPermission(id) is null || !Card(id).HasLandFace || !TakeFromGraveyard(id))
        {
            return false;
        }
        EnterLand(id);
        return true;
    }

    private Effect? GraveyardGrant(Permanent source) =>
        source.Removed || source.LastGraveyardCastTurn == Driver.Turn || !Board.Contains(source)
            ? null
            : source.Card.Effects.FirstOrDefault(effect => effect.Kind == EffectKind.CastFromGraveyard && source.IsActive(effect));

    internal bool MayUseGraveyardPermission(int id, GraveyardCastCost permission, int counterX = 1)
    {
        if (permission.ReturnCreature is { } creature)
        {
            return !permission.Flashback && permission.Land is null && permission.Source is null
                && _inOwnTurn && permission.Target.CardId == id && IsCurrentGraveyardTarget(permission.Target)
                && creature.Creature && !creature.Removed && Board.Contains(creature)
                && Card(id).Effects.Any(effect => effect.Kind == EffectKind.BeamMeUp);
        }
        if (permission.Flashback)
        {
            return permission.Source is null && permission.Land is null && counterX == 1
                && FlashbackPermission(id)?.Target == permission.Target;
        }
        if (!_inOwnTurn || permission.Target.CardId != id || !IsCurrentGraveyardTarget(permission.Target))
        {
            return false;
        }
        if (permission.Source is not { } source)
        {
            return permission.Land is null && _milledCards?.Contains(permission.Target) == true;
        }
        if (GraveyardGrant(source) is not { } grant || grant.GraveyardSacrificeLand != (permission.Land is not null)
            || permission.Land is { } land && (!land.Land || land.Removed || !Board.Contains(land)))
        {
            return false;
        }

        var card = Card(id);
        if (!card.IsPermanent || card.IsLand)
        {
            return false;
        }

        // A permanent with X uses the same declared amount as the ordinary graveyard cast.
        double manaValue = Driver is TableGame.Seat && TableGame.IsCounterDamageSource(card)
            ? (long)card.CounterDamage!.ManaPerX * counterX : card.ManaValue;
        return counterX >= 0 && manaValue <= int.MaxValue
            && (grant.GraveyardMaximumManaValue is not int maximum || manaValue <= maximum);
    }

    private void CastFromGraveyard()
    {
        if (!_inOwnTurn || Graveyard.Count == 0)
        {
            return;
        }
        foreach (var source in Board.ToArray())
        {
            if (GraveyardGrant(source) is null)
            {
                continue;
            }
            if (Driver is TableGame.Seat { Game.StackPilot: { UseCardModels: true } stack } seat
                && !stack.PrepareActivation(seat))
            {
                return;
            }
            if (Driver.Finished || Policy.PassOnOptionalActions || GraveyardGrant(source) is not { } grant)
            {
                continue;
            }

            Permanent? land = null;
            if (grant.GraveyardSacrificeLand)
            {
                // A land may tap first, but cannot be sacrificed twice.
                land = Board.Find(static p => p.Land && p.Tapped) ?? Board.Find(static p => p.Land);
                if (land is null)
                {
                    continue;
                }
            }
            foreach (int id in Graveyard.ToArray())
            {
                Cast(id, graveyardCost: new GraveyardCastCost(CurrentGraveyardTarget(id), source, land));
                // Being countered still consumes this turn's permission.
                if (source.LastGraveyardCastTurn == Driver.Turn || Driver.Finished)
                {
                    break;
                }
            }
        }
    }
}
