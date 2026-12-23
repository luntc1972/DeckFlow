using System.Globalization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace DeckFlow.Web.Configuration;

/// <summary>Selects the category lookup used by Cut Lab.</summary>
public enum CutLabCategoryLookupMode
{
    /// <summary>Use the existing category observation lookup.</summary>
    Legacy,

    /// <summary>Use qualifying roles from mainboard deck appearances.</summary>
    BoardRole,
}

/// <summary>Configures Cut Lab category lookup.</summary>
public sealed class CutLabCategoryOptions
{
    /// <summary>Configuration section for Cut Lab category lookup.</summary>
    public const string SectionName = "CutLab:CategoryLookup";

    /// <summary>Gets the lookup mode. The default preserves existing Cut Lab behavior.</summary>
    public CutLabCategoryLookupMode Mode { get; init; } = CutLabCategoryLookupMode.Legacy;

    /// <summary>
    /// Gets the minimum fraction of mainboard decks holding the card that must carry a role.
    /// The minimum-deck and maximum-role limits come from the shared CategoryLookupOptions defaults.
    /// </summary>
    public double MinimumRoleShare { get; init; } = 0.12;

    internal static void AddTo(IServiceCollection services, IConfiguration configuration)
    {
        var section = configuration.GetSection(SectionName);

        services.AddOptions<CutLabCategoryOptions>()
            // Why: the binder can throw for invalid values before options validators run.
            .Configure(_ => ValidateRawValues(section))
            .Bind(section)
            .ValidateOnStart();
    }

    private static void ValidateRawValues(IConfigurationSection section)
    {
        var mode = section[nameof(Mode)]?.Trim();
        if (mode is not null &&
            !string.Equals(mode, nameof(CutLabCategoryLookupMode.Legacy), StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(mode, nameof(CutLabCategoryLookupMode.BoardRole), StringComparison.OrdinalIgnoreCase))
        {
            throw InvalidOption(nameof(Mode), "must be Legacy or BoardRole.");
        }

        var rawShare = section[nameof(MinimumRoleShare)];
        if (rawShare is not null &&
            (!double.TryParse(rawShare, NumberStyles.Float, CultureInfo.InvariantCulture, out var share) ||
             share is not (>= 0 and <= 1)))
        {
            throw InvalidOption(nameof(MinimumRoleShare), "must be a number from 0 to 1.");
        }
    }

    private static OptionsValidationException InvalidOption(string key, string requirement)
    {
        return new OptionsValidationException(
            Options.DefaultName,
            typeof(CutLabCategoryOptions),
            [$"'{SectionName}:{key}' {requirement}"]);
    }
}
