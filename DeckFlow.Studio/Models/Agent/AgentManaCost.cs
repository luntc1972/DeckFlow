using System.Text.RegularExpressions;

namespace DeckFlow.Studio.Models.Agent;

internal static class AgentManaCost
{
    internal static IReadOnlyList<IReadOnlyList<AgentManaSymbol>> Parse(string? value)
    {
        var faces = new List<IReadOnlyList<AgentManaSymbol>>();

        foreach (var face in (value ?? "").Split("//", StringSplitOptions.None))
        {
            var symbols = new List<AgentManaSymbol>();
            foreach (Match match in Regex.Matches(face, @"\{([^{}]+)\}"))
            {
                symbols.Add(ParseToken(match.Groups[1].Value));
            }

            if (symbols.Count > 0)
            {
                faces.Add(symbols);
            }
        }

        return faces;
    }

    private static AgentManaSymbol ParseToken(string token)
    {
        var parts = token.Split('/');
        if (parts.Length == 2)
        {
            var first = parts[0];
            var second = parts[1];
            if (IsColor(first) && second == "P")
            {
                var color = ParseSingle(first);
                return new(token, color.FirstFill, "neutral", $"{color.SpokenText} or 2 life");
            }

            if ((IsColor(first) || first is "2" or "C") && IsColor(second))
            {
                return Combine(token, first, second);
            }
        }

        if (parts.Length == 3 && IsColor(parts[0]) && IsColor(parts[1]) && parts[2] == "P")
        {
            var hybrid = Combine(token, parts[0], parts[1]);
            return hybrid with { SpokenText = $"{hybrid.SpokenText} or 2 life" };
        }

        return ParseSingle(token);
    }

    private static bool IsColor(string token) => token is "W" or "U" or "B" or "R" or "G";

    private static AgentManaSymbol Combine(string token, string first, string second)
    {
        var left = ParseSingle(first);
        var right = ParseSingle(second);
        return new(token, left.FirstFill, right.FirstFill, $"{left.SpokenText} or {right.SpokenText}");
    }

    private static AgentManaSymbol ParseSingle(string token) => token switch
    {
        "W" => new(token, "white", null, "white"),
        "U" => new(token, "blue", null, "blue"),
        "B" => new(token, "black", null, "black"),
        "R" => new(token, "red", null, "red"),
        "G" => new(token, "green", null, "green"),
        "C" => new(token, "neutral", null, "colorless"),
        "S" => new(token, "neutral", null, "snow"),
        "X" or "Y" or "Z" => new(token, "neutral", null, token),
        _ when token.All(char.IsAsciiDigit) => new(token, "neutral", null, $"{token} generic"),
        _ => new(token, "unknown", null, $"symbol {token}")
    };
}
