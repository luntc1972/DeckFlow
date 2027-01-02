using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishPlayer
{
    internal sealed partial class Permanent
    {
        internal int ClassLevel { get; set; } = 1;
    }

    private void ActivateLevels()
    {
        if (!_inOwnTurn)
        {
            return;
        }
        var seat = Driver as TableGame.Seat;
        var pilot = seat?.Game.StackPilot;
        foreach (var source in Board.ToArray())
        {
            foreach (var level in source.Card.Effects)
            {
                if (level.Kind != EffectKind.GainLevel || source.ClassLevel + 1 != level.Amount)
                {
                    continue;
                }
                if (pilot is not null)
                {
                    if (!pilot.PrepareActivation(seat!) || !pilot.ActivateLevel(seat!, source, level))
                    {
                        break;
                    }
                }
                else if (PayLevel(source, level, spend: true))
                {
                    ResolveLevel(source, level.Amount);
                }
                else
                {
                    break;
                }
            }
        }
    }

    internal bool PayLevel(Permanent source, Effect level, bool spend) =>
        !Driver.Finished && _inOwnTurn && !source.Removed && !source.Land && Board.Contains(source)
        && source.ClassLevel + 1 == level.Amount && level.LevelCost is { } cost && source.Card.Effects.Contains(level)
        && Mana.Pay(cost, spend: spend, reserve: Policy.TableReserve());

    internal void ResolveLevel(Permanent source, int level)
    {
        if (!source.Removed && Board.Contains(source) && source.ClassLevel + 1 == level)
        {
            source.ClassLevel = level;
            FireSourceEvent(source, Trigger.ClassLevel);
        }
    }
}
