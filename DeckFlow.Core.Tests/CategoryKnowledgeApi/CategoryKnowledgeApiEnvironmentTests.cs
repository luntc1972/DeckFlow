using System.Text;
using DeckFlow.CLI.CategoryKnowledgeApi;

namespace DeckFlow.Core.Tests.CategoryKnowledgeApi;

/// <summary>Tests production key resolution for category API options.</summary>
public sealed class CategoryKnowledgeApiEnvironmentTests
{
    private const string KeyFile = "agent-api.key";
    private const string FileSentinel = "file-content-sentinel";

    [Fact]
    public void Constructor_NullEnvironment_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() => new CategoryKnowledgeApiEnvironment(null!));

        Assert.Equal("getEnvironment", exception.ParamName);
    }

    [Fact]
    public void GetVariable_OpenKeyFileReturnsNull_ThrowsNamingKeyFileVariable()
    {
        var environment = CreateEnvironment(null, _ => null);

        var exception = Assert.Throws<InvalidOperationException>(
            () => environment.GetVariable(CategoryKnowledgeApiClientOptions.KeyEnvVar));

        Assert.Equal($"{CategoryKnowledgeApiEnvironment.KeyFileEnvVar} could not provide an API key", exception.Message);
    }

    [Fact]
    public void FromEnvironment_EnvironmentKeyAndKeyFile_UsesEnvironmentKeyWithoutReadingFile()
    {
        var environment = CreateEnvironment(" env-key\n", _ => throw new Xunit.Sdk.XunitException("File was opened."));

        var options = CategoryKnowledgeApiClientOptions.FromEnvironment(environment.GetVariable);

        Assert.Equal("env-key", options.ApiKey);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" \t")]
    public void FromEnvironment_EnvironmentKeyUnsetOrBlank_UsesTrimmedFileContents(string? environmentKey)
    {
        var environment = CreateEnvironment(environmentKey, path =>
        {
            Assert.Equal(KeyFile, path);
            return new MemoryStream(Encoding.UTF8.GetBytes($" \t{FileSentinel}\r\n"));
        });

        var options = CategoryKnowledgeApiClientOptions.FromEnvironment(environment.GetVariable);

        Assert.Equal(FileSentinel, options.ApiKey);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("unreadable")]
    [InlineData("blank")]
    [InlineData("oversized")]
    public void FromEnvironment_UnusableKeyFile_FailsWithOnlyTheVariableName(string failure)
    {
        var environment = CreateEnvironment(null, _ => failure switch
        {
            "missing" => throw new FileNotFoundException(FileSentinel),
            "unreadable" => throw new UnauthorizedAccessException(FileSentinel),
            "blank" => new MemoryStream(Encoding.UTF8.GetBytes(" \r\n")),
            "oversized" => new MemoryStream(Encoding.UTF8.GetBytes(FileSentinel.PadRight(4097))),
            _ => throw new ArgumentOutOfRangeException(nameof(failure)),
        });

        var exception = Assert.Throws<InvalidOperationException>(
            () => CategoryKnowledgeApiClientOptions.FromEnvironment(environment.GetVariable));

        Assert.Contains(CategoryKnowledgeApiEnvironment.KeyFileEnvVar, exception.Message);
        Assert.DoesNotContain(FileSentinel, exception.ToString());
        Assert.DoesNotContain(KeyFile, exception.ToString());
        Assert.DoesNotContain("4097", exception.Message);
    }

    private static CategoryKnowledgeApiEnvironment CreateEnvironment(string? key, Func<string, Stream?> openKeyFile) =>
        new(name => name switch
        {
            CategoryKnowledgeApiClientOptions.KeyEnvVar => key,
            CategoryKnowledgeApiEnvironment.KeyFileEnvVar => KeyFile,
            _ => null,
        }, openKeyFile);
}
