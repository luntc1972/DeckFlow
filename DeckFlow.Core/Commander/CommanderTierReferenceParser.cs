using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace DeckFlow.Core.Commander;

/// <summary>Resolves tier numbers and names against a Commander ruleset.</summary>
public sealed class CommanderTierReferenceParser
{
    private readonly CommanderRuleset _ruleset;

    /// <summary>Initializes a parser for the given ruleset.</summary>
    /// <param name="ruleset">The ruleset whose tiers are recognized.</param>
    public CommanderTierReferenceParser(CommanderRuleset ruleset)
    {
        ArgumentNullException.ThrowIfNull(ruleset);
        _ruleset = ruleset;
    }

    /// <summary>Resolves a tier using the number when supplied, or the name when the number is absent.</summary>
    /// <param name="number">The tier number, if supplied.</param>
    /// <param name="name">The tier name to use when no number is supplied.</param>
    /// <param name="tier">The resolved tier, or null when the reference is unknown.</param>
    /// <returns>Whether the reference resolves to a tier.</returns>
    public bool TryResolveTier(int? number, string? name, [NotNullWhen(true)] out CommanderTier? tier) =>
        TryParse(number?.ToString(CultureInfo.InvariantCulture) ?? name, out tier, out _);

    /// <summary>Describes the current replacement and valid options for a parsed legacy name.</summary>
    public string DescribeRetiredName(string reference, CommanderTier tier)
    {
        var validValues = string.Join(", ", _ruleset.Tiers.Select(option => $"{option.Number} ({option.Name})"));
        return $"'{reference.Trim()}' is a retired bracket name; use {tier.Number} ({tier.Name}). Valid values: {validValues}.";
    }

    /// <summary>Resolves a trimmed, case-insensitive tier reference, preferring current names over legacy names.</summary>
    /// <param name="reference">The tier number or name.</param>
    /// <param name="tier">The resolved tier, or null when the reference is unknown.</param>
    /// <param name="form">The reference form when parsing succeeds.</param>
    /// <returns>Whether the reference resolves to a tier.</returns>
    public bool TryParse(
        string? reference,
        [NotNullWhen(true)] out CommanderTier? tier,
        out CommanderTierReferenceForm form)
    {
        var value = reference?.Trim();
        if (value is { Length: 1 } && value[0] is >= '0' and <= '9'
            && _ruleset.TryGetTier(value[0] - '0', out tier))
        {
            form = CommanderTierReferenceForm.Number;
            return true;
        }

        tier = _ruleset.Tiers.FirstOrDefault(candidate => string.Equals(candidate.Name, value, StringComparison.OrdinalIgnoreCase));
        if (tier is not null)
        {
            form = CommanderTierReferenceForm.CurrentName;
            return true;
        }

        tier = _ruleset.Tiers.FirstOrDefault(candidate => string.Equals(candidate.LegacyName, value, StringComparison.OrdinalIgnoreCase));
        form = tier is not null ? CommanderTierReferenceForm.LegacyName : default;
        return tier is not null;
    }
}
