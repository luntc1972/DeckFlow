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
          {"card":"Bag End Banquet","line":"When this artifact enters, create three Food tokens.","outcome":"effects",
           "effects":[{"kind":"food","trigger":"resolution","amount":3}]},
          {"card":"Forecast","line":"Scry two.","outcome":"effects",
           "effects":[{"kind":"scry","trigger":"resolution","amount":2}]},
          {"card":"Example Tutor","line":"Search your library for an artifact card with mana value 3 or less, reveal it, put it into your hand, then shuffle.","outcome":"effects",
           "effects":[{"kind":"search","trigger":"resolution","types":["artifact"],"maxManaValue":3,"to":"hand"}]},
          {"card":"Cracked Lens","line":"Sacrifice this artifact: Draw a card.","outcome":"effects",
           "effects":[{"kind":"draw","trigger":"activation","amount":1,"manaCost":0,"taps":false,"sacrificesSource":true}]},
          {"card":"Night Toll","line":"Each opponent loses 2 life. Choose a color.","outcome":"effects",
           "effects":[{"kind":"drain","trigger":"resolution","amount":2,"opponents":"each"}]},
          {"card":"Seed Plot","line":"Create two 1/1 creature tokens. Choose a color.","outcome":"effects",
           "effects":[{"kind":"tokens","trigger":"resolution","count":2,"power":1}]},
          {"card":"Elf Recruit","line":"Create two 1/1 Elf creature tokens.","outcome":"effects",
           "effects":[{"kind":"tokens","trigger":"resolution","count":2,"power":1,"creatureType":"Elf"}]},
          {"card":"Rally Call","line":"Creatures you control get +2/+2 until end of turn. Choose a color.","outcome":"effects",
           "effects":[{"kind":"teamPump","trigger":"resolution","amount":2,"duration":"until end of turn","excludesSource":false}]},
          {"card":"Shelf Diver","line":"Once a turn, you may play a card from your discard pile.","outcome":"approximate",
           "reason":"Access to the discard pile is worth a fraction of a card each turn.",
           "effects":[{"kind":"draw","trigger":"turnStart","amount":0.5,"low":0.25,"high":0.75}]},
          {"card":"Curious Listener","line":"When an opponent casts a spell, you may find a clue unless they pay.","outcome":"approximate",
           "reason":"Some opposing spells leave a clue to use later.",
           "effects":[{"kind":"clue","trigger":"opponentCastsSpell","amount":1,"chance":0.5}]},
          {"card":"Ink Scholar","line":"Quick spells and studied spells cost less to cast.","outcome":"approximate",
           "reason":"Each of the two spell types gets one generic mana off.",
           "effects":[{"kind":"spellsCostLess","trigger":"continuous","amount":1,"spells":"instantOrSorcery"}]},
          {"card":"Sparking Lens","line":"Making colored mana with this lens stings.","outcome":"approximate",
           "reason":"Using the painful mana is expected to cost one life on half our turns.",
           "effects":[{"kind":"lifeLoss","trigger":"turnStart","amount":1,"chance":0.5}]}
        ]
        """;

    /// <summary>Builds the brief from the cards and the available rule entries.</summary>
    public static string Build(GoldfishDeck deck, IReadOnlyList<GoldfishReadingRule> rules, bool table = false) =>
        Build(deck.Commanders.Concat(deck.Library), rules, table);

    /// <summary>Builds one brief from cards across one or more decks.</summary>
    public static string Build(IEnumerable<GoldfishCard> cards, IReadOnlyList<GoldfishReadingRule> rules, bool table = false)
    {
        var text = new StringBuilder();
        text.AppendLine("""
            Read the listed partly read and unread Oracle lines for this goldfish simulator.
            Reply with one JSON array using the schema below. Copy each card name and eligible line.
            Quote "line" without reminder text.
            Lines the simulator already plays are omitted, and readings for them are refused.
            Each reading replaces all modeled effects from that line. Preserve any already recognized clause when it belongs in the replacement.
            The simulator applies Spacecraft charge requirements from the line and its tier automatically.
            Use an exact reading first. Use "approximate" only when the line's main effect fits a kind below.
            Ignore removal, counterspells, copying, storm, reanimation, equipment, and effects that stop players from casting.
            Use "cannot be expressed" for a line whose main effect does not fit.
            Use "no effect that matters" when the line has no effect on this simulation.
            Leave fully read lines, recognized mana and searches, Station, and answer roles alone.

            JSON schema
            Each entry has exactly "card", "line", and "outcome" strings, plus "effects" for "effects" or "approximate" and a "reason" string only for "approximate".
            Each effect has a "kind", a "trigger", and the exact fields below. Property names and values are case-sensitive.
            draw, lifeGain, lifeLoss, treasure, clue, food, blood: integer "amount".
            scry, surveil: integer "amount", exact readings only. Use any exact trigger except "continuous".
            Scry puts unwanted cards on the bottom. Surveil puts unwanted cards into the graveyard.
            A "search" finds one card in your library. Use exact "effects" and trigger "resolution", with no "amount".
            Optional "types" is a nonempty array of distinct values from artifact, creature, enchantment, instant,
            sorcery, land, spacecraft, aura, and equipment. Any listed type can match. Omit "types" to allow any type.
            Optional "maxManaValue" is a whole number from 0 to 20. Required "to" is "hand", "libraryTop", or "battlefield".
            Optional boolean "entersTapped" is allowed only with "battlefield" and defaults to false.
            Use at most one search per card, and count it toward the effect limits. Lands and cards with a native
            search cannot take a search reading. Color filters and searches from activated abilities cannot be expressed.
            drain: integer "amount" and "opponents" ("one" or "each"). A drain makes opponents lose life.
            tokens: integer "count" and "power".
            teamPump: integer "amount", "duration" ("until end of turn" or "lasting"), and boolean "excludesSource".
            The simulator models the power added by a team pump. A triggered lasting pump adds counters.
            Both tokens and teamPump accept optional "creatureType". Use one word starting with a capital letter,
            with optional internal hyphens or apostrophes. Tokens gain that subtype. A team pump affects only
            creatures of that subtype, including changelings, and still honors "excludesSource".
            spellsCostLess: integer "amount", trigger "continuous", and "spells" set to "all", "creature",
            "noncreature", "artifact", "instant", "sorcery", or "instantOrSorcery".
            "continuous" applies while the source is on the battlefield and requires a lasting team pump or "spellsCostLess".
            An "activation" effect requires integer "manaCost" (0 to 20) and boolean "taps". Optional boolean
            "sacrificesSource" defaults to false and is allowed only for "activation". If both booleans are false,
            manaCost must be at least 1. Each activation is paid for separately.
            A reading that sacrifices its source can have only one activated effect. Use it only on a
            noncreature, nonland card that makes no mana. The pilot skips it for commanders, combo pieces,
            and tokens. It cannot pay with the source. Do not use it with "selfCounters" or with a
            "teamPump" that is "lasting" or has "excludesSource" set to true.
            Amount, count, and power are 0 to 10. Up to three effects per line and four per card. Total drain is at most five per line and per card.
            One reading per line. No extra or duplicate properties, nulls, or omitted required fields. Maximum JSON length is 200,000 characters.

            Approximate readings
            Use the same fields as for exact readings. Scry, surveil, and search are unavailable.
            Use selfCounters (+1/+1 counters on the source) with "amount". It requires an approximate reading except with
            opponentDraws, opponentSecondDraw, opponentNoncreatureCast, and opponentSearches.
            Approximate "amount" or "count" can be decimal. "power" stays a whole number.
            The discount reduces generic mana after commander tax. A lasting pump or discount must be a fixed
            whole number. Omit input, perInput, chance, low, and high for either.
            For other approximate effects, an optional "input" with required decimal "perInput" (0 to 10)
            scales the base as base + perInput × input, capped at 10. Choose at most one input from turnsInPlay,
            artifacts, creatures, lands, spellsCastThisTurn, or livingOpponents.
            Optional "chance" (0 to 1, default 1) is the chance the effect happens. For a fractional amount,
            the fraction is the chance of one extra unit when the effect happens.
            Optional "low" and "high" replace the base in the two scenarios. Supply both or neither. Use honest
            bounds from 0 to 10 with low <= base <= high, or omit both to use the normal base in both scenarios.
            Give the reason in one plain sentence. For the total drain limit, round each approximate base up.
            A drain that uses an input counts as 10 against the limit and is therefore refused.
            "opponentCastsSpell", "tokenMade", and "tokenSacrificed" are approximate-only triggers.
            For the two token triggers, optional "tokenType" is "clue", "food", "blood", or "treasure"; omit it
            to listen for all four. Never let "tokenMade" create the type it listens for.
            Clue costs two mana to draw a card, Food costs two mana to gain three life, Blood costs one mana
            to discard then draw, and Treasure supplies mana.
            With "opponentCastsSpell", use chance to allow for opponents paying. The single-deck pod assumes
            a cast per living rival per turn. The solo run has no opposing casts. A table uses actual casts.

            How to choose amounts
            Looking at any number of cards and taking one counts as one card. Searching to hand counts as one
            card, and searching to the top of the library counts as none. Playing a card from the graveyard or
            from the top of the library once a turn counts as a fraction of a card each turn.
            For mana the simulator missed, use one Treasure each turn with a chance below 1 for mana that
            may go unused. When a painful mana line already has its mana modeled, approximate one life lost
            at turnStart with chance 0.5.
            """);
        text.Append("Triggers: ").AppendLine(string.Join(", ", GoldfishReadingReader.Triggers.Keys));
        text.AppendLine("Use landEnters only for a land's own entry, tapped or untapped. Use magecraft when you cast or copy an instant or sorcery spell. Use opponentDraws for each card an opponent draws, opponentSecondDraw for their second draw that turn, opponentNoncreatureCast when an opponent casts a noncreature spell, and opponentSearches when an opponent searches their library. These four opponent triggers only matter in a table game and target the opponent who caused the event when an effect specifies one opponent. None of these six triggers accepts activation costs.");
        var refused = from kind in Enum.GetValues<GoldfishCard.EffectKind>()
                      from trigger in GoldfishReadingReader.Triggers
                      where GoldfishApproximationAccuracy.Classify(kind, trigger.Value) == GoldfishApproximationAccuracy.Status.Refused
                      select $"{GoldfishReadingReader.ApproximateKindName(kind)} with {trigger.Key}";
        text.Append("Approximate pairs refused by the accuracy check: ").AppendLine(string.Join(", ", refused)).AppendLine();
        text.AppendLine("Worked examples").AppendLine("```json").AppendLine(Examples).AppendLine("```").AppendLine();
        text.AppendLine("Cards");
        foreach (GoldfishCard card in cards.DistinctBy(card => card.Name, StringComparer.OrdinalIgnoreCase))
        {
            var lines = LinesToRead(card, table).ToArray();
            if (lines.Length == 0 && (card.SimulationNote is not null || card.ReadingStatus == GoldfishCardStatus.Full))
            {
                continue;
            }

            text.AppendLine(card.Name);
            if (card.SimulationNote is { } note)
            {
                text.Append("Already played by the simulator, except the lines below: ").AppendLine(note);
            }
            else
            {
                text.AppendLine(string.IsNullOrEmpty(card.OracleText) ? string.Join("\n", card.Lines.Select(line => line.Text)) : card.OracleText);
            }

            foreach (GoldfishOracleLine line in lines)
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

    /// <summary>Lists the partly read and unread lines that can still use a reading.</summary>
    public static IEnumerable<GoldfishOracleLine> LinesToRead(GoldfishCard card, bool table = false) =>
        card.Lines.Where(line => line.NeedsReading && !GoldfishPlayer.PlaysLine(card, line, table));
}
