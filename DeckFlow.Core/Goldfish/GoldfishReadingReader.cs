using System.Text.Json;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>Validates imported and saved readings using the same JSON format.</summary>
public static class GoldfishReadingReader
{
    /// <summary>Maximum number of JSON characters in a readings file.</summary>
    public const int MaxCharacters = 200_000;

    internal static readonly IReadOnlyDictionary<string, Trigger> Triggers = Enum.GetValues<Trigger>()
        .ToDictionary(trigger => JsonNamingPolicy.CamelCase.ConvertName(trigger.ToString()), trigger => trigger, StringComparer.Ordinal);

    /// <summary>Reads a JSON array, returning no readings if any entry is invalid.</summary>
    public static GoldfishReadingResult Read(string? json)
    {
        if (json is null || json.Length > MaxCharacters)
        {
            return new(Array.Empty<GoldfishReading>(), Array.AsReadOnly(new[] { "$: expected at most 200,000 characters of JSON." }));
        }

        var readings = new List<GoldfishReading>();
        var errors = new List<string>();
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Array)
            {
                throw Invalid("$", "expected an array of readings");
            }

            var cards = new Dictionary<string, (HashSet<string> Lines, int Effects, int Drain)>(StringComparer.OrdinalIgnoreCase);
            int index = 0;
            foreach (JsonElement entry in document.RootElement.EnumerateArray())
            {
                string path = $"$[{index++}]";
                try
                {
                    GoldfishReading reading = ReadEntry(entry, path);
                    if (!cards.TryGetValue(reading.Card, out var totals))
                    {
                        totals.Lines = new HashSet<string>(StringComparer.Ordinal);
                    }

                    if (!totals.Lines.Add(NormalizeLine(reading.Line)))
                    {
                        throw Invalid(path + ".line", "duplicate reading for this card and line");
                    }

                    int drain = DrainAmount(reading.Effects);
                    cards[reading.Card] = (totals.Lines, totals.Effects + reading.Effects.Count, totals.Drain + drain);
                    if (totals.Effects + reading.Effects.Count > 4 || totals.Drain + drain > 5)
                    {
                        throw Invalid(path + ".effects", "card exceeds four effects or five total drain");
                    }

                    readings.Add(reading);
                }
                catch (FormatException exception)
                {
                    errors.Add(exception.Message);
                }
            }
        }
        catch (JsonException exception)
        {
            errors.Add($"$: invalid JSON at line {exception.LineNumber + 1}, byte {exception.BytePositionInLine + 1}. {exception.Message}");
        }
        catch (FormatException exception)
        {
            errors.Add(exception.Message);
        }
        catch (InvalidOperationException)
        {
            // JsonElement rejects invalid UTF-16 escape sequences when decoding strings and property names.
            errors.Add("$: invalid Unicode in JSON text.");
        }

        return new(errors.Count == 0 ? readings.AsReadOnly() : Array.Empty<GoldfishReading>(), errors.AsReadOnly());
    }

    /// <summary>Collapses whitespace in an Oracle line for matching.</summary>
    public static string NormalizeLine(string line) =>
        string.Join(" ", line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static GoldfishReading ReadEntry(JsonElement entry, string path)
    {
        var fields = Fields(entry, path);
        string card = Text(fields, "card", path).Trim();
        string line = Text(fields, "line", path);
        var outcome = Text(fields, "outcome", path) switch
        {
            "effects" => GoldfishReadingOutcome.Effects,
            "no effect that matters" => GoldfishReadingOutcome.NoEffectThatMatters,
            "cannot be expressed" => GoldfishReadingOutcome.CannotBeExpressed,
            _ => throw Invalid(path + ".outcome", "unknown outcome"),
        };

        var effects = new List<Effect>();
        if (outcome == GoldfishReadingOutcome.Effects)
        {
            string effectsPath = path + ".effects";
            JsonElement array = Take(fields, "effects", path);
            if (array.ValueKind != JsonValueKind.Array || array.GetArrayLength() is < 1 or > 3)
            {
                throw Invalid(effectsPath, "expected an array of one to three effects");
            }

            foreach (JsonElement effect in array.EnumerateArray())
            {
                effects.Add(ReadEffect(effect, $"{effectsPath}[{effects.Count}]"));
            }

            if (DrainAmount(effects) > 5)
            {
                throw Invalid(effectsPath, "line exceeds five total drain");
            }
        }

        CheckRemaining(fields, path);
        return new(card, line, outcome, effects.AsReadOnly());
    }

    private static Effect ReadEffect(JsonElement entry, string path)
    {
        var fields = Fields(entry, path);
        string triggerName = Text(fields, "trigger", path);
        if (!Triggers.TryGetValue(triggerName, out Trigger trigger))
        {
            throw Invalid(path + ".trigger", "unknown trigger");
        }

        EffectKind kind = Text(fields, "kind", path) switch
        {
            "draw" => EffectKind.Draw,
            "lifeGain" => EffectKind.LifeGain,
            "treasure" => EffectKind.Treasure,
            "drain" => Text(fields, "opponents", path) switch
            {
                "one" => EffectKind.TargetOpponentLifeLoss,
                "each" => EffectKind.OpponentLifeLoss,
                _ => throw Invalid(path + ".opponents", "expected one or each"),
            },
            "tokens" => EffectKind.Tokens,
            "teamPump" => EffectKind.TeamPump,
            _ => throw Invalid(path + ".kind", "unknown effect kind"),
        };

        int amount = Number(fields, kind == EffectKind.Tokens ? "count" : "amount", 10, path);
        int power = kind == EffectKind.Tokens ? Number(fields, "power", 10, path) : 0;
        bool untilEndOfTurn = false;
        bool excludesSource = false;
        if (kind == EffectKind.TeamPump)
        {
            untilEndOfTurn = Text(fields, "duration", path) switch
            {
                "until end of turn" => true,
                "lasting" => false,
                _ => throw Invalid(path + ".duration", "expected until end of turn or lasting"),
            };
            excludesSource = Boolean(fields, "excludesSource", path);
        }

        if (trigger == Trigger.Continuous && (kind != EffectKind.TeamPump || untilEndOfTurn))
        {
            throw Invalid(path + ".trigger", "continuous requires a lasting team pump");
        }

        Cost? cost = null;
        bool taps = false;
        if (trigger == Trigger.Activation)
        {
            int mana = Number(fields, "manaCost", 20, path);
            taps = Boolean(fields, "taps", path);
            if (mana == 0 && !taps)
            {
                throw Invalid(path + ".manaCost", "an activation without tapping must cost at least one mana");
            }

            cost = new Cost { Generic = mana };
        }

        CheckRemaining(fields, path);
        return new Effect(kind, trigger, amount, power, untilEndOfTurn)
        {
            ActivationCost = cost,
            ActivationTaps = taps,
            ExcludesSource = excludesSource,
        };
    }

    private static int DrainAmount(IEnumerable<Effect> effects) =>
        effects.Where(effect => effect.Kind is EffectKind.OpponentLifeLoss or EffectKind.TargetOpponentLifeLoss).Sum(effect => effect.Amount);

    private static Dictionary<string, JsonElement> Fields(JsonElement element, string path)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            throw Invalid(path, "expected an object");
        }

        var fields = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (JsonProperty property in element.EnumerateObject())
        {
            if (!fields.TryAdd(property.Name, property.Value))
            {
                throw Invalid(path + "." + property.Name, "duplicate property");
            }
        }

        return fields;
    }

    private static JsonElement Take(Dictionary<string, JsonElement> fields, string name, string path) =>
        fields.Remove(name, out JsonElement value) ? value : throw Invalid(path + "." + name, "missing property");

    private static string Text(Dictionary<string, JsonElement> fields, string name, string path)
    {
        JsonElement value = Take(fields, name, path);
        return value.ValueKind == JsonValueKind.String && value.GetString() is { } text && !string.IsNullOrWhiteSpace(text)
            ? text
            : throw Invalid(path + "." + name, "expected a nonempty string");
    }

    private static int Number(Dictionary<string, JsonElement> fields, string name, int max, string path)
    {
        JsonElement value = Take(fields, name, path);
        return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int number) && number >= 0 && number <= max
            ? number
            : throw Invalid(path + "." + name, $"expected an integer from 0 to {max}");
    }

    private static bool Boolean(Dictionary<string, JsonElement> fields, string name, string path) =>
        Take(fields, name, path).ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => throw Invalid(path + "." + name, "expected a boolean"),
        };

    private static void CheckRemaining(Dictionary<string, JsonElement> fields, string path)
    {
        if (fields.Count > 0)
        {
            throw Invalid(path + "." + fields.Keys.First(), "unknown or inapplicable property");
        }
    }

    private static FormatException Invalid(string path, string problem) => new($"{path}: {problem}.");
}
