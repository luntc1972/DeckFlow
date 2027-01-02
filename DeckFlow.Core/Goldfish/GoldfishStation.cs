using System.Text.RegularExpressions;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Goldfish.GoldfishCardProfiler;

namespace DeckFlow.Core.Goldfish;

/// <summary>Models Spacecraft charge requirements and the pilot's choices for adding counters.</summary>
internal static class GoldfishStation
{
    private static readonly Regex Tier = Pattern(@"^(?<charge>[0-9]{1,3})\+\s*\|\s*(?<text>.*)$");
    private static readonly Regex Charge = Pattern(
        @"^(?:you may )?put (?<count>[0-9]{1,3}|a|an|one|two|three|four|five|six|seven|eight|nine|ten) charge counters? on (?<target>.+?)$");
    private static readonly Regex Entry = Pattern(
        @"\bspacecraft you control enter(?: the battlefield)? with (?<count>[0-9]{1,3}|one|two|three|four|five|six|seven|eight|nine|ten) additional charge counters?\b");
    private static readonly Regex Boost = Pattern(
        @"\bstations spacecraft\b[^.\n]*\bas though (?:his|her|their|its) power were (?<factor>doubled|tripled)\b");

    /// <summary>Reads a charge threshold prefix and returns the text it qualifies.</summary>
    internal static bool TryTier(string line, out int charge, out string text)
    {
        Match match = Tier.Match(line);
        charge = match.Success ? GoldfishOracle.Count(match.Groups["charge"].Value) : 0;
        text = match.Groups["text"].Value;
        return match.Success;
    }

    /// <summary>Builds the charge and creature-tier profile of a Spacecraft.</summary>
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

    /// <summary>Reads how many charge counters the supported ability places on its own Spacecraft.</summary>
    internal static int SelfCharge(string text, string cardName, out int readEnd)
    {
        Match match = Charge.Match(text);
        string target = match.Groups["target"].Value;
        int amount = target.StartsWith("this ", StringComparison.OrdinalIgnoreCase)
            || target.Equals(cardName, StringComparison.OrdinalIgnoreCase)
            || target.Equals(GoldfishOracle.ShortName(cardName), StringComparison.OrdinalIgnoreCase)
            ? GoldfishOracle.Count(match.Groups["count"].Value) : 0;
        readEnd = amount > 0 ? match.Index + match.Length : 0;
        return amount;
    }

    /// <summary>Determines the charge counters added as a Spacecraft enters.</summary>
    internal static int EntryCharge(string text)
    {
        Match match = Entry.Match(text);
        return match.Success ? GoldfishOracle.Count(match.Groups["count"].Value) : 0;
    }

    /// <summary>Recognizes a multiplier that applies to charge counters.</summary>
    internal static int Multiplier(string text) => Boost.Match(text).Groups["factor"].Value.ToLowerInvariant() switch
    {
        "doubled" => 2,
        "tripled" => 3,
        _ => 1,
    };

    internal static bool IsSpacecraft(GoldfishCard card) =>
        card.Station is not null || (card.Types & GoldfishCard.CardType.Spacecraft) != 0;

    /// <summary>Applies the Spacecraft's charge counters as it enters the battlefield.</summary>
    internal static void AddEntryCharge(GoldfishPlayer player, GoldfishPlayer.Permanent ship, int deployed = 0)
    {
        ship.Charge = IsSpacecraft(ship.Card)
            ? EntryCharge(player, ship.Card, deployed)
            : player.CounterAmount(ship.Card, deployed);
        player.RecordCounterPlacement(ship, ship.Charge);
    }

    /// <summary>Determines the charge counters added as a Spacecraft enters.</summary>
    internal static int EntryCharge(GoldfishPlayer player, GoldfishCard card, int extraCharge = 0)
    {
        int charge = card.SpacecraftEntryCharge + extraCharge;
        foreach (var source in player.Board)
        {
            charge += source.Card.SpacecraftEntryCharge;
        }

        return player.CounterAmount(card, charge);
    }

    /// <summary>Estimates a Spacecraft's threat from its modeled combat potential.</summary>
    internal static int Threat(GoldfishPlayer.Permanent permanent) =>
        permanent.Power - (permanent.Card.Station is not null && !permanent.Creature ? 1 : 0);

    /// <summary>Spends eligible creature taps to station Spacecraft in the current phase.</summary>
    /// <returns>Whether a station ability used the stack and returned priority to the active player.</returns>
    internal static bool Play(GoldfishPlayer player, bool beforeCombat)
    {
        bool resolved = false;
        while (true)
        {
            GoldfishPlayer.Permanent? bestShip = null;
            GoldfishPlayer.Permanent? bestCrew = null;
            int bestNeeded = int.MaxValue;
            int bestRawCharge = 0;
            foreach (var ship in player.Board)
            {
                if (ship.Card.Station is not { } station)
                {
                    continue;
                }

                int needed = NextTier(ship, station) - ship.Charge;
                if (!PrefersShip(ship, needed, bestShip, bestNeeded, player.Policy.BreakTiesBySlot))
                {
                    continue;
                }

                var crew = ChooseCrew(player, ship, station, needed, beforeCombat, out int rawCharge);
                if (crew is not null)
                {
                    bestShip = ship;
                    bestCrew = crew;
                    bestNeeded = needed;
                    bestRawCharge = rawCharge;
                }
            }

            if (bestShip is null || bestCrew is null)
            {
                return resolved;
            }

            if (player.Driver is TableGame.Seat { Game.StackPilot: { } pilot } seat)
            {
                if (!pilot.Station(seat, bestShip, bestCrew))
                {
                    return resolved;
                }
                resolved = true;
                // The battlefield may have changed while players had priority.
                continue;
            }

            player.Tap(bestCrew);
            player.AddCharge(bestShip, bestRawCharge);
        }
    }

