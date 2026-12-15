using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DeckFlow.Core.Manabase;

namespace DeckFlow.Web.Tests.CutLabSimFinalRolesReport;

internal sealed record CutLabSimRolesTrace(
    DateTimeOffset LoggedUtc,
    string Operation,
    string ListRole,
    string RequestId,
    string Mode,
    string CacheHit,
    string CacheKey,
    string ListFingerprint,
    string Commanders,
    JsonElement? Overrides,
    Dictionary<string, (PlanRole Roles, bool IsInteractionSpell)> Spells)
{
    private const string Marker = "Cut Lab sim plan roles ";

    private static readonly Regex Fields = new(
        @"^(?<operation>\S+) (?<listRole>\S+) (?<requestId>\S+) (?<mode>\S+) (?<cacheHit>\S+) (?<cacheKey>[a-f0-9]{12}) (?<fingerprint>[a-f0-9]{64}) (?<tail>.*)$",
        RegexOptions.CultureInvariant);

    internal static CutLabSimRolesTrace? Parse(string line)
    {
        int marker = line.IndexOf(Marker, StringComparison.Ordinal);
        if (marker < 0)
        {
            return null;
        }

        int separator = line.IndexOf(' ');
        if (separator < 0 || !DateTimeOffset.TryParse(line.AsSpan(0, separator), CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out DateTimeOffset timestamp))
        {
            throw new FormatException("Simulation trace is missing the capture launcher's UTC timestamp.");
        }

        Match fields = Fields.Match(line[(marker + Marker.Length)..]);
        if (!fields.Success)
        {
            throw new FormatException("Simulation trace does not match the production message template.");
        }

        string Value(string field) => fields.Groups[field].Value;
        (string commanders, JsonElement? overrides, string spellText) = ParseTail(Value("tail"));
        Dictionary<string, (PlanRole Roles, bool IsInteractionSpell)> spells = new(StringComparer.OrdinalIgnoreCase);
        foreach (string spell in spellText.Length == 0 ? [] : spellText.Split('|'))
        {
            int interactionSeparator = spell.LastIndexOf(':');
            int roleSeparator = interactionSeparator > 0 ? spell.LastIndexOf(':', interactionSeparator - 1) : -1;
            if (roleSeparator <= 0
                || !Enum.TryParse(spell.AsSpan(roleSeparator + 1, interactionSeparator - roleSeparator - 1), out PlanRole roles)
                || (roles & ~(PlanRole.Payoff | PlanRole.Engine | PlanRole.TutorCombo | PlanRole.Interaction)) != 0
                || !bool.TryParse(spell.AsSpan(interactionSeparator + 1), out bool interaction)
                || !spells.TryAdd(spell[..roleSeparator], (roles, interaction)))
            {
                throw new FormatException($"Invalid or duplicate traced spell '{spell}'.");
            }
        }

        return new CutLabSimRolesTrace(timestamp, Value("operation"), Value("listRole"), Value("requestId"),
            Value("mode"), Value("cacheHit"), Value("cacheKey"), Value("fingerprint"),
            commanders, overrides, spells);
    }

    private static (string Commanders, JsonElement? Overrides, string Spells) ParseTail(string tail)
    {
        int jsonSeparator = tail.IndexOf(" [", StringComparison.Ordinal);
        int emptySeparator = tail.IndexOf("  ", StringComparison.Ordinal);
        if (emptySeparator >= 0 && (jsonSeparator < 0 || emptySeparator < jsonSeparator))
        {
            return (tail[..emptySeparator], null, tail[(emptySeparator + 2)..]);
        }

        if (jsonSeparator < 0)
        {
            throw new FormatException("Simulation trace is missing the overrides and spells delimiters.");
        }

        // Read one complete JSON array so brackets in card names and nested role arrays
        // cannot consume any of the following spell text.
        byte[] payload = Encoding.UTF8.GetBytes(tail[(jsonSeparator + 1)..]);
        Utf8JsonReader reader = new(payload);
        using JsonDocument overrides = JsonDocument.ParseValue(ref reader);
        int end = checked((int)reader.BytesConsumed);
        if (end >= payload.Length || payload[end] != (byte)' ')
        {
            throw new FormatException("Simulation trace is missing the spells delimiter.");
        }

        return (tail[..jsonSeparator], overrides.RootElement.Clone(), Encoding.UTF8.GetString(payload.AsSpan(end + 1)));
    }
}
