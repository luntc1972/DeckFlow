using System.Text.RegularExpressions;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Goldfish.GoldfishCardProfiler;

namespace DeckFlow.Core.Goldfish;

/// <summary>A land face's optional requirement to enter untapped.</summary>
/// <param name="Kind">The requirement to evaluate.</param>
/// <param name="Types">The basic land types that satisfy a typed requirement.</param>
/// <param name="Count">The number of lands or opponents required.</param>
/// <param name="Life">The optional life payment.</param>
internal readonly record struct GoldfishLandEntry(
    GoldfishLandEntryKind Kind, ManaColor Types = ManaColor.None, int Count = 0, int Life = 0)
{
    /// <summary>Basic land subtype names in the supported Oracle sentences.</summary>
    private const string BasicType = "(?:Plains|Island|Swamp|Mountain|Forest)";

    /// <summary>Reads an entry condition and its subject.</summary>
    private static readonly Regex TappedUnless = Pattern(@"^(?<subject>.+?) enters tapped unless (?<condition>.+)\.$");

    /// <summary>Reads an entry condition based on one or two subtypes in play.</summary>
    private static readonly Regex ControlsType = Pattern($@"^you control an? (?<types>{BasicType}(?: or an? {BasicType})?)$");

    /// <summary>Reads a plural subtype while capturing its singular name.</summary>
    private static readonly Regex ControlsThree = Pattern(@"^you control three or more other (?:(?<types>Plains)|(?<types>Island|Swamp|Mountain|Forest)s)$");

    /// <summary>Reads the types that may be revealed from hand.</summary>
    private static readonly Regex Reveal = Pattern(
        $@"^As this land enters, you may reveal an? (?<types>{BasicType} or {BasicType}) card from your hand\. If you don['’]t, this land enters tapped\.$");

    /// <summary>Reads an optional entry life payment and its subject.</summary>
    private static readonly Regex Payment = Pattern(
        @"^As (?<subject>.+?) enters, you may pay (?<life>[1-9][0-9]*) life\. If you don['’]t, (?:it|this land) enters tapped\.$");

    /// <summary>Reads the first supported entry requirement and its Oracle line from the land face alone.</summary>
    internal static (GoldfishLandEntry Entry, string? Line) Read(string text, string name)
    {
        foreach (string line in text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            Match match = TappedUnless.Match(line);
            if (match.Success)
            {
                string subject = match.Groups["subject"].Value;
                string condition = match.Groups["condition"].Value.ToLowerInvariant();
                if (condition == "you control a legendary creature" && IsLandSubject(subject, name))
                {
                    return (new(GoldfishLandEntryKind.LegendaryCreature), line);
                }

                if (subject.Equals("this land", StringComparison.OrdinalIgnoreCase))
                {
                    GoldfishLandEntry entry = ReadUnless(condition);
                    if (entry.Kind != GoldfishLandEntryKind.None)
                    {
                        return (entry, line);
                    }
                }
            }

            match = Reveal.Match(line);
            if (match.Success)
            {
                return (new(GoldfishLandEntryKind.RevealLand, GoldfishOracle.LandTypes(match.Groups["types"].Value)), line);
            }

            match = Payment.Match(line);
            if (match.Success && IsLandSubject(match.Groups["subject"].Value, name)
                && int.TryParse(match.Groups["life"].ValueSpan, out int life))
            {
                return (new(GoldfishLandEntryKind.PayLife, Life: life), line);
            }
        }

        return default;
    }

    /// <summary>Reads the supported conditions that follow “This land enters tapped unless”.</summary>
    private static GoldfishLandEntry ReadUnless(string condition)
    {
        Match match = ControlsType.Match(condition);
        if (match.Success)
        {
            return new(GoldfishLandEntryKind.AtLeastLands, GoldfishOracle.LandTypes(match.Groups["types"].Value), Count: 1);
        }

        match = ControlsThree.Match(condition);
        if (match.Success)
        {
            return new(GoldfishLandEntryKind.AtLeastLands, GoldfishOracle.LandTypes(match.Groups["types"].Value), Count: 3);
        }

        return condition switch
        {
            "you control two or more other lands" => new(GoldfishLandEntryKind.AtLeastLands, Count: 2),
            "you control two or fewer other lands" => new(GoldfishLandEntryKind.AtMostLands, Count: 2),
            "you control two or more basic lands" => new(GoldfishLandEntryKind.AtLeastBasicLands, Count: 2),
            "you control a basic land" => new(GoldfishLandEntryKind.AtLeastBasicLands, Count: 1),
            "you have two or more opponents" => new(GoldfishLandEntryKind.Opponents, Count: 2),
            "your opponents control eight or more lands" => new(GoldfishLandEntryKind.OpponentLands, Count: 8),
            _ => default,
        };
    }

    /// <summary>Checks whether the entry sentence refers to the land itself.</summary>
    private static bool IsLandSubject(string subject, string name) =>
        subject.Equals("this land", StringComparison.OrdinalIgnoreCase) || subject.Equals(name, StringComparison.OrdinalIgnoreCase);
}
