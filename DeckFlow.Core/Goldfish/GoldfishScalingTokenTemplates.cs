namespace DeckFlow.Core.Goldfish;

/// <summary>Canonical token descriptions from the bundled entry rules, independent of local overrides.</summary>
internal sealed class GoldfishScalingTokenTemplates
{
    private readonly Dictionary<GoldfishScalingToken, string> _descriptions = [];

    internal GoldfishScalingTokenTemplates(IEnumerable<GoldfishCardRuleReader.Definition> bundled, List<string> errors)
    {
        foreach (var definition in bundled)
        {
            foreach (var rule in definition.Rules)
            {
                if (rule.Actions.Count == 0 || rule.Actions[0].Token is not { } kind)
                {
                    continue;
                }

                string? description = Description(definition.Card, rule.Line);
                if (rule.When != GoldfishRuleEvent.Enters || description is null
                    || !description.Contains(" token with \"", StringComparison.Ordinal)
                    || !description.EndsWith(".\"", StringComparison.Ordinal) || description.Count(c => c == '"') != 2)
                {
                    errors.Add($"{definition.Path} — expected a self-entry rule with a quoted token description.");
                }
                else if (_descriptions.TryGetValue(kind, out var existing) ? existing != description
                    : _descriptions.ContainsValue(description))
                {
                    errors.Add($"{definition.Path} — conflicting scaling token description for {kind}.");
                }
                else
                {
                    _descriptions[kind] = description;
                }
            }
        }

        foreach (var kind in Enum.GetValues<GoldfishScalingToken>())
        {
            if (!_descriptions.ContainsKey(kind))
            {
                errors.Add($"Missing bundled scaling token description for {kind}.");
            }
        }
    }

    internal GoldfishScalingToken? Kind(string name, string line)
    {
        string? description = Description(name, line);
        foreach (var (kind, expected) in _descriptions)
        {
            if (description == expected)
            {
                return kind;
            }
        }
        return null;
    }

    // The granted ability is itself double-quoted, so the token's ability uses single quotes.
    internal string? Grant(GoldfishScalingToken kind, int cost) =>
        _descriptions.TryGetValue(kind, out var description)
            ? $"This Saga gains \"{{{cost}}}, {{T}}: Create {description.Replace('"', '\'')}\""
            : null;

    private static string? Description(string name, string line)
    {
        const string separator = ", create ";
        int end = line.IndexOf(separator, StringComparison.Ordinal);
        return end > 5 && line.StartsWith("When ", StringComparison.Ordinal)
            && GoldfishOracle.IsSelfEntry(line[5..end], name.Split(" // ")[0])
            ? line[(end + separator.Length)..]
            : null;
    }
}
