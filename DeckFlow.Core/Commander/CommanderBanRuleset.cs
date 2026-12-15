using System.Collections.Frozen;
using System.Collections.ObjectModel;
using System.Text;
using System.Text.Json;
using DeckFlow.Core.Normalization;

namespace DeckFlow.Core.Commander;

/// <summary>Contains the validated Commander ban data from a ruleset snapshot.</summary>
public sealed class CommanderBanRuleset
{
    private const string ResourceName = "DeckFlow.Core.Commander.Ruleset.json";
    private const int SupportedSchemaVersion = 1;
    private static readonly Lazy<CommanderBanRuleset> Embedded = new(ReadEmbedded);
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private readonly Dictionary<string, (string Name, BanEntry Entry)> _entries = new(StringComparer.Ordinal);

    private readonly FrozenDictionary<string, (string Name, BanEntry Entry)> _rawEntries;

    private CommanderBanRuleset(RulesetData data)
    {
        if (data.SchemaVersion != SupportedSchemaVersion)
        {
            throw new InvalidDataException($"Unsupported Commander ruleset schema version '{data.SchemaVersion}'.");
        }

        if (string.IsNullOrWhiteSpace(data.RulesetId) || data.EffectiveDate == default
            || data.SourceLinks is not { Length: > 0 } || data.SourceLinks.Any(string.IsNullOrWhiteSpace))
        {
            throw new InvalidDataException("The Commander ruleset requires a rulesetId, effectiveDate, and nonempty sourceLinks.");
        }

        if (data.NamedBans is null || data.CompanionOnly is null || data.UnbanOverrides is null)
        {
            throw new InvalidDataException("The Commander ruleset requires namedBans, companionOnly, and unbanOverrides arrays.");
        }

        foreach (var name in data.NamedBans)
        {
            Register(name, BanEntry.NamedBan);
        }

        foreach (var name in data.CompanionOnly)
        {
            Register(name, BanEntry.CompanionOnly);
        }

        var unbanOverrides = new Dictionary<string, DateOnly>(StringComparer.Ordinal);
        foreach (var entry in data.UnbanOverrides)
        {
            if (entry is null || entry.EffectiveDate == default)
            {
                throw new InvalidDataException($"Unban override '{entry?.Name}' requires an effectiveDate.");
            }

            var name = Register(entry.Name, BanEntry.UnbanOverride);
            unbanOverrides.Add(name, entry.EffectiveDate);
        }

        // Raw keys can collide even when their normalized keys are distinct.
        _rawEntries = _entries.Values
            .GroupBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)
            .ToFrozenDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);

        SchemaVersion = data.SchemaVersion;
        RulesetId = data.RulesetId;
        EffectiveDate = data.EffectiveDate;
        SourceLinks = Array.AsReadOnly(data.SourceLinks);
        NamedBans = Array.AsReadOnly(data.NamedBans);
        CompanionOnly = Array.AsReadOnly(data.CompanionOnly);
        UnbanOverrides = new ReadOnlyDictionary<string, DateOnly>(unbanOverrides);
    }

    /// <summary>Gets the snapshot schema version.</summary>
    public int SchemaVersion { get; }

    /// <summary>Gets the snapshot identifier.</summary>
    public string RulesetId { get; }

    /// <summary>Gets the date the snapshot took effect.</summary>
    public DateOnly EffectiveDate { get; }

    /// <summary>Gets the official sources used for the snapshot.</summary>
    public IReadOnlyList<string> SourceLinks { get; }

    /// <summary>Gets the canonical names of the cards banned by name.</summary>
    public IReadOnlyList<string> NamedBans { get; }

    /// <summary>Gets the canonical names of the cards banned only in the companion slot.</summary>
    public IReadOnlyList<string> CompanionOnly { get; }

    /// <summary>Gets unban effective dates keyed by canonical card name.</summary>
    public IReadOnlyDictionary<string, DateOnly> UnbanOverrides { get; }

    /// <summary>Loads and caches the embedded Commander ruleset for this process.</summary>
    /// <returns>The validated embedded snapshot.</returns>
    /// <exception cref="InvalidDataException">The embedded snapshot is missing or invalid.</exception>
    public static CommanderBanRuleset LoadEmbedded() => Embedded.Value;

    /// <summary>Reads and validates a Commander ruleset from a JSON stream.</summary>
    /// <param name="stream">The stream to read. The caller retains ownership.</param>
    /// <returns>The validated snapshot.</returns>
    /// <exception cref="InvalidDataException">The snapshot cannot be parsed or has invalid data.</exception>
    public static CommanderBanRuleset Load(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);

        RulesetData? data;
        try
        {
            data = JsonSerializer.Deserialize<RulesetData>(stream, JsonOptions);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"Invalid Commander ruleset JSON: {exception.Message}", exception);
        }

        return new CommanderBanRuleset(data ?? throw new InvalidDataException("The Commander ruleset is null."));
    }

    internal enum BanEntry
    {
        Unlisted,
        NamedBan,
        CompanionOnly,
        UnbanOverride,
    }

    internal BanEntry FindEntry(string cardName)
    {
        // OrdinalIgnoreCase and ToLowerInvariant can disagree on non-ASCII case variants.
        if (cardName is not null && _rawEntries.TryGetValue(cardName, out var rawEntry)
            && (string.Equals(cardName, rawEntry.Name, StringComparison.Ordinal)
                || (Ascii.IsValid(cardName) && Ascii.IsValid(rawEntry.Name))))
        {
            return rawEntry.Entry;
        }

        return _entries.TryGetValue(CardNormalizer.Normalize(cardName!), out var entry) ? entry.Entry : BanEntry.Unlisted;
    }

    private static CommanderBanRuleset ReadEmbedded()
    {
        using var stream = typeof(CommanderBanRuleset).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidDataException($"Embedded Commander ruleset '{ResourceName}' is missing.");
        return Load(stream);
    }

    private string Register(string? name, BanEntry entry)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new InvalidDataException($"Commander ruleset entry '{entry}' has a missing card name.");
        }

        var key = CardNormalizer.Normalize(name);
        if (key.Length == 0)
        {
            throw new InvalidDataException($"Commander ruleset card '{name}' normalizes to an empty name.");
        }

        if (_entries.TryGetValue(key, out var previous))
        {
            if (entry == BanEntry.UnbanOverride && previous.Entry == BanEntry.NamedBan)
            {
                throw new InvalidDataException($"Card '{previous.Name}' is both a named ban and an unban override ('{name}').");
            }

            throw new InvalidDataException($"Cards '{previous.Name}' and '{name}' have the same normalized name '{key}'.");
        }

        _entries.Add(key, (name, entry));
        return name;
    }

    private sealed record RulesetData(int SchemaVersion, string? RulesetId, DateOnly EffectiveDate,
        string[]? SourceLinks, string[]? NamedBans, string[]? CompanionOnly, UnbanOverrideData?[]? UnbanOverrides);

    private sealed record UnbanOverrideData(string? Name, DateOnly EffectiveDate);
}
