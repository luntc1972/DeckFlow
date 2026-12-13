using DeckFlow.Web.Services;
using Microsoft.AspNetCore.Hosting;
using Xunit;

namespace DeckFlow.Web.Tests.Services.Persistence;

public class DeckFlowDatabaseConnectionFactoryGuardTests
{
    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("\t\r\n")]
    public void CreateCategoryKnowledgeConnection_RejectsBlankContentRoot(string contentRootPath)
    {
        Assert.Throws<ArgumentException>("contentRootPath", () => DeckFlowDatabaseConnectionFactory.CreateCategoryKnowledgeConnection(contentRootPath));
    }

    [Fact]
    public void CreateCategoryKnowledgeConnection_RejectsNullEnvironment()
    {
        Assert.Throws<ArgumentNullException>("environment", () => DeckFlowDatabaseConnectionFactory.CreateCategoryKnowledgeConnection((IWebHostEnvironment)null!));
    }
}
