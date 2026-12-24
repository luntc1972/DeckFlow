using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Goldfish.GoldfishStatistics;

namespace DeckFlow.Core.Goldfish;

internal static class GoldfishEffects
{
    private static GoldfishCard Token { get; } = new() { Name = "Creature token", IsCreature = true };

    internal static void Apply(GoldfishPlayer player, GoldfishCard card, Trigger trigger, GoldfishPlayer.Permanent? source, int damage = 0, bool free = false)
    {
        foreach (Effect effect in card.Effects)
        {
            if (!Matches(effect.Trigger, trigger) || player.Game.Finished
                || (source?.Charge ?? 0) < effect.MinimumCharge || (free && effect.AmountFromX))
            {
                continue;
            }

            switch (effect.Kind)
            {
                case EffectKind.RevealTop:
                    player.RevealTop();
                    break;
                case EffectKind.Draw:
                    player.Draw(effect.AmountFromDamage ? damage : effect.Amount);
                    break;
                case EffectKind.Charge:
                    if (source is not null)
                    {
                        source.Charge += effect.Amount;
                    }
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
                        if (permanent.Creature && PumpApplies(effect, permanent, source))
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

    internal static bool Matches(Trigger ability, Trigger trigger) =>
        ability == trigger || (ability == Trigger.EntersOrAttacks && trigger is Trigger.Resolution or Trigger.SelfAttack);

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
                    && permanent.Charge >= effect.MinimumCharge && PumpApplies(effect, attacker, permanent))
                {
                    power += effect.Amount;
                }
            }
        }

        return power;
    }

    private static bool PumpApplies(Effect effect, GoldfishPlayer.Permanent creature, GoldfishPlayer.Permanent? source) =>
        (!effect.ExcludesSource || creature != source)
        && (!effect.SpacecraftOnly || (creature.Creature && creature.Card.Types.HasFlag(CardType.Spacecraft)));
}
