namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishPlayer
{
    internal bool CannotCastSpells { get; private set; }
    internal bool SuppressRivalSpells { get; private set; }

    // A response during cleanup creates another cleanup step. Grants expire again.
    internal void ExpireCleanupGrants()
    {
        ExpirePlayerEffects();
        foreach (var piece in Board)
        {
            piece.ClearTemporaryGrants();
        }
        if (_phased is not null)
        {
            foreach (var piece in _phased)
            {
                piece.ClearTemporaryGrants();
            }
        }
    }

    private void ExpirePlayerEffects()
    {
        _hexproofUntilEndOfTurn = false;
        CannotCastSpells = false;
        SuppressRivalSpells = false;
    }

    // Seat choice travels with the announced spell and any copy. Promising a gift does not target.
    private bool SelectResponsePlayer(GoldfishSpellResponse response, int id, out int? seat)
    {
        seat = null;
        if (response.Promise)
        {
            if (Driver is GoldfishGame game)
            {
                int index = Array.FindIndex(game.Rivals, rival => rival.Alive);
                seat = index < 0 ? null : index;
            }
            else
            {
                seat = LiveRivals().FirstOrDefault()?.Position;
            }
        }
        if (!response.TargetsPlayer)
        {
            return true;
        }

        // The card being cast will no longer be in hand when the instruction resolves.
        int remaining = Hand.Count - (Hand.Contains(id) ? 1 : 0);
        bool preferSelf = response.PreferSelfForDescend && DescendShortfall > 0 && remaining >= response.Count;
        if (Driver is TableGame.Seat owner)
        {
            if (preferSelf && owner.Game.CanTargetPlayer(owner, owner))
            {
                seat = owner.Position;
            }
            else
            {
                seat = LiveRivals().Where(rival => owner.Game.CanTargetPlayer(owner, rival))
                    .MaxBy(rival => rival.Player.Hand.Count)?.Position;
            }
            return seat.HasValue;
        }

        // Solo rivals have no modeled hands. Only a self-discard advances that simulation.
        return preferSelf;
    }

    private bool LegalResponsePlayer(int? seat) =>
        Driver is TableGame.Seat owner
            ? seat is int index && owner.Game.CanTargetPlayer(owner, owner.Game.Seats[index])
            : seat is null;

    private void ResolveSpellResponse(GoldfishSpellResponse response, int? seat)
    {
        switch (response.Effect)
        {
            case SpellResponseEffect.ProtectPlayerAndPermanents:
                if (seat is int index && Driver is TableGame.Seat owner && owner.Game.Seats[index] is { Loss: null } recipient)
                {
                    recipient.Player.Draw(1);
                }
                // The promise still applies if the recipient has left the game.
                _hexproofUntilEndOfTurn = true;
                TableProtection.Grant(this, indestructible: seat.HasValue);
                break;
            case SpellResponseEffect.OpponentsCannotCast:
                if (Driver is GoldfishGame)
                {
                    SuppressRivalSpells = true;
                }
                foreach (var opponent in LiveRivals())
                {
                    opponent.Player.CannotCastSpells = true;
                }
                break;
            case SpellResponseEffect.TargetPlayerDiscards:
                if (LegalResponsePlayer(seat))
                {
                    var player = Driver is TableGame.Seat caster ? caster.Game.Seats[seat!.Value].Player : this;
                    player.DiscardCards(response.Count);
                    // The only supported policy declines the optional copy, even with an empty hand.
                }
                break;
        }
    }
}
