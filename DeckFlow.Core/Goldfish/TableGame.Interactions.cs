using static DeckFlow.Core.Goldfish.GoldfishCard;
using Permanent = DeckFlow.Core.Goldfish.GoldfishPlayer.Permanent;

namespace DeckFlow.Core.Goldfish;

/// <summary>Resolves supported responding spells and alternate removal destinations in a four-seat game.</summary>
internal sealed partial class TableGame
{
    private List<(Seat Owner, Permanent Card)>? _slippedCreatures;
    private GoldfishPlayer? _gambitCaster;

    /// <summary>Reports only the modes used by the interaction policy.</summary>
    internal static string? InteractionModel(string name) => name switch
    {
        "Chaos Warp" => "Shuffles the chosen permanent into its owner's library and reveals a possible replacement.",
        "Aetherize" => "The defending seat may pay to return all declared attackers to hand.",
        "Rapid Hybridization" => "Destroys the target and gives its controller a green 3/3 Frog Lizard.",
        "Reject Imperfection" => "Counters a spell and proliferates for mana value three or less.",
        "Reverse the Polarity" => "Uses the counter mode against a single pending spell.",
        "Serum Snare" => "Bounces a nonland permanent and proliferates for mana value three or less.",
        "Untimely Malfunction" => "Uses the destroy-artifact mode.",
        "Slip Out the Back" => "Puts a power counter on an opposing creature and phases it out.",
        "Bilbo's Gambit" => "Returns a pending spell to hand without promising the optional gift.",
        _ => null,
    };

    /// <summary>Handles additional instructions of a successfully paid response.</summary>
    internal static void ApplyCounterRider(Seat caster, GoldfishPlayer player, GoldfishCard answer, GoldfishCard spell)
    {
        if (answer.Name == "Reject Imperfection" && spell.ManaValue <= 3)
        {
            player.Proliferate();
        }
        else if (answer.Name == "Bilbo's Gambit")
        {
            caster.Game._gambitCaster = caster.Player;
        }
    }

    /// <summary>Preserves the command-zone choice when the answered card was a commander.</summary>
    internal static void FinishAnsweredSpell(GoldfishPlayer player, int id)
    {
        if (player.Driver is Seat seat && seat.Game._gambitCaster == player)
        {
            seat.Game._gambitCaster = null;
            if (id >= player.CommanderCount)
            {
                player.Hand.Add(id);
            }
            return;
        }

        player.RecordGraveyardCard(id);
    }

    /// <summary>Returns attackers after attack triggers but before blockers are assigned.</summary>
    internal static void AnswerAttackingCreatures(Seat defender, Seat attacker, List<Permanent> declared)
    {
        if (declared.Count == 0 || attacker.Loss is not null || defender.Loss is not null)
        {
            return;
        }

        var player = defender.Player;
        foreach (int id in player.Hand)
        {
            if (player.Card(id).Name == "Teferi's Protection" && player.MayCast(id)
                && player.Mana.Pay(player.CostToPay(id, out int protectionTax), protectionTax))
            {
                player.TakeFromOrigin(id);
                player.Resolve(id);
                declared.Clear();
                return;
            }
            if (player.Card(id).Name != "Aetherize" || !player.MayCast(id)
                || !player.Mana.Pay(player.CostToPay(id, out int tax), tax))
            {
                continue;
            }

            player.TakeFromOrigin(id);
            player.Resolve(id);
            foreach (var creature in declared)
            {
                if (!creature.Removed && attacker.Player.Board.Contains(creature))
                {
                    attacker.Player.ReturnToHand(creature);
                }
            }
            declared.Clear();
            return;
        }
    }

    /// <summary>Sets aside the board until the controller's next untap without death or entry triggers.</summary>
    internal void ProtectUntilUntap(Seat owner)
    {
        owner.ProtectedUntilUntap = true;
        foreach (var permanent in owner.Player.Board)
        {
            (_slippedCreatures ??= []).Add((owner, permanent));
        }
        owner.Player.Board.Clear();
    }

    /// <summary>Phases out a creature without treating the change as a death or departure.</summary>
    internal void SlipCreature(Seat owner, Permanent creature)
    {
        GoldfishEffects.AddPowerCounters(owner.Player, creature, 1);
        if (owner.Player.Board.Remove(creature))
        {
            (_slippedCreatures ??= []).Add((owner, creature));
            foreach (var gear in creature.AttachedEquipment)
            {
                if (owner.Player.Board.Remove(gear))
                {
                    _slippedCreatures.Add((owner, gear));
                }
            }
        }
    }

    internal void ClearPhasedEffects(Seat owner)
    {
        if (_slippedCreatures is null)
        {
            return;
        }
        foreach (var phased in _slippedCreatures)
        {
            if (phased.Owner == owner)
            {
                phased.Card.ClearTemporaryEffects();
            }
        }
    }

    /// <summary>Returns phased permanents before their controller untaps without firing entry triggers.</summary>
    internal static void ReturnPhasedCreatures(Seat active)
    {
        active.ProtectedUntilUntap = false;
        if (active.Game._slippedCreatures is not { Count: > 0 } phased)
        {
            return;
        }

        for (int i = phased.Count - 1; i >= 0; i--)
        {
            if (phased[i].Owner == active)
            {
                active.Player.Board.Add(phased[i].Card);
                phased.RemoveAt(i);
            }
        }
    }

    /// <summary>Chaos Warp shuffles even if a token disappears or a commander returns to the command zone.</summary>
    internal static void WarpPermanent(GoldfishPlayer owner, Permanent permanent)
    {
        owner.RemoveFromBoard(permanent);
        if (permanent.Id >= owner.CommanderCount)
        {
            owner.PutOnTop(permanent.Id);
        }
        owner.Shuffle();
        int id = owner.TopCard;
        if (id < 0)
        {
            return;
        }

        var revealed = owner.Card(id);
        if (revealed.IsLand || revealed.IsPermanent)
        {
            owner.RemoveTop();
            if (revealed.IsLand)
            {
                owner.EnterLand(id);
            }
            else
            {
                owner.Resolve(id);
            }
        }
        else
        {
            owner.RecordSlotAccess(id);
        }
    }
}
