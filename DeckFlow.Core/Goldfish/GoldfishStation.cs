using System.Text.RegularExpressions;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Goldfish.GoldfishCardProfiler;

namespace DeckFlow.Core.Goldfish;

internal static class GoldfishStation
{
    private static readonly Regex Tier = Pattern(@"^(?<charge>[0-9]{1,3})\+\s*\|\s*(?<text>.*)$");
    private static readonly Regex Charge = Pattern(
        @"^(?:you may )?put (?<count>[0-9]{1,3}|a|an|one|two|three|four|five|six|seven|eight|nine|ten) charge counters? on (?<target>.+?)$");
    private static readonly Regex Entry = Pattern(
        @"\bspacecraft you control enter(?: the battlefield)? with (?<count>[0-9]{1,3}|one|two|three|four|five|six|seven|eight|nine|ten) additional charge counters?\b");
    private static readonly Regex Boost = Pattern(
        @"\bstations spacecraft\b[^.\n]*\bas though (?:his|her|their|its) power were (?<factor>doubled|tripled)\b");

    internal static bool TryTier(string line, out int charge, out string text)
    {
        Match match = Tier.Match(line);
        charge = match.Success ? GoldfishOracle.Count(match.Groups["charge"].Value) : 0;
        text = match.Groups["text"].Value;
        return match.Success;
    }

    internal static StationProfile Profile(string text, int? power)
    {
        var tiers = new List<int>();
        foreach (string line in text.Split('\n'))
        {
            if (TryTier(line.Trim(), out int charge, out _))
            {
                tiers.Add(charge);
            }
        }

        return new StationProfile(tiers.AsReadOnly(), power.HasValue && tiers.Count > 0 ? tiers.Max() : null);
    }

    internal static int SelfCharge(string text, string cardName, out int readEnd)
    {
        Match match = Charge.Match(text);
        string target = match.Groups["target"].Value;
        int amount = target.StartsWith("this ", StringComparison.OrdinalIgnoreCase)
            || target.Equals(cardName, StringComparison.OrdinalIgnoreCase)
            || target.Equals(cardName.Split(',')[0], StringComparison.OrdinalIgnoreCase)
            ? GoldfishOracle.Count(match.Groups["count"].Value) : 0;
        readEnd = amount > 0 ? match.Index + match.Length : 0;
        return amount;
    }

    internal static int EntryCharge(string text)
    {
        Match match = Entry.Match(text);
        return match.Success ? GoldfishOracle.Count(match.Groups["count"].Value) : 0;
    }

    internal static int Multiplier(string text) => Boost.Match(text).Groups["factor"].Value.ToLowerInvariant() switch
    {
        "doubled" => 2,
        "tripled" => 3,
        _ => 1,
    };

    internal static void AddEntryCharge(GoldfishPlayer player, GoldfishPlayer.Permanent ship)
    {
        if (ship.Card.Station is not null)
        {
            ship.Charge += EntryCharge(player, ship.Card);
        }
    }

    internal static int EntryCharge(GoldfishPlayer player, GoldfishCard card)
    {
        int charge = card.SpacecraftEntryCharge;
        foreach (var source in player.Board)
        {
            charge += source.Card.SpacecraftEntryCharge;
        }

        return charge;
    }

    internal static int Threat(GoldfishPlayer.Permanent permanent) =>
        permanent.Power - (permanent.Card.Station is not null && !permanent.Creature ? 1 : 0);

    internal static void Play(GoldfishPlayer player, bool beforeCombat)
    {
        while (true)
        {
            GoldfishPlayer.Permanent? bestShip = null;
            GoldfishPlayer.Permanent? bestCrew = null;
            int bestNeeded = int.MaxValue;
            int bestCharge = 0;
            foreach (var ship in player.Board)
            {
                if (ship.Card.Station is not { } station)
                {
                    continue;
                }

                int needed = NextTier(ship, station) - ship.Charge;
                if (!PrefersShip(ship, needed, bestShip, bestNeeded))
                {
                    continue;
                }

                var crew = ChooseCrew(player, ship, station, needed, beforeCombat, out int charge);
                if (crew is not null)
                {
                    bestShip = ship;
                    bestCrew = crew;
                    bestNeeded = needed;
                    bestCharge = charge;
                }
            }

            if (bestShip is null || bestCrew is null)
            {
                return;
            }

            player.Tap(bestCrew);
            player.AddCharge(bestShip, bestCharge);
        }
    }

    internal static GoldfishPlayer.Permanent? ChooseChargeTarget(GoldfishPlayer player)
    {
        GoldfishPlayer.Permanent? best = null;
        int bestNeeded = int.MaxValue;
        foreach (var ship in player.Board)
        {
            if (ship.Card.Station is not { } station)
            {
                continue;
            }

            int needed = NextTier(ship, station) - ship.Charge;
            if (PrefersShip(ship, needed, best, bestNeeded))
            {
                best = ship;
                bestNeeded = needed;
            }
        }

        return best;
    }

    private static bool PrefersShip(GoldfishPlayer.Permanent ship, int needed,
        GoldfishPlayer.Permanent? best, int bestNeeded) =>
        needed > 0 && (needed < bestNeeded || (needed == bestNeeded && best is not null
            && (ship.Power > best.Power || (ship.Power == best.Power
                && StringComparer.OrdinalIgnoreCase.Compare(ship.Card.Name, best.Card.Name) < 0))));

    private static int NextTier(GoldfishPlayer.Permanent ship, StationProfile station)
    {
        int next = station.CreatureTier is int tier && tier > ship.Charge ? tier : 0;
        foreach (var effect in ship.Card.Effects)
        {
            if (effect.MinimumCharge > ship.Charge && (next == 0 || effect.MinimumCharge < next))
            {
                next = effect.MinimumCharge;
            }
        }

        return next;
    }

    private static GoldfishPlayer.Permanent? ChooseCrew(GoldfishPlayer player, GoldfishPlayer.Permanent ship,
        StationProfile station, int needed, bool beforeCombat, out int bestCharge)
    {
        int supplied = 0;
        if (beforeCombat && station.CreatureTier > ship.Charge)
        {
            foreach (var crew in player.Board)
            {
                supplied += CrewPower(player, ship, crew) * crew.Card.StationMultiplier;
            }
        }

        GoldfishPlayer.Permanent? best = null;
        bestCharge = 0;
        bool bestCanAttack = false;
        foreach (var crew in player.Board)
        {
            int power = CrewPower(player, ship, crew);
            bool freeTap = power > 0 && player.TapIsFree(crew);
            if (power == 0 || (!freeTap && !player.Policy.CanTapWithReserve([crew.Id])))
            {
                continue;
            }

            bool canAttack = beforeCombat && !freeTap && player.Ready(crew);
            if (canAttack && !(station.CreatureTier > ship.Charge && ship.Charge + supplied >= station.CreatureTier)
                && 2L * power >= ship.Power)
            {
                continue;
            }

            int charge = power * crew.Card.StationMultiplier;
            if (best is null || (bestCanAttack && !canAttack)
                || (bestCanAttack == canAttack && (bestCharge >= needed
                    ? charge >= needed && charge < bestCharge
                    : charge > bestCharge)))
            {
                best = crew;
                bestCharge = charge;
                bestCanAttack = canAttack;
            }
        }

        return best;
    }

    private static int CrewPower(GoldfishPlayer player, GoldfishPlayer.Permanent ship, GoldfishPlayer.Permanent crew) =>
        crew != ship && crew.Creature && !crew.Tapped ? Math.Max(0, GoldfishEffects.Power(player, crew)) : 0;
}
