using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>One ordered policy choice. The signed cost is paid when the ability goes on the stack.</summary>
internal sealed record GoldfishLoyaltyMode(string Line, int Cost, GoldfishLoyaltyMode.Action Kind,
    int Count = 0, int Discard = 0, ManaColor Colors = ManaColor.None, string? Subtype = null,
    int Power = 0, int Toughness = 0, int KeepLoyalty = 0, int? MaxHand = null, int LineIndex = -1,
    GoldfishLoyaltyMode.Requirement Require = GoldfishLoyaltyMode.Requirement.None, bool TeamCounters = false)
{
    internal GoldfishTokenType? Token { get; init; }
    internal GoldfishCardFilter? Find { get; init; }
    internal int? MaximumManaValue { get; init; }
    internal GoldfishCardFilter? Target { get; init; }
    internal GoldfishCardFilter? CounterIf { get; init; }

    internal bool AcceptsCard(GoldfishCard card) =>
        Find?.Matches(card) == true && (MaximumManaValue is not int limit || card.ManaValue <= limit);

    internal enum Requirement
    {
        None,
        Creature,
        InstantOrSorceryInHand,
        LibraryMatch,
        OtherPermanentOfColor,
    }

    internal enum Action
    {
        AddMana,
        DrawDiscard,
        CreateProwessToken,
        DrawAndGrantStorm,
        GrantDamageOnCast,
        GrantDrawOnCast,
        SurveilToHand,
        Draw,
        CreateCreatureToken,
        CreateToken,
        Scry,
        CopyNextInstantOrSorcery,
        SearchLibrary,
        Untap,
        DamageThenDrawIfColor,
        ReduceInstantSorceryCost,
    }

    internal bool MatchesLine(string raw)
    {
        const string StormReminder = " (Whenever you cast an instant or sorcery spell, copy it for each spell cast before it this turn.)";
        string printed = Normalize(raw);
        return printed == Line
            || (Kind == Action.DrawAndGrantStorm && printed == Line + StormReminder)
            || (Kind == Action.CreateToken && printed.StartsWith(Line + " (", StringComparison.Ordinal)
                && printed.EndsWith(')') && GoldfishCardProfiler.RuleLine(printed) == Line);
    }

    internal static string Normalize(string line) =>
        GoldfishReadingReader.NormalizeLine(line).Replace('−', '-').Replace('–', '-');

    internal static bool IsCostLine(string line)
    {
        string normalized = Normalize(line);
        int colon = normalized.IndexOf(':');
        if (colon <= 0)
        {
            return false;
        }

        var cost = normalized.AsSpan(0, colon);
        if (cost[0] is '+' or '-')
        {
            cost = cost[1..];
        }
        return cost is "X" || !cost.IsEmpty && !cost.ContainsAnyExceptInRange('0', '9');
    }
}
