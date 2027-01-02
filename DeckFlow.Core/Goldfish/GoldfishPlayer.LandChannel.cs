using System.Text.RegularExpressions;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishPlayer
{
    private int _lastChannelTurn = -1;
    private static readonly Regex ChannelIndestructible = new(
        @"^(?!.*\b(?:have|has|gain|gains|lose|loses)\b)(?:[^.:]*,\s*)?indestructible(?=,|\.?$)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    internal sealed record ChannelChoice(int CardId, GoldfishLandChannel Ability, TableGame.Seat Controller, Permanent Target);

    // Policy uses one channel per turn, preferring the highest mana value among legal opposing targets.
    private void ChannelLand()
    {
        if (Driver is not TableGame.Seat seat || _lastChannelTurn == Driver.Turn || Driver.Finished
            || !seat.MainPhase || seat.Loss is not null || !Hand.Exists(id => Card(id).LandChannel is not null))
        {
            return;
        }
        var stack = seat.Game.StackPilot;
        if (stack is not null && !stack.PrepareActivation(seat))
        {
            return;
        }

        foreach (int id in Hand)
        {
            if (Card(id).LandChannel is not { } ability)
            {
                continue;
            }

            var cost = ChannelCost(ability);
            if (!Mana.Pay(cost, spend: false))
            {
                continue;
            }

            ChannelChoice? best = null;
            foreach (var rival in seat.Game.Seats)
            {
                if (rival == seat || rival.Loss is not null)
                {
                    continue;
                }
                foreach (var piece in rival.Player.Board)
                {
                    if ((best is null || piece.Card.ManaValue > best.Target.Card.ManaValue)
                        && LegalChannelTarget(Card(id), ability, rival, piece)
                        && (!ability.Destroy || CanDestroy(rival.Player, piece)))
                    {
                        best = new ChannelChoice(id, ability, rival, piece);
                    }
                }
            }
            if (best is null)
            {
                continue;
            }

            if (stack is not null)
            {
                stack.ActivateChannel(seat, best);
            }
            else
            {
                PayChannel(best, cost);
                if (!Driver.Finished)
                {
                    ResolveChannel(best);
                }
            }
            return;
        }
    }

    private bool LegalChannelTarget(GoldfishCard source, GoldfishLandChannel ability, TableGame.Seat controller, Permanent target)
    {
        // The automatic policy prefers opponents. Only the destroy clause requires an opponent.
        bool opposing = controller != Driver;
        return (opposing || !ability.Destroy) && controller.Loss is null && !target.Removed && controller.Player.Board.Contains(target)
            && ability.Matches(target) && (!opposing || !TableProtection.IsActive(controller.Player, target))
            && GoldfishCounterEngineCards.CanTargetFromHand(source, target, opposing);
    }

    private Cost ChannelCost(GoldfishLandChannel ability) => ability.Cost with
    {
        Generic = Math.Max(0, ability.Cost.Generic - Board.Count(p => p.Creature && !p.Removed && p.Card.IsLegendary)),
    };

    internal bool CanPayChannel(ChannelChoice choice, out Cost cost)
    {
        cost = ChannelCost(choice.Ability);
        return !Driver.Finished && Hand.Contains(choice.CardId) && Card(choice.CardId).LandChannel == choice.Ability
            && LegalChannelTarget(Card(choice.CardId), choice.Ability, choice.Controller, choice.Target)
            && Mana.Pay(cost, spend: false);
    }

    internal void PayChannel(ChannelChoice choice, Cost cost)
    {
        if (!Mana.Pay(cost))
        {
            throw new InvalidOperationException("A preflighted channel payment became unavailable.");
        }
        _lastChannelTurn = Driver.Turn;
        DiscardCard(choice.CardId);
    }

    private static bool CanDestroy(GoldfishPlayer owner, Permanent target)
    {
        if (TableProtection.IsIndestructible(owner, target))
        {
            return false;
        }
        string oracle = target.Card.OracleText;
        if (!oracle.Contains("indestructible", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        // A list of keywords granted to other permanents does not protect the source.
        foreach (string line in oracle.Split('\n'))
        {
            string text = GoldfishCardProfiler.RuleLine(line);
            if (target.Card.Station is not null && GoldfishStation.TryTier(text, out int tier, out string ability))
            {
                if (target.Charge < tier)
                {
                    continue;
                }
                text = ability;
            }
            if (ChannelIndestructible.IsMatch(text))
            {
                return false;
            }
        }
        return true;
    }

    internal bool ResolveChannel(ChannelChoice choice)
    {
        var target = choice.Target;
        var controller = choice.Controller;
        if (!LegalChannelTarget(Card(choice.CardId), choice.Ability, controller, target))
        {
            return false;
        }

        var owner = controller.Player;
        if (!choice.Ability.Destroy)
        {
            owner.ReturnToHand(target);
            return true;
        }

        if (CanDestroy(owner, target))
        {
            owner.Remove(target);
        }
        // The search is not conditional on successful destruction. The former controller
        // chooses to search whenever a land with a basic land type remains in the library.
        if (choice.Ability.OfferLandSearch && controller.Loss is null && !Driver.Finished)
        {
            int replacement = owner.ChooseHighestValueCard(owner.Library.ToArray(), card => card.IsLand && card.LandTypes != ManaColor.None);
            if (replacement >= 0)
            {
                var search = owner.CaptureLibrarySearch();
                owner.SetAside(owner.Library.IndexOf(replacement));
                owner.Shuffle();
                owner.EnterLand(replacement);
                search?.Resolve();
            }
        }
        return true;
    }
}
