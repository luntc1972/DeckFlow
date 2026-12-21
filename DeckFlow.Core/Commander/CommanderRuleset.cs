using System.Collections.Frozen;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.Json;
using DeckFlow.Core.Normalization;

namespace DeckFlow.Core.Commander;

/// <summary>Holds an immutable Commander ruleset snapshot and its card-name lookups.</summary>
public sealed class CommanderRuleset
{
    /// <summary>The tier on which cEDH intent is valid.</summary>
    public const int CedhTierNumber = 5;

    private const string ResourceName = "DeckFlow.Core.Commander.Ruleset.json";
    private static readonly Lazy<CommanderRuleset> Embedded = new(ReadEmbedded);
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private readonly FrozenDictionary<string, CommanderGameChanger> _gameChangersByName;
    private readonly FrozenSet<string> _massLandDenialKeys;
    private readonly FrozenSet<string> _extraTurnKeys;

    private CommanderRuleset(RulesetData data, CommanderBanRuleset bans)
    {
        BanRuleset = bans;
        Tiers = ReadTiers(data.Tiers);

        var cards = (data.GameChangers ?? throw new InvalidDataException("The Commander ruleset requires a gameChangers array."))
            .Select(ReadGameChanger)
            .ToArray();
        var names = new Dictionary<string, CommanderGameChanger>(StringComparer.Ordinal);
        foreach (var card in cards)
        {
            var key = AddGameChangerName(card.Name, card, names, bans);
            var splitPrefix = card.Name + " // ";
            var hasSplitFaceAlias = false;
            foreach (var alias in card.Aliases)
            {
                // CardNormalizer drops the second face. One exact split-face alias may share its own canonical key.
                if (!hasSplitFaceAlias && alias.StartsWith(splitPrefix, StringComparison.Ordinal)
                    && !string.IsNullOrWhiteSpace(alias[splitPrefix.Length..])
                    && CardNormalizer.Normalize(alias) == key)
                {
                    hasSplitFaceAlias = true;
                    continue;
                }

                AddGameChangerName(alias, card, names, bans);
            }
        }

        ValidateGameChangerCounts(cards);
        GameChangers = Array.AsReadOnly(cards);
        _gameChangersByName = names.ToFrozenDictionary(StringComparer.Ordinal);

        MassLandDenialCards = ReadDetectionList(data.MassLandDenialCards, "massLandDenialCards");
        ExtraTurnCards = ReadDetectionList(data.ExtraTurnCards, "extraTurnCards");
        _massLandDenialKeys = MassLandDenialCards.Select(NormalizeCardName).ToFrozenSet(StringComparer.Ordinal);
        _extraTurnKeys = ExtraTurnCards.Select(NormalizeCardName).ToFrozenSet(StringComparer.Ordinal);
    }

    /// <summary>Gets the ruleset identifier.</summary>
    public string RulesetId => BanRuleset.RulesetId;

    /// <summary>Gets the effective date of the snapshot.</summary>
    public DateOnly EffectiveDate => BanRuleset.EffectiveDate;

    /// <summary>Gets the tiers in tier-number order.</summary>
    public IReadOnlyList<CommanderTier> Tiers { get; }

    /// <summary>Formats the supplied tiers as a comma-separated list of numbers and names, in input order.</summary>
    public static string DescribeTiers(IEnumerable<CommanderTier> tiers) =>
        string.Join(", ", tiers.Select(tier => $"{tier.Number} ({tier.Name})"));

    /// <summary>Gets the canonical Game Changers and their categories.</summary>
    public IReadOnlyList<CommanderGameChanger> GameChangers { get; }

    /// <summary>Gets the published mass land denial detection list.</summary>
    public IReadOnlyList<string> MassLandDenialCards { get; }

    /// <summary>Gets the published extra-turn detection list.</summary>
    public IReadOnlyList<string> ExtraTurnCards { get; }

    /// <summary>Gets the named bans, companion-only entries, and unban overrides.</summary>
    public CommanderBanRuleset BanRuleset { get; }

    /// <summary>Gets the tier with the supplied number.</summary>
    /// <param name="number">The tier number, from 1 through 5.</param>
    /// <returns>The matching tier.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The number is outside the valid tier range.</exception>
    public CommanderTier GetTier(int number)
        => TryGetTier(number, out var tier)
            ? tier
            : throw new ArgumentOutOfRangeException(nameof(number), number, $"Choose a tier from 1 through {Tiers.Count}.");

    /// <summary>Looks up the tier with the supplied number.</summary>
    /// <param name="number">The tier number to look up.</param>
    /// <param name="tier">The matching tier, or null if the number is outside the valid range.</param>
    /// <returns>Whether the number identifies a tier.</returns>
    public bool TryGetTier(int number, [NotNullWhen(true)] out CommanderTier? tier)
    {
        tier = number >= 1 && number <= Tiers.Count ? Tiers[number - 1] : null;
        return tier is not null;
    }

