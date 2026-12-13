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

    internal static void AddTo(IServiceCollection services, IConfiguration configuration)
    {
        var section = configuration.GetSection(SectionName);

        services.AddOptions<CutLabCategoryOptions>()
            // Why: the binder throws for unknown enum names before options validators run.
            .Configure(_ =>
            {
                var mode = section[nameof(Mode)]?.Trim();
                if (mode is null ||
                    string.Equals(mode, nameof(CutLabCategoryLookupMode.Legacy), StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(mode, nameof(CutLabCategoryLookupMode.BoardRole), StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                throw new OptionsValidationException(
                    Options.DefaultName,
                    typeof(CutLabCategoryOptions),
                    [$"'{SectionName}:{nameof(Mode)}' must be Legacy or BoardRole."]);
            })
            .Bind(section)
            .ValidateOnStart();
    }
}
