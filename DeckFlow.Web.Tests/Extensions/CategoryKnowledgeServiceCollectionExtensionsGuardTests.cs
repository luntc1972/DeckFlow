using DeckFlow.Web.Extensions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DeckFlow.Web.Tests.Extensions;

public class CategoryKnowledgeServiceCollectionExtensionsGuardTests
{
    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("\t\r\n")]
    public void AddDeckFlowCategoryKnowledge_RejectsBlankContentRoot(string contentRootPath)
    {
        var services = new ServiceCollection();

        Assert.Throws<ArgumentException>("contentRootPath", () => services.AddDeckFlowCategoryKnowledge(contentRootPath));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("\t\r\n")]
    public void AddCategoryKnowledgeStore_RejectsBlankContentRoot(string contentRootPath)
    {
        var services = new ServiceCollection();

        Assert.Throws<ArgumentException>("contentRootPath", () => services.AddCategoryKnowledgeStore(contentRootPath));
    }

    [Fact]
    public void AddDeckFlowCategoryKnowledge_RejectsNullEnvironment()
    {
        var services = new ServiceCollection();

        Assert.Throws<ArgumentNullException>("environment", () => services.AddDeckFlowCategoryKnowledge((IWebHostEnvironment)null!));
    }
}
