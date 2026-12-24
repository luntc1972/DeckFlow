using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Goldfish.GoldfishStatistics;

namespace DeckFlow.Core.Goldfish;

internal static class GoldfishEffects
{
    private static GoldfishCard Token { get; } = new() { Name = "Creature token", IsCreature = true };

    internal static void Apply(GoldfishPlayer player, GoldfishCard card, Trigger trigger, GoldfishPlayer.Permanent? source)
    {
        foreach (Effect effect in card.Effects)
        {
            if (effect.Trigger != trigger || player.Game.Finished)
            {
                continue;
            }

            switch (effect.Kind)
            {
                case EffectKind.Draw:
                    player.Draw(effect.Amount);
                    break;
                case EffectKind.Tokens:
                    for (int i = 0; i < effect.Amount; i++)
                    {
                        player.Board.Add(new GoldfishPlayer.Permanent(Token, -1, player.Game.Turn, false, false, effect.TokenPower));
                    }
                    break;
                case EffectKind.Treasure:
                    player.Mana.Treasure += effect.Amount;
                    break;
                case EffectKind.OpponentLifeLoss:
                    foreach (GoldfishRival rival in player.Game.Rivals)
                    {
                        if (rival.Alive)
                        {
                            rival.Life -= effect.Amount;
                        }
                    }

                    player.Game.CheckOpponents(Outcome.Drain);
                    break;
                case EffectKind.TeamPump:
                    foreach (var permanent in player.Board)
                    {
                        if (permanent.Creature && (!effect.ExcludesSource || permanent != source))
                        {
                            if (effect.UntilEndOfTurn)
                            {
                                permanent.TemporaryPower += effect.Amount;
                            }
                            else
                            {
                                permanent.Power += effect.Amount;
                            }
                        }
                    }
                    break;
            }
        }
    }

    internal static int Power(GoldfishPlayer player, GoldfishPlayer.Permanent attacker)
    {
        int power = attacker.Power + attacker.TemporaryPower;
        foreach (var permanent in player.Board)
        {
            if (permanent.Land)
            {
                continue;
            }

            foreach (Effect effect in permanent.Card.Effects)
            {
                if (effect.Trigger == Trigger.Continuous && effect.Kind == EffectKind.TeamPump
                    && (!effect.ExcludesSource || permanent != attacker))
                {
                    power += effect.Amount;
                }
            }
        }

        return power;
    }
}
