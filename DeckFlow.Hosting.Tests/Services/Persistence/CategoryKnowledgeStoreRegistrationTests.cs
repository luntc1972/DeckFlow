using DeckFlow.Core.Knowledge;
using DeckFlow.Web.Extensions;
using DeckFlow.Web.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace DeckFlow.Web.Tests.Services.Persistence;

public sealed class CategoryKnowledgeStoreRegistrationTests
{
    [Fact]
    public void NarrowInterfaces_ResolveToSameSingleton()
    {
        // Why: a nested content root keeps any sibling artifacts inside one disposable temp tree.
        var tempRoot = Path.Combine(Path.GetTempPath(), "deckflow-registration-" + Guid.NewGuid().ToString("N"));
        var contentRoot = Path.Combine(tempRoot, "content");
        Directory.CreateDirectory(contentRoot);
        try
        {
            var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings
            {
                ContentRootPath = contentRoot,
            });
            builder.Services.AddMemoryCache();
            builder.Services.AddCategoryKnowledgeStore();
            builder.Services.AddCategoryKnowledgeRoleForwarding();
            using var sp = builder.Services.BuildServiceProvider();

            var store = sp.GetRequiredService<ICategoryKnowledgeStore>();
            Assert.Same(store, sp.GetRequiredService<ICategoryKnowledgeReader>());
            Assert.Same(store, sp.GetRequiredService<ICategoryObservationWriter>());
            Assert.Same(store, sp.GetRequiredService<IHarvestJobStore>());
            Assert.Same(store, sp.GetRequiredService<IHarvestStatsStore>());
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }
}
