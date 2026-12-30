using System.Runtime.CompilerServices;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using Permanent = DeckFlow.Core.Goldfish.GoldfishPlayer.Permanent;

namespace DeckFlow.Core.Goldfish;

internal static class TableProtection
{
    private const string HeroicOracle = "Permanents you control gain hexproof and indestructible until end of turn.";
    private static readonly ConditionalWeakTable<Permanent, ProtectedTurn> Interventions = new();

    internal static bool IsExactHeroicIntervention(GoldfishCard card) =>
        card.Name == "Heroic Intervention" && card.Types.HasFlag(CardType.Instant)
        && card.OracleText.Trim() == HeroicOracle;

    internal static void Grant(GoldfishPlayer player)
    {
        foreach (Permanent permanent in player.Board)
        {
            Interventions.GetValue(permanent, static _ => new ProtectedTurn()).Turn = player.Driver.Turn;
        }
    }

    internal static bool IsActive(GoldfishPlayer player, Permanent permanent) =>
        Interventions.TryGetValue(permanent, out var granted) && granted.Turn == player.Driver.Turn;

    internal static bool IsIndestructible(GoldfishPlayer player, Permanent permanent) =>
        permanent.TemporaryIndestructible || IsActive(player, permanent);

    private sealed class ProtectedTurn
    {
        internal int Turn { get; set; }
    }
}

internal sealed partial class TableGame
{
    private static bool IsExactHeroicIntervention(GoldfishCard card) => TableProtection.IsExactHeroicIntervention(card);

    private bool TryHeroicIntervention(Seat owner, Permanent target, TableRemoval.Interaction incoming)
    {
        var player = owner.Player;
        if (Finished || owner.Loss is not null || target.Removed || incoming.Kind != TableRemoval.Kind.Targeted
            || !player.Board.Contains(target) || TableProtection.IsActive(player, target))
        {
            return false;
        }

        foreach (int id in player.Hand)
        {
            if (!IsExactHeroicIntervention(player.Card(id))
                || !player.Mana.Pay(player.CostToPay(id, out int tax), tax))
            {
                continue;
            }

            // Apply protection before the cast scope releases opposing cast triggers.
            using var castScope = player.Driver.DeferCastTriggers();
            if (!player.Cast(id) || Finished || owner.Loss is not null)
            {
                return false;
            }

            TableProtection.Grant(player);
            return TableProtection.IsActive(player, target);
        }

        return false;
    }
}
