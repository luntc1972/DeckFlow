using System.Globalization;
using System.Text.RegularExpressions;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Goldfish.GoldfishCardProfiler;

namespace DeckFlow.Core.Goldfish;

internal static class GoldfishOracle
{
    private const string Number = @"(?:[0-9]{1,3}|a|an|one|two|three|four|five|six|seven|eight|nine|ten|X)";
    private const string ToBattlefield = @"onto the battlefield(?<tapped> tapped)?";

    private static readonly Regex LibrarySearch = Pattern(
        @"^\s*(?:you may )?search your library(?: and/or graveyard)? for (?<query>[^\n]{1,120}?(?:\bcards?| or less|\bcard named [^\n]{1,100}?(?=,\s*(?:reveal|put)\b))),[^.\n]{0,40}?\bput\s+(?<put>[^.\n]{1,160})");
    private static readonly Regex RampQuery = Pattern(
        $@"^(?:up to )?(?<count>{Number}) (?:(?<basic>basic )?land|(?<types>(?:Plains|Island|Swamp|Mountain|Forest)(?:(?:, (?:or )?| or )(?:Plains|Island|Swamp|Mountain|Forest))*)) cards?$");
    private static readonly Regex RampBattlefield = Pattern(
        $@"^(?:it|them|that card|(?<count>{Number}) of them|(?<count>{Number})) {ToBattlefield}(?<hand> and (?:the other|the rest) into your hand)?(?:,? then shuffle)?$");
    private static readonly Regex TutorQuery = Pattern(
        @"^an? (?:(?<type>(?:creature|artifact|enchantment|instant|sorcery|land|aura|equipment|spacecraft)(?:(?:,? or |, )(?:creature|artifact|enchantment|instant|sorcery|land|aura|equipment|spacecraft)){0,7}) )?card(?: with mana value (?<maximum>[0-9]{1,3}|X) or less)?$");
    private static readonly Regex NamedOrBasic = Pattern(
        @"^(?:(?<basic>a basic land card)(?: or )?)?(?:a card named (?<name>[^\n]{1,100}))?$");
    private static readonly Regex RevealTop = Pattern(
        @"^reveal the top card of your library\. You may cast that card without paying its mana cost if that spell's mana value is equal to or less than the number of differently named lands you control\. If it's a land card, you may put it onto the battlefield tapped\. If that card is still on top of your library, draw a card\.$");

    private static readonly Regex TutorDestination = Pattern(
        $@"^(?:it|that card) (?<where>into your hand|on top(?: of your library)?|{ToBattlefield})(?:,? then shuffle)?$");
    private static readonly Regex Draw = Pattern($@"^(?:you may )?draw (?<count>{Number}) cards?\b");
    private static readonly Regex Treasure = Pattern($@"^(?:you may )?create (?<count>{Number}) Treasure tokens?\b");
    private static readonly Regex Tokens = Pattern(
        $@"^(?:you may )?create (?<count>{Number}) (?<power>[0-9]{{1,3}})/[0-9]{{1,3}} [^.\n]{{0,90}}\bcreature tokens?\b");
    private static readonly Regex Drain = Pattern(
        $@"(?:^each opponent loses (?<count>{Number}) life\b|\bdeals? (?<count>{Number}) damage to each opponent\b)");
    private static readonly Regex Pump = Pattern(
        @"^(?<other>other )?(?:[a-z ,]{1,80}(?:, | and | or ))?(?<ship>spacecraft creatures)(?:(?:, | and | or )[a-z ,]{1,80})? you control get \+(?<power>[0-9]{1,3}|X)/[+-]?[0-9X]{1,3}(?<temporary> until end of turn)?");

    private static readonly Regex TeamPump = Pattern(
        @"^(?<other>other )?creatures you control get \+(?<power>[0-9]{1,3}|X)/[+-]?[0-9X]{1,3}(?<temporary> until end of turn)?");
    private static readonly Regex DamageDraw = Pattern(@"^(?:you may )?draw that many cards\b");

    internal static readonly Regex ActionBoundary = Pattern(
        @"\.\s*|,?\s+(?:then|and)\s+(?=(?:draw|create|put)\b)");
    private static readonly Regex CounterPump = Pattern(
        $@"^put (?<count>{Number}) \+1/\+1 counters? on each creature you control\b");

