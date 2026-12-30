using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace DeckFlow.Core.Agent;

/// <summary>Validates the sealed settings for goldfish before an observation reserves budget.</summary>
public static class AgentGoldfishSettingsValidator
{
    /// <summary>Returns validated goldfish settings or the first typed rejection.</summary>
    public static bool TryValidate(
        AgentToolSettings? sealedSettings,
        IReadOnlyList<AgentRequiredPackage>? packages,
        [NotNullWhen(true)] out AgentGoldfishSettings? settings,
        [NotNullWhen(false)] out AgentGoldfishSettingsRejection? rejection)
    {
        settings = null;
        IReadOnlyDictionary<string, string>? parameters = sealedSettings?.Parameters;
        string? packageId = parameters?.GetValueOrDefault(AgentGoldfishSettings.PackageParameter);
        if (string.IsNullOrWhiteSpace(packageId))
        {
            rejection = new AgentGoldfishSettingsRejection(
                AgentGoldfishSettingsRejectionReason.Missing, AgentGoldfishSettings.PackageParameter);
            return false;
        }

        if (packages?.Any(package => string.Equals(package.Id, packageId, StringComparison.Ordinal)) != true)
        {
            rejection = new AgentGoldfishSettingsRejection(
                AgentGoldfishSettingsRejectionReason.UnknownPackage, AgentGoldfishSettings.PackageParameter);
            return false;
        }

        rejection = ReadNumber(parameters, AgentGoldfishSettings.TrialsParameter,
            AgentGoldfishSettings.MinimumTrialCount, AgentGoldfishSettings.MaximumTrialCount, out int trials);
        if (rejection is not null)
        {
            return false;
        }

        rejection = ReadNumber(parameters, AgentGoldfishSettings.MaxTurnParameter,
            AgentGoldfishSettings.MinimumTurnLimit, AgentGoldfishSettings.MaximumTurnLimit, out int maxTurn);
        if (rejection is not null)
        {
            return false;
        }

        if (sealedSettings?.Seed is not int seed)
        {
            rejection = new AgentGoldfishSettingsRejection(
                AgentGoldfishSettingsRejectionReason.Missing, AgentGoldfishSettings.SeedParameter);
            return false;
        }

        rejection = CheckRange(seed, AgentGoldfishSettings.SeedParameter,
            AgentGoldfishSettings.MinimumSeedBlock, AgentGoldfishSettings.MaximumSeedBlock);
        if (rejection is not null)
        {
            return false;
        }

        settings = new AgentGoldfishSettings(packageId, trials, maxTurn, seed);
        return true;
    }

    /// <summary>Reads a numeric simulation option from the supplied settings.</summary>
    private static AgentGoldfishSettingsRejection? ReadNumber(
        IReadOnlyDictionary<string, string>? parameters, string name, int minimum, int maximum, out int value)
    {
        value = 0;
        string? text = parameters?.GetValueOrDefault(name);
        if (string.IsNullOrWhiteSpace(text))
        {
            return new AgentGoldfishSettingsRejection(AgentGoldfishSettingsRejectionReason.Missing, name);
        }

        if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
        {
            return new AgentGoldfishSettingsRejection(AgentGoldfishSettingsRejectionReason.InvalidInteger, name);
        }

        return CheckRange(value, name, minimum, maximum);
    }

    /// <summary>Reports an option value outside its permitted range.</summary>
    private static AgentGoldfishSettingsRejection? CheckRange(int value, string name, int minimum, int maximum) =>
        value < minimum || value > maximum
            ? new AgentGoldfishSettingsRejection(AgentGoldfishSettingsRejectionReason.OutOfRange, name)
            : null;
}