    /// <summary>Loads and caches the embedded Commander ruleset for this process.</summary>
    /// <returns>The validated embedded snapshot.</returns>
    /// <exception cref="InvalidDataException">The embedded snapshot is missing or invalid.</exception>
    public static CommanderRuleset LoadEmbedded() => Embedded.Value;

    /// <summary>Reads and validates a Commander ruleset from a JSON stream.</summary>
    /// <param name="stream">The stream to read. The caller retains ownership.</param>
    /// <returns>The validated snapshot.</returns>
    /// <exception cref="InvalidDataException">The snapshot cannot be parsed or has invalid data.</exception>
    public static CommanderRuleset Load(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        return Load(stream, null);
    }

    /// <summary>Looks up a Game Changer by canonical name or alias after normalizing the input.</summary>
    /// <param name="cardName">The card name to look up.</param>
    /// <param name="gameChanger">The canonical entry when a match is found.</param>
    /// <returns>Whether the card is a Game Changer.</returns>
    public bool TryGetGameChanger(string cardName, [NotNullWhen(true)] out CommanderGameChanger? gameChanger)
        => _gameChangersByName.TryGetValue(CardNormalizer.Normalize(cardName), out gameChanger);

    /// <summary>Normalizes a card name for comparison, resolving known Game Changer aliases.</summary>
    /// <param name="cardName">The card name to normalize.</param>
    /// <returns>The normalized canonical key when an alias is recognized, or the normalized input key.</returns>
    public string NormalizeCardName(string cardName)
    {
        var key = CardNormalizer.Normalize(cardName);
        return _gameChangersByName.TryGetValue(key, out var card) ? CardNormalizer.Normalize(card.Name) : key;
    }

    /// <summary>Checks whether the card appears in the mass land denial detection list.</summary>
    /// <param name="cardName">The card name to look up.</param>
    /// <returns>Whether the card is listed.</returns>
    public bool IsMassLandDenial(string cardName) => _massLandDenialKeys.Contains(NormalizeCardName(cardName));

    /// <summary>Checks whether the card appears in the extra-turn detection list.</summary>
    /// <param name="cardName">The card name to look up.</param>
    /// <returns>Whether the card is listed.</returns>
    public bool IsExtraTurnCard(string cardName) => _extraTurnKeys.Contains(NormalizeCardName(cardName));

    private static CommanderRuleset ReadEmbedded()
    {
        using var stream = typeof(CommanderRuleset).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidDataException($"Embedded Commander ruleset '{ResourceName}' is missing.");
        return Load(stream, CommanderBanRuleset.LoadEmbedded());
    }