    private static readonly Regex TriggerPrefix = Pattern(
        @"^(?:[^—:\n]{1,70}\s*—\s*)?(?<prefix>when(?:ever)? |at )(?<condition>[^\n]{1,160}?),\s*(?<effect>[^\n]{1,1000})$");
    private static readonly Regex Entry = Pattern(
        @"^(?:this [a-z ]{1,24}|[^,]{1,80}) enters(?: the battlefield)?$");
    private static readonly Regex Attack = Pattern(
        @"^(?:this [a-z ]{1,24}|[^,]{1,80}) attacks$");
    private static readonly Regex TriggeredOrActivated = Pattern(
        @"^(?:when\b|whenever\b|at\b|landfall\b)|^[^:.]{1,100}:");

    internal static (int Battlefield, int Hand, bool Tapped, bool BasicsOnly, ManaColor Types) LandRamp(Match search)
    {
        Match query = RampQuery.Match(search.Groups["query"].Value);
        Match place = RampBattlefield.Match(search.Groups["put"].Value);
        if (!query.Success || !place.Success)
        {
            return default;
        }

        int total = Count(query.Groups["count"].Value);
        int battlefield = place.Groups["count"].Success ? Count(place.Groups["count"].Value) : total;
        return (battlefield, place.Groups["hand"].Success ? total - battlefield : 0,
            place.Groups["tapped"].Success, query.Groups["basic"].Success, LandTypes(query.Groups["types"].Value));
    }

    internal static ManaColor LandTypes(string text)
    {
        ManaColor types = ManaColor.None;
        foreach (string word in text.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries))
        {
            types |= word.ToLowerInvariant() switch
            {
                "plains" => ManaColor.White,
                "island" => ManaColor.Blue,
                "swamp" => ManaColor.Black,
                "mountain" => ManaColor.Red,
                "forest" => ManaColor.Green,
                _ => ManaColor.None,
            };
        }

