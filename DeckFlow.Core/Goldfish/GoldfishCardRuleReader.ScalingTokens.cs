using System.Collections.Frozen;
using System.Text.Json;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishCardRuleReader
{
    internal static FrozenDictionary<string, GoldfishScalingToken> CompileScalingTokens(JsonElement root)
    {
        List<string> problems = [];
        var reader = new GoldfishCardRuleReader("scaling-token-types.json", problems);
        reader.Fields(root, "$", "tokens");
        var tokens = reader.Items(root, "tokens", "$", reader.TokenType);
        if (tokens.DistinctBy(token => token.Id, StringComparer.Ordinal).Count() != tokens.Length)
        {
            problems.Add("scaling-token-types.json — duplicate token id.");
        }
        if (problems.Count != 0)
        {
            throw new InvalidDataException(string.Join(Environment.NewLine, problems));
        }
        return tokens.ToFrozenDictionary(token => token.Id, StringComparer.Ordinal);
    }

    private GoldfishScalingToken TokenType(JsonElement item, string at)
    {
        Fields(item, at, "id", "subtypes", "colors", "countAnyOf");
        string id = Text(item, "id", at);
        if (id.Length == 0 || !char.IsAsciiLetterLower(id[0]) || !id.All(char.IsAsciiLetterOrDigit))
        {
            Error(at + ".id", "expected a lower camel case identifier");
        }

        var subtypes = Items(item, "subtypes", at, (value, key) => Choice(value, key, []));
        if (subtypes.Any(s => s.Any(char.IsWhiteSpace)) || subtypes.Distinct(StringComparer.OrdinalIgnoreCase).Count() != subtypes.Length)
        {
            Error(at + ".subtypes", "expected distinct creature subtypes without spaces");
        }

        var colors = ManaColor.None;
        var entries = Get(item, "colors");
        if (entries.ValueKind != JsonValueKind.Array)
        {
            Error(at + ".colors", "expected an array of colors");
        }
        else
        {
            foreach (var value in entries.EnumerateArray())
            {
                string name = Choice(value, at + ".colors", ["white", "blue", "black", "red", "green"]);
                if (!Enum.TryParse<ManaColor>(name, ignoreCase: true, out var color))
                {
                    continue;
                }
                if ((colors & color) != 0)
                {
                    Error(at + ".colors", "duplicate color");
                }
                colors |= color;
            }
        }

        CardType count = CardType.None;
        foreach (string type in Items(item, "countAnyOf", at, (value, key) => Choice(value, key, ["artifact", "creature"])))
        {
            var flag = type == "artifact" ? CardType.Artifact : CardType.Creature;
            if ((count & flag) != 0)
            {
                Error(at + ".countAnyOf", "duplicate counted type");
            }
            count |= flag;
        }
        return new GoldfishScalingToken(id, Array.AsReadOnly(subtypes), colors, count);
    }

    private GoldfishScalingToken? ScalingToken(JsonElement item, string key, string at)
    {
        string id = Text(item, key, at);
        if (GoldfishScalingToken.All.TryGetValue(id, out var token))
        {
            return token;
        }
        Error($"{at}.{key}", $"unknown scaling token \"{id}\"");
        return null;
    }
}
