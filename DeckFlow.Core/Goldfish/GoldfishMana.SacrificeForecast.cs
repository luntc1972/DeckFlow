using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishMana
{
    private static bool NeedsCreature(GoldfishCard card) =>
        card.SpellMode?.SacrificeCreature == true || card.Ritual?.SacrificeCreature == true;

    // Reserve actual creatures against the projected board. Tokens not yet on the battlefield
    // count only as creatures, never as additional mana or a new source of death triggers.
    private bool CanPayFollowup(Cost cost, int tax, Cost? reserve, int life, bool table, int floatingCount,
        ReadOnlySpan<int> unavailable, RitualSources? forecast, int tokens, ReadOnlySpan<int> pending, int excluded,
        IReadOnlyList<GoldfishPlayer.Permanent>? protectedPieces)
    {
        GoldfishPlayer.Permanent? reserved = null;
        bool forked = false;
        int length = excluded >= 0 ? 1 : pending.Length;
        for (int i = 0; i < length; i++)
        {
            var spell = player.Card(excluded >= 0 ? excluded : pending[i]);
            if (!NeedsCreature(spell))
            {
                continue;
            }

            if (reserved is not null)
            {
                // Never mutate the original branch. Multiple pending costs must be distinct.
                if (!forked)
                {
                    forecast = forecast!.Fork();
                    forked = true;
                }
                tokens += player.ForecastDeathTokens(reserved, forecast!.Sacrificed);
                if (AvailableTreasure(reserved, forecast))
                {
                    forecast.Treasure--;
                }
                forecast.Sacrifice(reserved);
                reserved = null;
            }

            reserved = spell.Ritual?.SacrificeCreature == true
                ? player.RitualSacrifice(forecast?.Sacrificed, protectedPieces)
                : player.LowestValueCreature(forecast?.Sacrificed, protectedPieces);
            // A creature created by these death listeners has mana value zero. A permanent
            // already on the board wins a tie in the actual lowest-value selection.
            if (tokens > 0 && (reserved is null || spell.SpellMode?.SacrificeCreature == true && reserved.Card.ManaValue > 0))
            {
                tokens--;
                reserved = null;
            }
            else if (reserved is null)
            {
                return false;
            }
        }
        return CanPayRitualPlanCost(cost, tax, reserve, life, table, floatingCount,
            unavailable, forecast, out _, reserved);
    }
}
