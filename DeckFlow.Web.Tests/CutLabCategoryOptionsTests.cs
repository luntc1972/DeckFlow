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
}
