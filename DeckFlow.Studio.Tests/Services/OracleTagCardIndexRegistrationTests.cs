using DeckFlow.Core.CutLab;
using DeckFlow.Core.OracleTags;
using DeckFlow.Core.Integration.Scryfall;
using DeckFlow.Web.Services;
using DeckFlow.Web.Services.CutLab;
using DeckFlow.Web.Services.Scryfall;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

namespace DeckFlow.Studio.Tests.Services;

public sealed class OracleTagCardIndexRegistrationTests : IDisposable
{
    private readonly DirectoryInfo _contentRoot = Directory.CreateTempSubdirectory();

    [Fact]
    public void ConfigureServices_LoadsBundledIndexFromOutputDirectory()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ContentRootPath = _contentRoot.FullName,
            ApplicationName = typeof(Program).Assembly.GetName().Name,
        });
        Program.ConfigureServices(builder, _contentRoot.FullName);
        using var services = builder.Services.BuildServiceProvider();

        var outputIndex = Path.Combine(AppContext.BaseDirectory, "oracle-tags", "latest.json");
        Assert.True(File.Exists(outputIndex), $"Expected the bundled card index at {outputIndex}.");
        Assert.False(File.Exists(Path.Combine(_contentRoot.FullName, "oracle-tags", "latest.json")));
        var provider = services.GetRequiredService<OracleTagCardIndexProvider>();
        Assert.Equal(OracleTagCardIndexLoadStatus.Ok, provider.LoadStatus);
        Assert.Null(services.GetService<IOracleTagRoleIndexProvider>());
        Assert.IsType<OracleTagCardIndexLookupService>(
            services.GetRequiredService<IScryfallTaggerLookupService>());
    }

    public void Dispose() => _contentRoot.Delete(recursive: true);
}
