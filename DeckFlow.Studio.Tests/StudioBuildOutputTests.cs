using System.Security.Cryptography;

namespace DeckFlow.Studio.Tests;

/// <summary>Checks the Studio host output rather than the test host output.</summary>
public sealed class StudioBuildOutputTests
{
    [Fact]
    public void StudioOutput_ExcludesWebContent()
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
        var output = Path.Combine(studio, "bin", configuration, "net10.0");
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

    private static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
}
