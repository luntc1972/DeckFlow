using System.Text.RegularExpressions;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using Permanent = DeckFlow.Core.Goldfish.GoldfishPlayer.Permanent;
using Seat = DeckFlow.Core.Goldfish.TableGame.Seat;

namespace DeckFlow.Core.Goldfish;

internal static class TableRemoval
{
    private static readonly Regex Targeting = new(
        @"^\s*(destroy|exile) target (creature|artifact|enchantment|planeswalker|nonland permanent|permanent)( you don't control)?\.?\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex CreatureSweep = new(
        @"^\s*(destroy|exile) all creatures\.?(?:\s+they can't be regenerated\.)?\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    internal enum Kind { None, Unsupported, Creature, Artifact, Enchantment, Planeswalker, NonlandPermanent, Permanent, Sweep }

    internal readonly record struct Target(Seat? Owner, Permanent? Permanent, bool Exile)
    {
        internal void Resolve()
        {
            if (Owner is not { Loss: null } owner || Permanent is not { Removed: false } permanent)
            {
                return;
            }

            if (Exile)
            {
                owner.Player.RemoveFromBoard(permanent);
            }
            else
            {
                owner.Player.Remove(permanent);
            }
        }
    }

    internal static Kind Profile(string text, bool spell, bool targeted, bool sweeper)
    {
        if (!spell)
        {
            return Kind.None;
        }

        if (sweeper && CreatureSweep.IsMatch(text))
        {
            return Kind.Sweep;
        }

        Match match = Targeting.Match(text);
        if (match.Success)
        {
            return match.Groups[2].Value.ToLowerInvariant() switch
            {
                "creature" => Kind.Creature,
                "artifact" => Kind.Artifact,
                "enchantment" => Kind.Enchantment,
                "planeswalker" => Kind.Planeswalker,
                "nonland permanent" => Kind.NonlandPermanent,
                _ => Kind.Permanent,
            };
        }

        return targeted || sweeper || text.Contains("destroy target ", StringComparison.OrdinalIgnoreCase)
            || text.Contains("exile target ", StringComparison.OrdinalIgnoreCase) ? Kind.Unsupported : Kind.None;
    }

    internal static Target Find(TableGame game, Seat caster, GoldfishCard spell)
    {
        if (spell.TableRemovalKind <= Kind.Unsupported)
        {
            return default;
        }

        Target best = default;
        int bestThreat = int.MinValue;
        int start = Array.IndexOf(game.Order, caster.Position);
        for (int offset = 1; offset < TableGame.SeatCount; offset++)
        {
            Seat opponent = game.Seats[game.Order[(start + offset) % TableGame.SeatCount]];
            if (opponent.Loss is not null)
            {
                continue;
            }

            int threat = TableGame.Threat(opponent);
            if (threat <= bestThreat)
            {
                continue;
            }

            Permanent? target = null;
            int bestTargetThreat = int.MinValue;
            foreach (Permanent permanent in opponent.Player.Board)
            {
                if (!Legal(spell.TableRemovalKind, permanent))
                {
                    continue;
                }

                int targetThreat = GoldfishPolicy.Threat(permanent.Card);
                if (permanent.Creature)
                {
                    targetThreat += 3 * (GoldfishEffects.Power(opponent.Player, permanent) - permanent.Card.Power);
                }
                if (permanent.Id >= 0 && permanent.Id < opponent.Player.CommanderCount)
                {
                    targetThreat += 5;
                }

                if (targetThreat > bestTargetThreat)
                {
                    target = permanent;
                    bestTargetThreat = targetThreat;
                }
            }

            if (target is not null)
            {
                best = new Target(opponent, target, spell.TableExile);
                bestThreat = threat;
            }
        }

        return best;
    }

    private static bool Legal(Kind kind, Permanent target) => kind switch
    {
        Kind.Creature => target.Creature,
        Kind.Artifact => target.Card.Types.HasFlag(CardType.Artifact),
        Kind.Enchantment => target.Card.Types.HasFlag(CardType.Enchantment),
        Kind.Planeswalker => target.Card.TablePlaneswalker,
        Kind.NonlandPermanent => !target.Land,
        Kind.Permanent => true,
        _ => false,
    };
}