    private static CommanderRuleset Load(Stream stream, CommanderBanRuleset? bans)
    {
        try
        {
            var root = JsonSerializer.Deserialize<JsonElement>(stream);
            var data = root.Deserialize<RulesetData>(JsonOptions)
                ?? throw new InvalidDataException("The Commander ruleset is null.");

            if (bans is null)
            {
                using var banStream = new MemoryStream(Encoding.UTF8.GetBytes(root.GetRawText()));
                bans = CommanderBanRuleset.Load(banStream);
            }

            return new CommanderRuleset(data, bans);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"Invalid Commander ruleset JSON: {exception.Message}", exception);
        }
    }

    private static IReadOnlyList<CommanderTier> ReadTiers(TierData?[]? entries)
    {
        var numbers = entries?.Select(tier => tier?.Number).Order().ToArray() ?? [];
        if (!numbers.SequenceEqual(new int?[] { 1, 2, 3, 4, 5 }))
        {
            var actual = string.Join(", ", numbers.Select(number => number?.ToString() ?? "missing"));
            throw new InvalidDataException($"Commander tiers must be numbered exactly 1 through 5. Found [{actual}].");
        }

        return Array.AsReadOnly(entries!.OfType<TierData>().OrderBy(tier => tier.Number).Select(tier => tier.ToTier()).ToArray());
    }

    private static CommanderGameChanger ReadGameChanger(JsonElement entry)
    {
        if (entry.ValueKind != JsonValueKind.Object || !entry.TryGetProperty("name", out var nameValue)
            || nameValue.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(nameValue.GetString()))
        {
            throw new InvalidDataException("A Commander Game Changer is missing its card name.");
        }

        var name = nameValue.GetString()!;
        var categories = entry.EnumerateObject().Where(property => property.NameEquals("category")).ToArray();
        if (categories.Length > 1)
        {
            throw new InvalidDataException($"Game Changer '{name}' has more than one category.");
        }

        var value = categories.Length == 0 ? default : categories[0].Value;
        if (value.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
        {
            throw new InvalidDataException($"Game Changer '{name}' is missing a category.");
        }

        var label = value.ValueKind == JsonValueKind.String ? value.GetString() : value.GetRawText();
        if (value.ValueKind != JsonValueKind.String
            || !Enum.TryParse<CommanderGameChangerCategory>(label, out var category)
            || !Enum.IsDefined(category)
            || !string.Equals(category.ToString(), label, StringComparison.Ordinal))
        {
            throw new InvalidDataException($"Game Changer '{name}' has an invalid category '{label}'. Expected exactly one known category.");
        }

        var aliases = entry.TryGetProperty("aliases", out var aliasesValue) ? aliasesValue.Deserialize<string[]>() ?? [] : [];
        if (aliases.Any(string.IsNullOrWhiteSpace))
        {
            throw new InvalidDataException($"Game Changer '{name}' has a missing or empty alias.");
        }

        return new CommanderGameChanger(name, category, aliases);
    }

    private static string AddGameChangerName(
        string name,
        CommanderGameChanger card,
        Dictionary<string, CommanderGameChanger> names,
        CommanderBanRuleset bans)
    {
        var key = CardNormalizer.Normalize(name);
        if (key.Length == 0)
        {
            throw new InvalidDataException($"Game Changer '{card.Name}' has a name or alias '{name}' that normalizes to an empty name.");
        }

        if (names.TryGetValue(key, out var previous))
        {
            throw new InvalidDataException($"Game Changers '{previous.Name}' and '{card.Name}' have the same normalized name or alias '{key}' ('{name}').");
        }

        if (bans.FindEntry(name) == CommanderBanRuleset.BanEntry.NamedBan)
        {
            throw new InvalidDataException($"Card '{name}' is both a named ban and a Game Changer ('{card.Name}').");
        }

        names.Add(key, card);
        return key;
    }

    private static void ValidateGameChangerCounts(IReadOnlyList<CommanderGameChanger> cards)
    {
        // All December-scale snapshots, including the stream overload, follow the published category counts.
        foreach (var (category, expected) in new (CommanderGameChangerCategory, int)[]
        {
            (CommanderGameChangerCategory.Disruption, 17),
            (CommanderGameChangerCategory.Tutors, 15),
            (CommanderGameChangerCategory.ResourceAdvantage, 11),
            (CommanderGameChangerCategory.PermanentFastMana, 12),
            (CommanderGameChangerCategory.ComboPieces, 4),
        })
        {
            var actual = cards.Count(card => card.Category == category);
            if (actual != expected)
            {
                throw new InvalidDataException($"Game Changer category count for '{category}' is {actual}. Expected {expected}.");
            }
        }
    }

    private static IReadOnlyList<string> ReadDetectionList(string[]? cards, string propertyName)
    {
        if (cards is null || cards.Any(string.IsNullOrWhiteSpace))
        {
            throw new InvalidDataException($"The Commander ruleset requires a {propertyName} array with nonempty card names.");
        }

        return Array.AsReadOnly(cards);
    }

    private sealed record RulesetData(
        TierData?[]? Tiers,
        JsonElement[]? GameChangers,
        string[]? MassLandDenialCards,
        string[]? ExtraTurnCards);

    private sealed record TierData(
        int? Number,
        string? Name,
        string? LegacyName,
        string? SetupTurns,
        int? MaxGameChangers,
        int? MaxPermanentFastManaGameChangers,
        bool? TwoCardCombosAllowed,
        bool? DeclaredMultiExtraTurnPlanAllowed,
        bool? MassLandDenialAllowed)
    {
        public CommanderTier ToTier()
        {
            if (Number is not { } number || string.IsNullOrWhiteSpace(Name) || string.IsNullOrWhiteSpace(LegacyName)
                || string.IsNullOrWhiteSpace(SetupTurns) || TwoCardCombosAllowed is not { } combos
                || DeclaredMultiExtraTurnPlanAllowed is not { } extraTurns || MassLandDenialAllowed is not { } denial)
            {
                throw new InvalidDataException($"Tier '{Number}' is missing a name, setup-turns text, or required constraint.");
            }

            if (MaxGameChangers is < 0)
            {
                throw new InvalidDataException($"Tier {number}: {nameof(MaxGameChangers)} must be nonnegative.");
            }

            if (MaxPermanentFastManaGameChangers is < 0)
            {
                throw new InvalidDataException($"Tier {number}: {nameof(MaxPermanentFastManaGameChangers)} must be nonnegative.");
            }

            return new CommanderTier(number, Name, LegacyName, SetupTurns, MaxGameChangers,
                MaxPermanentFastManaGameChangers, combos, extraTurns, denial);
        }
    }
}
