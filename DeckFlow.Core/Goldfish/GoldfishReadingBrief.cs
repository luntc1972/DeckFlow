using System.Text;

namespace DeckFlow.Core.Goldfish;

/// <summary>Builds a plain-text packet for interpreting incomplete card profiles.</summary>
public static class GoldfishReadingBrief
{
    private const string Examples = """
        [
          {"card":"Field Notes","line":"Draw a card. Choose a color.","outcome":"effects",
           "effects":[{"kind":"draw","trigger":"resolution","amount":1}]},
          {"card":"Herbal Tonic","line":"You gain 2 life. Choose a color.","outcome":"effects",
           "effects":[{"kind":"lifeGain","trigger":"resolution","amount":2}]},
          {"card":"Coin Press","line":"{T}: Create a Treasure token. Choose a color.","outcome":"effects",
           "effects":[{"kind":"treasure","trigger":"activation","amount":1,"manaCost":0,"taps":true}]},
          {"card":"Night Toll","line":"Each opponent loses 2 life. Choose a color.","outcome":"effects",
           "effects":[{"kind":"drain","trigger":"resolution","amount":2,"opponents":"each"}]},
          {"card":"Seed Plot","line":"Create two 1/1 creature tokens. Choose a color.","outcome":"effects",
           "effects":[{"kind":"tokens","trigger":"resolution","count":2,"power":1}]},
          {"card":"Rally Call","line":"Creatures you control get +2/+2 until end of turn. Choose a color.","outcome":"effects",
           "effects":[{"kind":"teamPump","trigger":"resolution","amount":2,"duration":"until end of turn","excludesSource":false}]}
        ]
        """;

    /// <summary>Builds the brief from the cards and the available rule entries.</summary>
    public static string Build(GoldfishDeck deck, IReadOnlyList<GoldfishReadingRule> rules) =>
        Build(deck.Commanders.Concat(deck.Library), rules);

    /// <summary>Builds one brief from cards across one or more decks.</summary>
    public static string Build(IEnumerable<GoldfishCard> cards, IReadOnlyList<GoldfishReadingRule> rules)
    {
        var text = new StringBuilder();
        text.AppendLine("""
            Read the listed partly read and unread Oracle lines for this goldfish simulator.
            Reply with one JSON array using the schema below. Copy each card name and eligible line.
            Each reading replaces all modeled effects from that line. Preserve any already recognized clause when it belongs in the replacement.
            The simulator applies Spacecraft charge requirements from the line and its tier automatically.
            Use "cannot be expressed" when the simulator cannot faithfully express a line. Do not stretch an effect to fit.
            Use "no effect that matters" when the line has no effect on this simulation.
            Leave fully read lines, mana production, searches, Station, and answer roles alone.

            JSON schema
            Each entry has exactly "card", "line", and "outcome" strings, plus "effects" only when the outcome is "effects".
            Each effect has a "kind", a "trigger", and the exact fields below. Property names and values are case-sensitive.
            draw, lifeGain, treasure: integer "amount".
            drain: integer "amount" and "opponents" ("one" or "each"). A drain makes opponents lose life.
            tokens: integer "count" and "power". Tokens have no modeled subtype.
            teamPump: integer "amount", "duration" ("until end of turn" or "lasting"), and boolean "excludesSource".
            The simulator models the power added by a team pump. A triggered lasting pump adds counters.
            "continuous" is only for a lasting team pump and applies while the source is on the battlefield.
            An "activation" effect also requires integer "manaCost" (0 to 20) and boolean "taps". If taps is false, manaCost must be at least 1.
            Each activation effect is paid for separately.
            Amount, count, and power are 0 to 10. Up to three effects per line and four per card. Total drain is at most five per line and per card.
            One reading per line. No extra or duplicate properties, nulls, or omitted required fields. Maximum JSON length is 200,000 characters.
            """);
        text.Append("Triggers: ").AppendLine(string.Join(", ", GoldfishReadingReader.Triggers.Keys)).AppendLine();
        text.AppendLine("Worked examples").AppendLine("```json").AppendLine(Examples).AppendLine("```").AppendLine();
        text.AppendLine("Cards");
        foreach (GoldfishCard card in cards.DistinctBy(card => card.Name, StringComparer.OrdinalIgnoreCase))
        {
            if (card.ReadingStatus == GoldfishCardStatus.Full)
            {
                continue;
            }

            text.AppendLine(card.Name);
            text.AppendLine(string.IsNullOrEmpty(card.OracleText) ? string.Join("\n", card.Lines.Select(line => line.Text)) : card.OracleText);
            foreach (GoldfishOracleLine line in card.Lines.Where(line => line.NeedsReading))
            {
                text.Append(line.Status == GoldfishLineStatus.PartlyRead ? "Partly read: " : "Unread: ").AppendLine(line.Text);
            }

            text.AppendLine();
        }

        text.AppendLine("Rules supplied for these lines");
        foreach (GoldfishReadingRule rule in rules)
        {
            text.Append(rule.Name).Append(" (").Append(rule.RuleNumber).Append(") — ")
                .AppendLine(rule.IsDefiningRule ? "defining rule" : "background; defining rule missing");
            text.AppendLine(rule.Text).AppendLine();
        }

        return text.ToString();
    }
}
