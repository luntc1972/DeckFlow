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

    /// <summary>Accepts HTTPS and loopback HTTP base URLs from the environment.</summary>
    [Theory]
    [InlineData("http://localhost:5000")]
    [InlineData("http://127.0.0.1:5000")]
    [InlineData("http://[::1]:5000")]
    [InlineData("https://deckflow.test")]
    public void FromEnvironment_HttpsOrLoopbackHttp_AcceptsBaseUrl(string url)
    {
        var options = CategoryKnowledgeApiClientOptions.FromEnvironment(name => name switch
        {
            CategoryKnowledgeApiClientOptions.KeyEnvVar => "env-key",
            CategoryKnowledgeApiClientOptions.UrlEnvVar => url,
            _ => null
        });

        Assert.Equal(new Uri(url), options.BaseUrl);
    }

    /// <summary>Rejects remote HTTP without disclosing the configured host.</summary>
    [Fact]
    public void FromEnvironment_NonLoopbackHttp_ThrowsWithoutDisclosingUrl()
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            CategoryKnowledgeApiClientOptions.FromEnvironment(name => name switch
            {
                CategoryKnowledgeApiClientOptions.KeyEnvVar => "env-key",
                CategoryKnowledgeApiClientOptions.UrlEnvVar => "http://www.deckflow.gg",
                _ => null
            }));

        Assert.Contains("DECKFLOW_AGENT_API_URL", error.Message);
        Assert.Contains("requires https except for a loopback address", error.Message);
        Assert.DoesNotContain("www.deckflow.gg", error.Message);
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
