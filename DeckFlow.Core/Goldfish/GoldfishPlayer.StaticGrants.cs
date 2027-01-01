using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishPlayer
{
    private int _lastFlashResponseTurn = -1;

    internal bool SpellsUncounterable() =>
        Board.Exists(static piece => !piece.Removed && !piece.Land && piece.Card.ProtectsSpells);

    // Each applicable source adds one trigger, even when the entrant is both legendary and an artifact.
    private int EntryTriggerCount(Permanent? entering)
    {
        // A pooled artifact has no permanent object. Modal land backs do not inherit the front's legend status.
        if (!_models.HasAdditionalEntryTriggers || entering is { Artifact: false }
            && (!entering.Card.IsLegendary || entering.Land && !entering.Card.IsLand))
        {
            return 1;
        }

        int triggers = 1;
        foreach (var source in Board)
        {
            if (!source.Land && !source.Removed)
            {
                triggers += source.Card.AdditionalEntryTriggers;
            }
        }
        return triggers;
    }

    // The one-response limit belongs to play policy. A cast still needs permission and full payment.
    internal bool TryFlashPermanent()
    {
        if (!_models.HasFlashGrants || _lastFlashResponseTurn == Driver.Turn || Driver.Finished)
        {
            return false;
        }

        bool unrestricted = Board.Exists(static piece => !piece.Land && !piece.Removed && piece.Card.GrantsFlash);
        if (!unrestricted && !Board.Exists(static piece => !piece.Land && !piece.Removed && piece.Card.GrantsRestrictedFlash))
        {
            return false;
        }

        foreach (int id in Hand)
        {
            var response = Card(id);
            if (!response.IsPermanent || response.IsLand || !response.CastingCost.IsPayable || response.CastingCost.HasX
                || (!unrestricted && !response.IsLegendary && !response.Types.HasFlag(CardType.Artifact))
                || !MayCast(id) || !Mana.Pay(CostToPay(id, out int tax), tax, unavailable: [id],
                    effectLife: GoldfishPolicy.LifeLoss(this, id)))
            {
                continue;
            }

            _lastFlashResponseTurn = Driver.Turn;
            return Cast(id);
        }
        return false;
    }
}