        return types;
    }

    internal static bool SearchesXLands(Match search, bool hasXCost) =>
        hasXCost && IsX(RampQuery.Match(search.Groups["query"].Value), "count");

    internal static Tutor? Search(Match search, Trigger timing, int charge)
    {
        Match query = TutorQuery.Match(search.Groups["query"].Value);
        Match special = NamedOrBasic.Match(search.Groups["query"].Value);
        Match place = TutorDestination.Match(search.Groups["put"].Value);
        bool basic = special.Groups["basic"].Success;
        string? name = special.Groups["name"].Success ? special.Groups["name"].Value : null;
        if ((!query.Success && !basic && name is null) || !place.Success)
        {
            return null;
        }

        string destination = place.Groups["where"].Value.ToLowerInvariant();
        string cap = query.Groups["maximum"].Value;
        int? maximum = cap.Length == 0 ? null : cap.Equals("X", StringComparison.OrdinalIgnoreCase) ? 0 : Count(cap);
        return new Tutor(Types(query.Groups["type"].Value), maximum, destination switch
        {
            "into your hand" => Destination.Hand,
            "on top" or "on top of your library" => Destination.LibraryTop,
            _ => Destination.Battlefield,
        }, place.Groups["tapped"].Success)
        {
            BasicLand = basic,
            CardName = name,
            Trigger = timing,
            MinimumCharge = charge,
        };
    }

    internal static (Match Match, Trigger Timing, int Charge, int LineIndex) FindSearch(
        IEnumerable<(Trigger Timing, string Text, int Charge, int LineIndex)> abilities)
    {
        foreach (var (timing, text, charge, lineIndex) in abilities)
        {
            if (timing is Trigger.Resolution or Trigger.EntersOrAttacks)
            {
                Match search = LibrarySearch.Match(text);
                if (search.Success)
                {
                    return (search, timing, charge, lineIndex);
                }
            }
        }

        return (Match.Empty, Trigger.Resolution, 0, -1);
    }

    internal static IReadOnlyList<Effect> Effects(
        IEnumerable<(Trigger Timing, string Text, int Charge, int LineIndex)> abilities,
        string cardName, bool hasXCost, out IReadOnlyList<int> lineIndexes,
        out Dictionary<int, List<(int Start, int End)>> reads)
    {
        var effects = new List<Effect>();
        var indexes = new List<int>();
        reads = new();
        foreach (var (timing, text, charge, lineIndex) in abilities)
        {
            if (timing == Trigger.EntersOrAttacks && RevealTop.IsMatch(text))
            {
                effects.Add(new Effect(EffectKind.RevealTop, timing, 0) { MinimumCharge = charge });
                indexes.Add(lineIndex);
                reads.Add(lineIndex, [(0, text.Length)]);
                continue;
            }

            int first = effects.Count;
            int offset = 0;
            var spans = new List<(int Start, int End)>();
            foreach (string instruction in ActionBoundary.Split(text))
            {
                string action = instruction.Trim();
                if (action.Length == 0)
                {
                    continue;
                }

                int start = text.IndexOf(action, offset, StringComparison.Ordinal);
                offset = start + action.Length;
                int length = AddEffect(effects, timing, action, cardName, hasXCost);
                if (length > 0)
                {
                    spans.Add((start, start + length));
                }
            }

            if (effects.Count > first)
            {
                reads.Add(lineIndex, spans);
                indexes.AddRange(Enumerable.Repeat(lineIndex, effects.Count - first));
            }

            for (int i = first; charge > 0 && i < effects.Count; i++)
            {
                effects[i] = effects[i] with { MinimumCharge = charge };
            }
        }

        lineIndexes = indexes.AsReadOnly();
        return effects.AsReadOnly();
    }

    internal static IEnumerable<(Trigger Timing, string Text, int Charge, int LineIndex)> Abilities(
        IReadOnlyList<string> lines, string cardName, bool spacecraft)
    {
        int charge = 0;
        for (int lineIndex = 0; lineIndex < lines.Count; lineIndex++)
        {
            string line = lines[lineIndex];
            string ability = line;
            if (spacecraft && GoldfishStation.TryTier(line, out int threshold, out string tierText))
            {
                charge = threshold;
                ability = tierText;
            }

            Match trigger = TriggerPrefix.Match(ability);
            if (!trigger.Success && TriggeredOrActivated.IsMatch(ability))
            {
                continue;
            }

            Trigger? timing = trigger.Success
                ? GetTrigger(trigger.Groups["prefix"].Value, trigger.Groups["condition"].Value, cardName)
                : Trigger.Resolution;
            if (timing is not null)
            {
                yield return (timing.Value, trigger.Success ? trigger.Groups["effect"].Value : ability, charge, lineIndex);
            }
        }
    }

    private static int AddEffect(List<Effect> effects, Trigger timing, string text, string cardName, bool hasXCost)
    {
        Match draw = Draw.Match(text);
        Match treasure = Treasure.Match(text);
        int readEnd = treasure.Length;
        if (treasure.Success)
        {
            effects.Add(new Effect(EffectKind.Treasure, timing, Count(treasure.Groups["count"].Value)) { AmountFromX = hasXCost && IsX(treasure, "count") });
        }

        Match tokens = Tokens.Match(text);
        Match drain = Drain.Match(text);
        Match pump = Pump.Match(text);
        if (!pump.Success)
        {
            pump = TeamPump.Match(text);
        }

        if (timing == Trigger.CombatDamage)
        {
            Match damageDraw = DamageDraw.Match(text);
            if (damageDraw.Success)
            {
                effects.Add(new Effect(EffectKind.Draw, timing, 0) { AmountFromDamage = true });
            }
            else if (draw.Success)
            {
                effects.Add(new Effect(EffectKind.Draw, timing, Count(draw.Groups["count"].Value)));
            }

            return Math.Max(readEnd, Math.Max(damageDraw.Length, draw.Length));
        }

        int charge = GoldfishStation.SelfCharge(text, cardName, out int chargeEnd);
        if (charge > 0)
        {
            effects.Add(new Effect(EffectKind.Charge, timing, charge));
        }
        Match counters = CounterPump.Match(text);
        if (draw.Success)
        {
            effects.Add(new Effect(EffectKind.Draw, timing, Count(draw.Groups["count"].Value)) { AmountFromX = hasXCost && IsX(draw, "count") });
        }

        if (tokens.Success)
        {
            effects.Add(new Effect(EffectKind.Tokens, timing, Count(tokens.Groups["count"].Value),
                TokenPower: Count(tokens.Groups["power"].Value))
            { AmountFromX = hasXCost && IsX(tokens, "count") });
        }

        if (drain.Success)
        {
            effects.Add(new Effect(EffectKind.OpponentLifeLoss, timing, Count(drain.Groups["count"].Value)) { AmountFromX = hasXCost && IsX(drain, "count") });
        }

        if (counters.Success)
        {
            effects.Add(new Effect(EffectKind.TeamPump, timing, Count(counters.Groups["count"].Value)) { AmountFromX = hasXCost && IsX(counters, "count") });
        }

        if (pump.Success)
        {
            bool temporary = pump.Groups["temporary"].Success;
            // An untriggered, lasting anthem only applies while its source is in play.
            Trigger pumpTiming = timing == Trigger.Resolution && !temporary ? Trigger.Continuous : timing;
            effects.Add(new Effect(EffectKind.TeamPump, pumpTiming, Count(pump.Groups["power"].Value),
                UntilEndOfTurn: temporary)
            { ExcludesSource = pump.Groups["other"].Success, SpacecraftOnly = pump.Groups["ship"].Success, AmountFromX = hasXCost && IsX(pump, "power") });
        }

        return Math.Max(Math.Max(Math.Max(readEnd, chargeEnd), Math.Max(draw.Length, tokens.Length)),
            Math.Max(Math.Max(drain.Index + drain.Length, counters.Length), pump.Length));
    }

    private static Trigger? GetTrigger(string prefix, string condition, string cardName)
    {
        condition = condition.ToLowerInvariant();
        if (prefix.Equals("at ", StringComparison.OrdinalIgnoreCase))
        {
            return condition switch
            {
                "the beginning of your upkeep" or "the beginning of each upkeep" => Trigger.TurnStart,
                "the beginning of combat on your turn" or "the beginning of each combat" => Trigger.CombatStart,
                "the beginning of your end step" or "the beginning of each end step" => Trigger.EndStep,
                _ => null,
            };
        }

        string subject = cardName.ToLowerInvariant().Split(" // ")[0];
        string shortName = subject.Split(',')[0];
        bool self = condition.StartsWith(subject + " ", StringComparison.Ordinal)
            || condition.StartsWith(shortName + " ", StringComparison.Ordinal)
            || condition.StartsWith("this ", StringComparison.Ordinal);
        if (self && (condition.EndsWith(" enters or attacks", StringComparison.Ordinal)
            || condition.EndsWith(" enters the battlefield or attacks", StringComparison.Ordinal)))
        {
            return Trigger.EntersOrAttacks;
        }

        if (self && Entry.IsMatch(condition))
        {
            return Trigger.Resolution;
        }

        if (self && condition.EndsWith(" deals combat damage to a player", StringComparison.Ordinal))
        {
            return Trigger.CombatDamage;
        }

        if (self && Attack.IsMatch(condition))
        {
            return Trigger.SelfAttack;
        }

        return condition switch
        {
            "you attack" or "one or more creatures you control attack" or "a creature you control attacks" => Trigger.TeamAttack,
            "you cast a spell" => Trigger.SpellCast,
            "you cast an instant or sorcery spell" => Trigger.InstantOrSorceryCast,
            "you cast a noncreature spell" => Trigger.NoncreatureCast,
            "a land enters the battlefield under your control" or "a land you control enters" => Trigger.Landfall,
            _ => null,
        };
    }

    internal static CardType Types(string text)
    {
        CardType types = CardType.None;
        foreach (string word in text.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries))
        {
            types |= word.ToLowerInvariant() switch
            {
                "creature" => CardType.Creature,
                "artifact" => CardType.Artifact,
                "enchantment" => CardType.Enchantment,
                "instant" => CardType.Instant,
                "sorcery" => CardType.Sorcery,
                "land" => CardType.Land,
                "spacecraft" => CardType.Spacecraft,
                "aura" => CardType.Aura,
                "equipment" => CardType.Equipment,
                _ => CardType.None,
            };
        }

        return types;
    }

    private static bool IsX(Match match, string group) =>
        match.Groups[group].Value.Equals("X", StringComparison.OrdinalIgnoreCase);

    internal static int Count(string text) => text.ToLowerInvariant() switch
    {
        "a" or "an" or "one" => 1,
        "two" or "x" => 2,
        "three" => 3,
        "four" => 4,
        "five" => 5,
        "six" => 6,
        "seven" => 7,
        "eight" => 8,
        "nine" => 9,
        "ten" => 10,
        _ => int.Parse(text, CultureInfo.InvariantCulture),
    };
}
