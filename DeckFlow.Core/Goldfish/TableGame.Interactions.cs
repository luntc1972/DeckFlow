using static DeckFlow.Core.Goldfish.GoldfishCard;
using Permanent = DeckFlow.Core.Goldfish.GoldfishPlayer.Permanent;

namespace DeckFlow.Core.Goldfish;

/// <summary>Resolves supported responding spells and alternate removal destinations in a four-seat game.</summary>
internal sealed partial class TableGame
{
    private GoldfishPlayer? _returnSpellCaster;

    /// <summary>Resolve the rest of the instructions even when the legal target cannot be countered.</summary>
    internal static void ApplyCounterRider(Seat caster, GoldfishPlayer player, GoldfishCard answer, GoldfishCard spell)
    {
        var response = TableCounterspell.Response(answer);
        if (response?.ProliferateAtMost is int limit && spell.ManaValue <= limit)
        {
            player.Proliferate();
        }
        if (response is { ControllerTreasures: > 0 } && caster.Loss is null)
        {
            caster.Player.MakeTokens(GoldfishTokenType.Treasure, response.ControllerTreasures);
        }
        if (response?.ControllerToken is { } token && caster.Loss is null)
        {
            token.Create(caster.Player);
        }
    }

    /// <summary>Preserves the command-zone choice when the answered card was a commander.</summary>
    internal static void FinishAnsweredSpell(GoldfishPlayer player, int id, bool returnToHand = false)
    {
        if (player.Driver is Seat seat && seat.Game._returnSpellCaster == player)
        {
            seat.Game._returnSpellCaster = null;
            returnToHand = true;
        }
        if (player.ExileOnStackExit(id))
        {
            return;
        }
        if (returnToHand)
        {
            if (id >= player.CommanderCount)
            {
                player.PutIntoHand(id);
            }
            return;
        }

        player.RecordGraveyardCard(id);
    }

    private (Seat Defender, Seat Attacker, HashSet<Permanent> Creatures)? _attackWindow;

    internal void ResolveAttackEntry(GoldfishPlayer player, GoldfishCardRule rule)
    {
        if (_attackWindow is { } window && window.Attacker.Player == player
            && player.ResolveAttackEntry(rule, window.Defender.Loss is null) is { } entrant)
        {
            window.Creatures.Add(entrant);
        }
    }

    /// <summary>Keep one registered combat set during attack triggers and the ensuing responses.</summary>
    internal static bool AnswerAttackingCreatures(Seat defender, Seat attacker, HashSet<Permanent> attackers,
        List<GoldfishPlayer.AttackEntry>? entries = null)
    {
        var game = defender.Game;
        if (attacker.Loss is not null || game.Finished)
        {
            return false;
        }
        game._attackWindow = (defender, attacker, attackers);
        try
        {
            if (entries is not null)
            {
                foreach (var entry in entries)
                {
                    if (game.StackPilot is { } stack)
                    {
                        stack.CaptureAbility(attacker.Player, entry.Source, entry.Rule);
                    }
                    else if (!game.Finished && attacker.Loss is null)
                    {
                        game.ResolveAttackEntry(attacker.Player, entry.Rule);
                    }
                }
            }
            if (game.StackPilot is { } pilot)
            {
                return pilot.PassPriority(GoldfishStackPilot.TurnStep.DeclareAttackers);
            }

            // Each answer is paid and announced through ordinary casting, so it may be countered.
            var player = defender.Player;
            int attempts = player.Hand.Count;
            int id;
            while (attempts-- > 0 && (id = game.DefenseCard(defender)) >= 0)
            {
                if (!player.Mana.Pay(player.CostToPay(id, out int tax), tax))
                {
                    break;
                }
                player.Cast(id);
                if (player.Hand.Contains(id))
                {
                    break;
                }
            }
            return true;
        }
        finally
        {
            game._attackWindow = null;
        }
    }

    internal int DefenseCard(Seat seat)
    {
        if (_attackWindow is not { } window || seat != window.Defender || seat.ProtectedUntilUntap
            || seat.Loss is not null || window.Attacker.Loss is not null || Finished)
        {
            return -1;
        }
        bool hasAttacker = false;
        foreach (var piece in window.Attacker.Player.Board)
        {
            if (piece.Creature && window.Creatures.Contains(piece))
            {
                hasAttacker = true;
                break;
            }
        }
        if (!hasAttacker)
        {
            return -1;
        }

        var player = seat.Player;
        foreach (int id in player.Hand)
        {
            if (player.Card(id).CombatResponse && player.MayCast(id)
                && player.Mana.Pay(player.CostToPay(id, out int tax), tax, spend: false))
            {
                return id;
            }
        }
        return -1;
    }

    internal void ReturnAttackers()
    {
        if (_attackWindow is not { } window)
        {
            return;
        }
        var player = window.Attacker.Player;
        foreach (var creature in window.Creatures)
        {
            if (creature.Creature && !creature.Removed && player.Board.Contains(creature))
            {
                player.ReturnToHand(creature);
            }
        }
    }

    /// <summary>Sets aside the board until the controller's next untap without death or entry triggers.</summary>
    internal void ProtectUntilUntap(Seat owner)
    {
        owner.ProtectedUntilUntap = true;
        owner.Player.PhaseOutAll();
    }

    /// <summary>Resolves a counter and a phasing instruction on a legal creature.</summary>
    internal void SlipCreature(Seat owner, Permanent creature, int counters = 1, Seat? caster = null)
    {
        if (owner.Game == this && creature.Creature && !creature.Removed && owner.Player.Board.Contains(creature))
        {
            GoldfishEffects.AddPowerCounters(owner.Player, creature, counters, counterPlacer: caster?.Player);
            owner.Player.PhaseOut(creature);
        }
    }

    /// <summary>Returns the same objects before untap, without firing entry triggers.</summary>
    internal static void ReturnPhasedCreatures(Seat active)
    {
        active.ProtectedUntilUntap = false;
        active.Player.PhaseIn();
    }

    /// <summary>Shuffle even if a token disappears or a commander returns to the command zone.</summary>
    internal static void ShuffleIntoLibrary(GoldfishPlayer owner, Permanent permanent)
    {
        owner.RemoveFromBoard(permanent);
        if (permanent.Id >= owner.CommanderCount)
        {
            owner.PutOnTop(permanent.Id);
        }
        owner.Shuffle();
    }

    internal static void PutTopPermanentIntoPlay(GoldfishPlayer owner)
    {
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