    /// <summary>Selects a Spacecraft that can benefit from receiving charge counters.</summary>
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
            if (PrefersShip(ship, needed, best, bestNeeded, player.Policy.BreakTiesBySlot))
            {
                best = ship;
                bestNeeded = needed;
            }
        }

        return best;
    }

    /// <summary>Compares the candidate Spacecraft with the current choice for adding charge.</summary>
    private static bool PrefersShip(GoldfishPlayer.Permanent ship, int needed,
        GoldfishPlayer.Permanent? best, int bestNeeded, bool breakTiesBySlot) =>
        needed > 0 && (needed < bestNeeded || (needed == bestNeeded && best is not null
            && (ship.Power > best.Power || (ship.Power == best.Power
                && (breakTiesBySlot ? ship.Id.CompareTo(best.Id)
                    : StringComparer.OrdinalIgnoreCase.Compare(ship.Card.Name, best.Card.Name)) < 0))));

    /// <summary>Checks whether the pilot currently has an eligible charge action.</summary>
    internal static bool CanAddCharge(GoldfishPlayer player) =>
        player.Board.Any(ship => ship.Card.Station is { } station && NextTier(ship, station) > ship.Charge
            && player.Board.Any(crew => CrewPower(player, ship, crew) > 0));

    /// <summary>Determines the next supported threshold above the Spacecraft's current charge.</summary>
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

    /// <summary>Carries the creature and charge result considered for a station action.</summary>
    private readonly record struct CrewChoice(GoldfishPlayer.Permanent? Crew, int RawCharge, int Charge, bool CanAttack);

    /// <summary>Chooses an eligible creature to tap while accounting for its possible attack.</summary>
    private static GoldfishPlayer.Permanent? ChooseCrew(GoldfishPlayer player, GoldfishPlayer.Permanent ship,
        StationProfile station, int needed, bool beforeCombat, out int bestRawCharge)
    {
        int supplied = 0;
        if (beforeCombat && station.CreatureTier > ship.Charge)
        {
            foreach (var crew in player.Board)
            {
                int rawCharge = RawCharge(crew, CrewPower(player, ship, crew));
                supplied += player.CounterAmount(ship.Card, rawCharge, crew.Card.TapCounterBonus);
            }
        }

        CrewChoice best = default;
        bool anyCrewSuffices = false;
        CrewChoice bonus = default;
        Cost? reserve = null;
        bool reserveChecked = false;
        foreach (var crew in player.Board)
        {
            int power = CrewPower(player, ship, crew);
            bool freeTap = power > 0 && player.TapIsFree(crew);
            if (power == 0)
            {
                continue;
            }

            if (!freeTap)
            {
                if (!reserveChecked)
                {
                    reserve = player.Policy.TableReserve();
                    reserveChecked = true;
                }

                if (!player.Policy.CanTapWithReserve([crew.Id], reserve))
                {
                    continue;
                }
            }

            bool canAttack = beforeCombat && !freeTap && player.CanDeclareAttacker(crew);
            if (canAttack && !(station.CreatureTier > ship.Charge && ship.Charge + supplied >= station.CreatureTier)
                && 2L * power >= ship.Power)
            {
                continue;
            }

            int rawCharge = RawCharge(crew, power);
            int charge = rawCharge;
            if (player.HasCounterRules)
            {
                charge = player.CounterAmount(ship.Card, rawCharge, crew.Card.TapCounterBonus);
                anyCrewSuffices |= charge >= needed;
                if (crew.Card.TapCounterBonus > 0 && !anyCrewSuffices
                    && (bonus.Crew is null || (bonus.CanAttack && !canAttack)
                        || (bonus.CanAttack == canAttack && charge > bonus.Charge)))
                {
                    bonus = new CrewChoice(crew, rawCharge, charge, canAttack);
                }
            }

            if (best.Crew is null || (best.CanAttack && !canAttack)
                || (best.CanAttack == canAttack && (best.Charge >= needed
                    ? charge >= needed && charge < best.Charge
                    : charge > best.Charge)))
            {
                best = new CrewChoice(crew, rawCharge, charge, canAttack);
            }
        }

        if (bonus.Crew is not null && !anyCrewSuffices && best.CanAttack == bonus.CanAttack)
        {
            best = bonus;
        }

        bestRawCharge = best.RawCharge;
        return best.Crew;
    }

    /// <summary>Computes the effective charge contribution of the creature being tapped.</summary>
    private static int CrewPower(GoldfishPlayer player, GoldfishPlayer.Permanent ship, GoldfishPlayer.Permanent crew) =>
        CanTapForStation(ship, crew) ? Math.Max(0, GoldfishEffects.Power(player, crew)) : 0;

    /// <summary>Apply the crew’s station-specific multiplier before counter replacements.</summary>
    internal static int RawCharge(GoldfishPlayer.Permanent crew, int power) =>
        Math.Max(0, power) * crew.Card.StationMultiplier;

    /// <summary>Zero power and summoning sickness do not prevent a creature from paying the station cost.</summary>
    internal static bool CanTapForStation(GoldfishPlayer.Permanent ship, GoldfishPlayer.Permanent crew) =>
        crew != ship && crew.Creature && !crew.Tapped;
}
