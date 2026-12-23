using System.Globalization;
using DeckFlow.Web.Configuration;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace DeckFlow.Web.Tests;

public sealed class CutLabCategoryOptionsTests
{
    [Theory]
    [InlineData(null, CutLabCategoryLookupMode.Legacy)]
    [InlineData("Legacy", CutLabCategoryLookupMode.Legacy)]
    [InlineData("BoardRole", CutLabCategoryLookupMode.BoardRole)]
    public void Mode_BindsFromCutLabCategoryLookup(string? mode, CutLabCategoryLookupMode expected)
    {
        var values = new Dictionary<string, string?>();
        if (mode is not null)
        {
            values.Add("CutLab:CategoryLookup:Mode", mode);
        }

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        var services = new ServiceCollection();
        CutLabCategoryOptions.AddTo(services, configuration);
        using var provider = services.BuildServiceProvider();

        Assert.Equal(expected, provider.GetRequiredService<IOptions<CutLabCategoryOptions>>().Value.Mode);
    }

    [Theory]
    [InlineData(null, 0.12)]
    [InlineData("0.2", 0.2)]
    [InlineData("0", 0.0)]
    [InlineData("1", 1.0)]
    public void MinimumRoleShare_ValidOrMissingValue_BindsUsingInvariantCulture(string? value, double expected)
    {
        using var provider = BuildProviderWithMinimumRoleShare(value);
        var originalCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            Assert.Equal(expected, provider.GetRequiredService<IOptions<CutLabCategoryOptions>>().Value.MinimumRoleShare);
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
        }
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("-0.1")]
    [InlineData("1.5")]
    [InlineData("NaN")]
    public void MinimumRoleShare_InvalidValue_ThrowsOptionsValidationException(string value)
    {
        using var provider = BuildProviderWithMinimumRoleShare(value);

        var exception = Assert.Throws<OptionsValidationException>(
            () => provider.GetRequiredService<IOptions<CutLabCategoryOptions>>().Value);

        Assert.Equal("'CutLab:CategoryLookup:MinimumRoleShare' must be a number from 0 to 1.", exception.Message);
    }

    private static ServiceProvider BuildProviderWithMinimumRoleShare(string? value)
    {
        var values = new Dictionary<string, string?>();
        if (value is not null)
        {
            values.Add("CutLab:CategoryLookup:MinimumRoleShare", value);
        }

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        var services = new ServiceCollection();
        CutLabCategoryOptions.AddTo(services, configuration);
        return services.BuildServiceProvider();
    }
}
