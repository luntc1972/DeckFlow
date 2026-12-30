using System.Globalization;
using System.Text.RegularExpressions;
using DeckFlow.Core.Manabase;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using ColorMask = DeckFlow.Core.Goldfish.GoldfishCard.ManaColor;

namespace DeckFlow.Core.Goldfish;

/// <summary>Converts printed mana symbols into costs the simulator can evaluate.</summary>
internal static class GoldfishCostParser
{
    private static readonly Regex Symbols = new(@"\G\{([A-Z0-9/]{1,12})\}", RegexOptions.Compiled);

    /// <summary>Parses generic, colored, hybrid, and life payments from a printed mana cost.</summary>
    internal static Cost Parse(string? printed)
    {
        if (string.IsNullOrWhiteSpace(printed))
        {
            return new Cost { IsPayable = false };
        }

        string normalized = ManaCostParser.NormalizeToBraced(printed).ToUpperInvariant();
        if (normalized == "0")
        {
            return new Cost();
        }

        var symbols = new List<Symbol>();
        bool hasX = normalized.Contains("{X}", StringComparison.Ordinal);
        int generic = 0;
        int life = 0;
        int end = 0;
        foreach (Match match in Symbols.Matches(normalized))
        {
            end += match.Length;
            string symbol = match.Groups[1].Value;
            if (int.TryParse(symbol, NumberStyles.None, CultureInfo.InvariantCulture, out int amount))
            {
                if (amount > int.MaxValue - generic)
                {
                    return new Cost { IsPayable = false, HasX = hasX };
                }

                generic += amount;
            }
            else if (symbol == "X")
            {
                continue;
            }
            else
            {
                string[] parts = symbol.Split('/');
                ColorMask colors = ColorMask.None;
                int alternative = 0;
                foreach (string part in parts)
                {
                    if (part == "2" && parts.Length == 2)
                    {
                        alternative = 2;
                    }
                    else if (part != "P" || parts.Length < 2)
                    {
                        ColorMask color = Color(part);
                        if (color == ColorMask.None)
                        {
                            return new Cost { IsPayable = false, HasX = hasX };
                        }

                        colors |= color;
                    }
                }

                if (colors == ColorMask.None)
                {
                    return new Cost { IsPayable = false, HasX = hasX };
                }

                if (parts[^1] == "P")
                {
                    life += 2;
                }
                else
                {
                    symbols.Add(new Symbol(colors, alternative));
                }
            }
        }

        return new Cost
        {
            HasX = hasX,
            Generic = generic,
            Symbols = symbols.AsReadOnly(),
            Life = life,
            IsPayable = end == normalized.Length,
        };
    }

    /// <summary>Maps a printed mana letter to its corresponding color mask.</summary>
    internal static ColorMask Color(string symbol) => symbol switch
    {
        "W" => ColorMask.White,
        "U" => ColorMask.Blue,
        "B" => ColorMask.Black,
        "R" => ColorMask.Red,
        "G" => ColorMask.Green,
        "C" => ColorMask.Colorless,
        _ => ColorMask.None,
    };
}
