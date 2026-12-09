using System.Reflection;
using DeckFlow.CLI;
using Xunit;

namespace DeckFlow.Core.Tests;

public sealed class CliCommandSurfaceGuardTests
{
    [Fact]
    public void Program_DoesNotRegisterContentIndexExportCommand()
    {
        var source = File.ReadAllText(Path.Combine(GetRepoRoot(), "DeckFlow.CLI", "Program.cs"));
        Assert.DoesNotContain("\"content-index-export\"", source);
    }

    [Fact]
    public void ContentKbCommandRunners_DeclaresNoContentIndexExportMethods()
    {
        var methods = typeof(ContentKbCommandRunners).GetMethods(
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly);

        Assert.DoesNotContain(methods, method => method.Name.Contains("ContentIndexExport", StringComparison.Ordinal));
    }

    private static string GetRepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);

        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, ".editorconfig"))
                && File.Exists(Path.Combine(directory.FullName, "DeckFlow.sln")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Could not locate the repository root from the current test base directory.");
    }
}
