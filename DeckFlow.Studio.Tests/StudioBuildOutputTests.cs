using System.Security.Cryptography;
using System.Text.Json;

namespace DeckFlow.Studio.Tests;

/// <summary>Checks the Studio host output rather than the test host output.</summary>
public sealed class StudioBuildOutputTests
{
    [Fact]
    public void StudioOutput_ExcludesWebContent()
    {
        var (studio, output) = ResolveStudioOutput();
        foreach (var name in new[] { "appsettings.json", "appsettings.Development.json" })
        {
            Assert.Equal(Hash(Path.Combine(studio, name)), Hash(Path.Combine(output, name)));
        }

        foreach (var name in new[] { "Help", "Data", "e2e", "package.json", "tsconfig.json" })
        {
            var path = Path.Combine(output, name);
            Assert.False(File.Exists(path) || Directory.Exists(path), $"Web content leaked: {path}");
        }
    }

    [Fact]
    public void StudioOutput_StaticWebAssetsManifest_ExcludesDeckFlowWeb()
    {
        var (_, output) = ResolveStudioOutput();
        using var runtime = JsonDocument.Parse(File.ReadAllText(Path.Combine(output, "DeckFlow.Studio.staticwebassets.runtime.json")));
        foreach (var contentRoot in runtime.RootElement.GetProperty("ContentRoots").EnumerateArray())
        {
            var path = contentRoot.GetString()!.Replace('\\', '/').TrimEnd('/');
            Assert.False(path.EndsWith("/DeckFlow.Web/wwwroot", StringComparison.OrdinalIgnoreCase), $"Web content root leaked: {path}");
        }

        using var endpoints = JsonDocument.Parse(File.ReadAllText(Path.Combine(output, "DeckFlow.Studio.staticwebassets.endpoints.json")));
        Assert.DoesNotContain(endpoints.RootElement.GetProperty("Endpoints").EnumerateArray(),
            endpoint => string.Equals(endpoint.GetProperty("Route").GetString(), "css/site-common.css", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void StudioRuntimeGraph_IncludesStudioAndExcludesDeckFlowWeb()
    {
        var (_, output) = ResolveStudioOutput();
        using var deps = JsonDocument.Parse(File.ReadAllText(Path.Combine(output, "DeckFlow.Studio.deps.json")));
        var libraries = deps.RootElement.GetProperty("libraries").EnumerateObject()
            .Select(library => library.Name)
            .ToArray();

        foreach (var expected in new[] { "DeckFlow.Hosting", "DeckFlow.Core", "DeckFlow.ContentIngestion" })
        {
            Assert.Contains(libraries, name => name.StartsWith(expected + "/", StringComparison.OrdinalIgnoreCase));
        }

        Assert.DoesNotContain(libraries, name => name.StartsWith("DeckFlow.Web/", StringComparison.OrdinalIgnoreCase));
    }

    private static (string Studio, string Output) ResolveStudioOutput()
    {
        var testOutput = new DirectoryInfo(AppContext.BaseDirectory);
        var configuration = testOutput.Parent!.Name;
        DirectoryInfo? root = testOutput;
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "DeckFlow.sln")))
        {
            root = root.Parent;
        }

        Assert.NotNull(root);
        var studio = Path.Combine(root.FullName, "DeckFlow.Studio");
        return (studio, Path.Combine(studio, "bin", configuration, "net10.0"));
    }

    private static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
}
