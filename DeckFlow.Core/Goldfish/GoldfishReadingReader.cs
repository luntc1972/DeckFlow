using System.Text.Json;
using System.Text.RegularExpressions;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>Validates imported and saved readings using the same JSON format.</summary>
public static class GoldfishReadingReader
{
    /// <summary>Maximum number of JSON characters in a readings file.</summary>
    public const int MaxCharacters = 200_000;

    internal static readonly IReadOnlyDictionary<string, Trigger> Triggers = Enum.GetValues<Trigger>()
        .Where(trigger => trigger is not (Trigger.AnyTokenMade or Trigger.OwnCardDiscarded or Trigger.AnyCardDiscarded or Trigger.DiscardBatch
            or Trigger.OpponentDrawsCard or Trigger.TokenBatchEntered or Trigger.LegendarySpellCast))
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
        var warnings = new List<string>();
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Array)
            {
                throw Invalid("$", "expected an array of readings");
            }

            int index = 0;
            foreach (JsonElement entry in document.RootElement.EnumerateArray())
            {
                int entryIndex = index++;
                try
                {
                    readings.Add(ReadEntry(entry, $"$[{entryIndex}]", entryIndex));
                }
                catch (FormatException exception)
                {
                    errors.Add(exception.Message);
                }
            }

            readings = KeepReadings(readings, errors, warnings);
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

        return new(errors.Count == 0 ? readings.AsReadOnly() : Array.Empty<GoldfishReading>(), errors.AsReadOnly(), warnings.AsReadOnly());
    }

    /// <summary>Collapses whitespace in an Oracle line for matching.</summary>
    public static string NormalizeLine(string line) =>
        string.Join(" ", line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Selects one reading per Oracle line and reports duplicate interpretations.</summary>
    private static List<GoldfishReading> KeepReadings(List<GoldfishReading> readings, List<string> errors, List<string> warnings)
    {
        var kept = new List<GoldfishReading>();
        foreach (var card in readings.GroupBy(reading => reading.Card, StringComparer.OrdinalIgnoreCase))
        {
            foreach (var line in card.GroupBy(reading => NormalizeLine(reading.Line)))
            {
                var seen = new HashSet<bool>();
                GoldfishReading winner = line.First();
                foreach (GoldfishReading reading in line)
                {
                    bool approximate = reading.Outcome == GoldfishReadingOutcome.Approximate;
                    if (!seen.Add(approximate))
                    {
                        errors.Add($"$[{reading.EntryIndex}].line: duplicate reading for this card and line.");
                    }

                    if (reading.IsExact || (approximate && !winner.IsExact))
                    {
                        winner = reading;
                    }
                }

                if (seen.Count == 2)
                {
                    warnings.Add($"$[{winner.EntryIndex}].line: kept the {(winner.IsExact ? "exact" : "approximate")} reading for {winner.Card}.");
                }

                kept.Add(winner);
            }
        }

        kept.Sort((left, right) => left.EntryIndex.CompareTo(right.EntryIndex));
        ValidateCardLimits(kept, errors);
        return kept;
    }

    /// <summary>Checks the combined effects and amounts allowed for each card.</summary>
    private static void ValidateCardLimits(List<GoldfishReading> readings, List<string> errors)
    {
        var cards = new Dictionary<string, (int Effects, int Drain, bool HasSearch)>(StringComparer.OrdinalIgnoreCase);
        foreach (GoldfishReading reading in readings)
        {
            var totals = cards.GetValueOrDefault(reading.Card);
            int lineDrain = DrainAmount(reading.Effects);
            totals.Effects += reading.EffectCount;
            totals.Drain += lineDrain;
            if (reading.Search is not null)
            {
                if (totals.HasSearch)
                {
                    errors.Add($"$[{reading.EntryIndex}].effects: card '{reading.Card}' can have only one search.");
                }

                totals.HasSearch = true;
            }

            cards[reading.Card] = totals;
            if (reading.IsExact && lineDrain > 5)
            {
                errors.Add($"$[{reading.EntryIndex}].effects: card '{reading.Card}' has a line that exceeds five total drain.");
            }
            else if (totals.Effects > 4 || totals.Drain > 5)
            {
                errors.Add($"$[{reading.EntryIndex}].effects: card '{reading.Card}' exceeds four effects or five total drain.");
            }
        }
    }

    /// <summary>Parses and validates a single Oracle-line reading and its declared outcome.</summary>
    private static GoldfishReading ReadEntry(JsonElement entry, string path, int entryIndex)
    {
        var fields = Fields(entry, path);
        string card = Text(fields, "card", path).Trim();
        string line = Text(fields, "line", path);
        var outcome = Text(fields, "outcome", path) switch
        {
            "approximate" => GoldfishReadingOutcome.Approximate,
            "effects" => GoldfishReadingOutcome.Effects,
            "no effect that matters" => GoldfishReadingOutcome.NoEffectThatMatters,
            "cannot be expressed" => GoldfishReadingOutcome.CannotBeExpressed,
            _ => throw Invalid(path + ".outcome", "unknown outcome"),
        };

        var effects = new List<Effect>();
        Tutor? search = null;
        bool approximate = outcome == GoldfishReadingOutcome.Approximate;
        string? reason = approximate ? Text(fields, "reason", path) : null;
        if (outcome == GoldfishReadingOutcome.Effects || approximate)
        {
            string effectsPath = path + ".effects";
            JsonElement array = Take(fields, "effects", path);
            if (array.ValueKind != JsonValueKind.Array || array.GetArrayLength() is < 1 or > 3)
            {
                throw Invalid(effectsPath, "expected an array of one to three effects");
            }

            foreach (JsonElement effect in array.EnumerateArray())
            {
                string effectPath = $"{effectsPath}[{effects.Count + (search is null ? 0 : 1)}]";
                Effect? parsed = ReadEffect(effect, effectPath, approximate, out Tutor? parsedSearch);
                if (parsed is not null)
                {
                    effects.Add(parsed);
                }

                if (parsedSearch is not null)
                {
                    if (search is not null)
                    {
                        throw Invalid(effectPath, "a card can have only one search");
                    }

                    search = parsedSearch;
                }
            }

            if (effects.Any(effect => effect.SacrificesSource) && effects.Count(effect => effect.Trigger == Trigger.Activation) != 1)
            {
                throw Invalid(effectsPath, "a reading that sacrifices its source can have only one activated effect");
            }
        }

        CheckRemaining(fields, path);
        return new(card, line, outcome, effects.AsReadOnly(), entryIndex, reason, search);
    }

    private static readonly Dictionary<string, (EffectKind Kind, bool ApproximateOnly)> EffectKinds = new(StringComparer.Ordinal)
    {
        ["draw"] = (EffectKind.Draw, false),
        ["lifeLoss"] = (EffectKind.LifeLoss, false),
        ["selfCounters"] = (EffectKind.SourceCounter, true),
        ["lifeGain"] = (EffectKind.LifeGain, false),
        ["treasure"] = (EffectKind.Treasure, false),
        ["clue"] = (EffectKind.Investigate, false),
        ["food"] = (EffectKind.Food, false),
        ["blood"] = (EffectKind.Blood, false),
        ["drain"] = (EffectKind.OpponentLifeLoss, false),
        ["tokens"] = (EffectKind.Tokens, false),
        ["teamPump"] = (EffectKind.TeamPump, false),
        ["scry"] = (EffectKind.Scry, false),
        ["surveil"] = (EffectKind.Surveil, false),
        ["spellsCostLess"] = (EffectKind.SpellsCostLess, false),
    };

    /// <summary>Returns the external name used for a supported approximate effect kind.</summary>
    internal static string ApproximateKindName(EffectKind kind)
    {
        if (kind == EffectKind.TargetOpponentLifeLoss)
        {
            kind = EffectKind.OpponentLifeLoss;
        }

        foreach (var (name, entry) in EffectKinds)
        {
            if (entry.Kind == kind)
            {
                return name;
            }
        }

        return JsonNamingPolicy.CamelCase.ConvertName(kind.ToString());
    }

    /// <summary>Parses an effect and validates its trigger, options, and limits.</summary>
    private static Effect? ReadEffect(JsonElement entry, string path, bool approximate, out Tutor? search)
    {
        var fields = Fields(entry, path);
        string triggerName = Text(fields, "trigger", path);
        if (!Triggers.TryGetValue(triggerName, out Trigger trigger))
        {
            throw Invalid(path + ".trigger", "unknown trigger");
        }

        string kindName = Text(fields, "kind", path);
        search = null;
        if (kindName == "search")
        {
            search = ReadSearch(fields, path, approximate, trigger);
            return null;
        }

        if (!EffectKinds.TryGetValue(kindName, out var kindEntry))
        {
            throw Invalid(path + ".kind", "unknown effect kind");
        }

        EffectKind kind = kindEntry.Kind;
        if (kindEntry.ApproximateOnly && !approximate
            && trigger is not (Trigger.OpponentDraws or Trigger.OpponentSecondDraw or Trigger.OpponentNoncreatureCast
                or Trigger.OpponentSearches))
        {
            throw Invalid(path + ".kind", $"{kindName} requires an approximate reading");
        }

        if (approximate && kind is EffectKind.Scry or EffectKind.Surveil)
        {
            throw Invalid(path + ".kind", $"{kindName} requires an exact reading");
        }

        if (kind == EffectKind.OpponentLifeLoss)
        {
            kind = Text(fields, "opponents", path) switch
            {
                "one" => EffectKind.TargetOpponentLifeLoss,
                "each" => EffectKind.OpponentLifeLoss,
                _ => throw Invalid(path + ".opponents", "expected one or each"),
            };
        }

        if (!approximate && GoldfishEffects.RequiresApproximation(trigger))
        {
            throw Invalid(path + ".trigger", "this trigger requires an approximate reading");
        }

        if (approximate && GoldfishApproximationAccuracy.Classify(kind, trigger) == GoldfishApproximationAccuracy.Status.Refused)
        {
            throw Invalid(path, $"approximate {kindName} with {triggerName} failed the accuracy check");
        }

        GoldfishTokenType? tokenType = null;
        if ((trigger is Trigger.TokenMade or Trigger.TokenSacrificed) && fields.ContainsKey("tokenType"))
        {
            tokenType = Text(fields, "tokenType", path) switch
            {
                "clue" => GoldfishTokenType.Clue,
                "food" => GoldfishTokenType.Food,
                "blood" => GoldfishTokenType.Blood,
                "treasure" => GoldfishTokenType.Treasure,
                _ => throw Invalid(path + ".tokenType", "expected clue, food, blood or treasure"),
            };
        }

        string amountField = kind == EffectKind.Tokens ? "count" : "amount";
        decimal amount = approximate ? DecimalNumber(fields, amountField, GoldfishApproximation.AmountCap, path) : Number(fields, amountField, GoldfishApproximation.AmountCap, path);
        int power = kind == EffectKind.Tokens ? Number(fields, "power", GoldfishApproximation.AmountCap, path) : 0;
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

        string? creatureType = null;
        if (fields.ContainsKey("creatureType"))
        {
            if (kind is not (EffectKind.TeamPump or EffectKind.Tokens))
            {
                throw Invalid(path + ".creatureType", "only tokens and teamPump accept creatureType");
            }

            creatureType = Text(fields, "creatureType", path);
            if (!Regex.IsMatch(creatureType, @"\A\p{Lu}\p{L}*(?:['’-]\p{L}+)*\z"))
            {
                throw Invalid(path + ".creatureType", "expected one creature type starting with a capital letter");
            }
        }

        bool reducer = kind == EffectKind.SpellsCostLess;
        if (reducer && trigger != Trigger.Continuous)
        {
            throw Invalid(path + ".trigger", "spellsCostLess requires continuous");
        }

        if (trigger == Trigger.Continuous && !reducer && (kind != EffectKind.TeamPump || untilEndOfTurn))
        {
            throw Invalid(path + ".trigger", "continuous requires a lasting team pump or spellsCostLess");
        }

        GoldfishSpellFilter spellFilter = reducer ? Text(fields, "spells", path) switch
        {
            "all" => GoldfishSpellFilter.All,
            "creature" => GoldfishSpellFilter.Creature,
            "noncreature" => GoldfishSpellFilter.Noncreature,
            "artifact" => GoldfishSpellFilter.Artifact,
            "instant" => GoldfishSpellFilter.Instant,
            "sorcery" => GoldfishSpellFilter.Sorcery,
            "instantOrSorcery" => GoldfishSpellFilter.InstantOrSorcery,
            _ => throw Invalid(path + ".spells", "expected all, creature, noncreature, artifact, instant, sorcery or instantOrSorcery"),
        } : default;

        if (trigger is Trigger.LandEnters or Trigger.Magecraft
                or Trigger.OpponentDraws or Trigger.OpponentSecondDraw or Trigger.OpponentNoncreatureCast
                or Trigger.OpponentSearches
            && (fields.ContainsKey("manaCost") || fields.ContainsKey("taps") || fields.ContainsKey("sacrificesSource")))
        {
            throw Invalid(path, $"{triggerName} triggers do not accept activation costs");
        }

        Cost? cost = null;
        bool taps = false;
        bool sacrificesSource = false;
        if (fields.ContainsKey("sacrificesSource"))
        {
            if (trigger != Trigger.Activation)
            {
                throw Invalid(path + ".sacrificesSource", "only activation accepts sacrificesSource");
            }

            sacrificesSource = Boolean(fields, "sacrificesSource", path);
            if (sacrificesSource && (kind == EffectKind.SourceCounter
                || (kind == EffectKind.TeamPump && (excludesSource || !untilEndOfTurn))))
            {
                throw Invalid(path + ".sacrificesSource", "cannot sacrifice the source for selfCounters, an excluding teamPump or a lasting teamPump");
            }
        }

        if (trigger == Trigger.Activation)
        {
            int mana = Number(fields, "manaCost", 20, path);
            taps = Boolean(fields, "taps", path);
            if (mana == 0 && !taps && !sacrificesSource)
            {
                throw Invalid(path + ".manaCost", "an activation must cost mana, tap or sacrifice the source");
            }

            cost = new Cost { Generic = mana };
        }

        GoldfishApproximation? approximation = approximate
            ? ReadApproximation(fields, path, amount, reducer || (kind == EffectKind.TeamPump && !untilEndOfTurn))
            : null;
        CheckRemaining(fields, path);
        return new Effect(kind, trigger, GoldfishApproximation.WholeAmount(amount), power, untilEndOfTurn)
        {
            Approximation = approximation,
            TokenType = tokenType,
            SpellFilter = spellFilter,
            ActivationCost = cost,
            ActivationTaps = taps,
            ExcludesSource = excludesSource,
            FromReading = true,
            SacrificesSource = sacrificesSource,
            CreatureType = kind == EffectKind.TeamPump ? creatureType : null,
            TokenSubtypes = kind == EffectKind.Tokens ? creatureType ?? "" : "",
        };
    }

    /// <summary>Reads an exact resolution search using the simulator's tutor restrictions.</summary>
    private static Tutor ReadSearch(Dictionary<string, JsonElement> fields, string path, bool approximate, Trigger trigger)
    {
        if (approximate)
        {
            throw Invalid(path + ".kind", "search requires an exact reading");
        }

        if (trigger != Trigger.Resolution)
        {
            throw Invalid(path + ".trigger", "search requires the resolution trigger");
        }

        CardType types = CardType.None;
        if (fields.Remove("types", out JsonElement array))
        {
            if (array.ValueKind != JsonValueKind.Array || array.GetArrayLength() == 0)
            {
                throw Invalid(path + ".types", "expected a nonempty array of card types");
            }

            foreach (JsonElement entry in array.EnumerateArray())
            {
                CardType type = (entry.ValueKind == JsonValueKind.String ? entry.GetString() : null) switch
                {
                    "artifact" => CardType.Artifact,
                    "creature" => CardType.Creature,
                    "enchantment" => CardType.Enchantment,
                    "instant" => CardType.Instant,
                    "sorcery" => CardType.Sorcery,
                    "land" => CardType.Land,
                    "spacecraft" => CardType.Spacecraft,
                    "aura" => CardType.Aura,
                    "equipment" => CardType.Equipment,
                    _ => throw Invalid(path + ".types", "unknown card type"),
                };

                if ((types & type) != 0)
                {
                    throw Invalid(path + ".types", "duplicate card type");
                }

                types |= type;
            }
        }

        int? maximumManaValue = fields.ContainsKey("maxManaValue") ? Number(fields, "maxManaValue", 20, path) : null;
        Destination destination = Text(fields, "to", path) switch
        {
            "hand" => Destination.Hand,
            "libraryTop" => Destination.LibraryTop,
            "battlefield" => Destination.Battlefield,
            _ => throw Invalid(path + ".to", "expected hand, libraryTop or battlefield"),
        };

        if (fields.ContainsKey("entersTapped") && destination != Destination.Battlefield)
        {
            throw Invalid(path + ".entersTapped", "only a battlefield search accepts entersTapped");
        }

        bool entersTapped = fields.ContainsKey("entersTapped") && Boolean(fields, "entersTapped", path);
        CheckRemaining(fields, path);
        return new Tutor(types, maximumManaValue, destination, entersTapped) { Trigger = trigger };
    }

    /// <summary>Totals the drain contributed by the supplied effects for limit validation.</summary>
    private static int DrainAmount(IEnumerable<Effect> effects) =>
        effects.Where(effect => effect.Kind is EffectKind.OpponentLifeLoss or EffectKind.TargetOpponentLifeLoss).Sum(effect => effect.Approximation is { } approximation
            ? approximation.Input.HasValue ? GoldfishApproximation.AmountCap : approximation.MaximumBase
            : effect.Amount);

    /// <summary>Reads the scaling, chance, and comparison bounds of an approximate effect.</summary>
    private static GoldfishApproximation ReadApproximation(Dictionary<string, JsonElement> fields, string path, decimal amount, bool lasting)
    {
        if (lasting && (amount != decimal.Truncate(amount) ||
            fields.Keys.Any(key => key is "input" or "perInput" or "chance" or "low" or "high")))
        {
            throw Invalid(path, "a lasting team pump or cost reduction requires a fixed whole amount");
        }

        GoldfishApproximationInput? input = fields.ContainsKey("input") ? Text(fields, "input", path) switch
        {
            "turnsInPlay" => GoldfishApproximationInput.TurnsInPlay,
            "artifacts" => GoldfishApproximationInput.Artifacts,
            "creatures" => GoldfishApproximationInput.Creatures,
            "lands" => GoldfishApproximationInput.Lands,
            "spellsCastThisTurn" => GoldfishApproximationInput.SpellsCastThisTurn,
            "livingOpponents" => GoldfishApproximationInput.LivingOpponents,
            _ => throw Invalid(path + ".input", "unknown input"),
        } : null;
        decimal perInput = input.HasValue ? DecimalNumber(fields, "perInput", GoldfishApproximation.AmountCap, path) : 0;
        decimal chance = fields.ContainsKey("chance") ? DecimalNumber(fields, "chance", 1, path) : 1;
        decimal? low = null;
        decimal? high = null;
        if (fields.ContainsKey("low") || fields.ContainsKey("high"))
        {
            low = DecimalNumber(fields, "low", GoldfishApproximation.AmountCap, path);
            high = DecimalNumber(fields, "high", GoldfishApproximation.AmountCap, path);
            if (low > amount || high < amount)
            {
                throw Invalid(path, "expected low <= amount <= high");
            }
        }

        return new(amount, input, perInput, chance, low, high);
    }

    /// <summary>Reads a decimal-valued property within the specified bounds.</summary>
    private static decimal DecimalNumber(Dictionary<string, JsonElement> fields, string name, int max, string path)
    {
        JsonElement value = Take(fields, name, path);
        return value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out decimal number) && number >= 0 && number <= max
            ? number
            : throw Invalid(path + "." + name, $"expected a number from 0 to {max}");
    }

    /// <summary>Collects the properties of a JSON object and rejects duplicate names.</summary>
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

    /// <summary>Reads and removes a required property from the remaining fields.</summary>
    private static JsonElement Take(Dictionary<string, JsonElement> fields, string name, string path) =>
        fields.Remove(name, out JsonElement value) ? value : throw Invalid(path + "." + name, "missing property");

    /// <summary>Reads a required JSON string property.</summary>
    private static string Text(Dictionary<string, JsonElement> fields, string name, string path)
    {
        JsonElement value = Take(fields, name, path);
        return value.ValueKind == JsonValueKind.String && value.GetString() is { } text && !string.IsNullOrWhiteSpace(text)
            ? text
            : throw Invalid(path + "." + name, "expected a nonempty string");
    }

    /// <summary>Reads a required integer property within the specified limit.</summary>
    private static int Number(Dictionary<string, JsonElement> fields, string name, int max, string path)
    {
        JsonElement value = Take(fields, name, path);
        return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int number) && number >= 0 && number <= max
            ? number
            : throw Invalid(path + "." + name, $"expected an integer from 0 to {max}");
    }

    /// <summary>Reads a required JSON boolean property.</summary>
    private static bool Boolean(Dictionary<string, JsonElement> fields, string name, string path) =>
        Take(fields, name, path).ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => throw Invalid(path + "." + name, "expected a boolean"),
        };

    /// <summary>Rejects fields that were not consumed by the expected schema.</summary>
    private static void CheckRemaining(Dictionary<string, JsonElement> fields, string path)
    {
        if (fields.Count > 0)
        {
            throw Invalid(path + "." + fields.Keys.First(), "unknown or inapplicable property");
        }
    }

    /// <summary>Constructs a validation error tied to a location in the supplied JSON.</summary>
    private static FormatException Invalid(string path, string problem) => new($"{path}: {problem}.");
}
