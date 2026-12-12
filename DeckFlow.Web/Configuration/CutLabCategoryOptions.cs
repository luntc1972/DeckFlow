using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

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
        => services.AddOptions<CutLabCategoryOptions>().Bind(configuration.GetSection(SectionName));
}
