using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishPlayer
{
    internal bool HasChargeOutput => _models.HasChargeOutput;

    internal bool HasTurnHexproof(Permanent target)
    {
        if (!_models.HasTurnHexproof || !_inOwnTurn || target.Removed)
        {
            return false;
        }
        foreach (var source in Board)
        {
            if (!source.Removed && (target == source || target.Creature)
                && Grants(source, EffectKind.HexproofDuringYourTurn))
            {
                return true;
            }
        }
        return false;
    }

    internal static bool Grants(Permanent source, EffectKind kind)
    {
        foreach (Effect effect in source.Card.Effects)
        {
            if (effect.Kind == kind && source.IsActive(effect))
            {
                return true;
            }
        }
        return false;
    }

    internal sealed record GraveyardCastCost(Permanent Source, Permanent Land);

    private void CastFromGraveyard()
    {
        if (!_inOwnTurn || Graveyard.Count == 0 || !Board.Exists(static p => p.Land))
        {
            return;
        }
        foreach (var source in Board.ToArray())
        {
            if (source.Removed || source.LastGraveyardCastTurn == Driver.Turn || !Grants(source, EffectKind.CastFromGraveyard))
            {
                continue;
            }
            if (Driver is TableGame.Seat { Game.StackPilot: { UseCardModels: true } stack } seat
                && !stack.PrepareActivation(seat))
            {
                return;
            }
            if (Driver.Finished || Policy.PassOnOptionalActions || source.Removed || source.LastGraveyardCastTurn == Driver.Turn
                || !Grants(source, EffectKind.CastFromGraveyard))
            {
                continue;
            }

            // A land may tap for the mana portion, but may never be sacrificed twice.
            var land = Board.Find(static p => p.Land && p.Tapped) ?? Board.Find(static p => p.Land);
            if (land is null)
            {
                return;
            }
            foreach (int id in Graveyard.ToArray())
            {
                var card = Card(id);
                if (card.IsLand || !card.IsPermanent || !MayCast(id))
                {
                    continue;
                }
                Cast(id, graveyardCost: new GraveyardCastCost(source, land));
                // Being countered still consumes this turn's permission.
                if (source.LastGraveyardCastTurn == Driver.Turn || Driver.Finished)
                {
                    break;
                }
            }
        }
    }
}
