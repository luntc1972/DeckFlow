using DeckFlow.Core.Knowledge;
using DeckFlow.Web.Extensions;
using DeckFlow.Web.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DeckFlow.Web.Tests.Services.Persistence;

public sealed class CategoryKnowledgeStoreRegistrationTests
{
    [Fact]
    public void NarrowInterfaces_ResolveToSameSingleton()
    {
        var builder = WebApplication.CreateBuilder();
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
}
