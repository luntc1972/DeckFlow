using DeckFlow.Studio.Extensions;
using DeckFlow.Studio.Services.Agent;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace DeckFlow.Studio.Tests.Services.Agent;

/// <summary>Tests CLI location selection and configuration reload.</summary>
public sealed class AgentCliLocatorTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory();

    private string DefaultPath => Path.Combine(_directory.FullName, AgentCliLocator.DefaultFileName);

    /// <summary>Uses the executable next to Studio when the setting is absent.</summary>
    [Fact]
    public void Locate_DefaultFilePresent_ReturnsUsableDefault()
    {
        File.WriteAllText(DefaultPath, string.Empty);
        using var provider = BuildConfiguredLocator(null);

        var location = provider.GetRequiredService<AgentCliLocator>().Locate();

        Assert.Equal(new AgentCliLocation
        {
            Path = DefaultPath,
            Source = AgentCliPathSource.Default,
            IsUsable = true
        }, location);
    }

    /// <summary>Reports the missing executable next to Studio.</summary>
    [Fact]
    public void Locate_DefaultFileMissing_ReturnsUnusableDefault()
    {
        using var provider = BuildConfiguredLocator(null);

        var location = provider.GetRequiredService<AgentCliLocator>().Locate();

        Assert.Equal(new AgentCliLocation
        {
            Path = DefaultPath,
            Source = AgentCliPathSource.Default,
            IsUsable = false,
            Problem = "DeckFlow.CLI.exe was not found next to DeckFlow.Studio.exe."
        }, location);
    }

    /// <summary>Reports when the host executable directory is unknown.</summary>
    [Fact]
    public void Locate_ProcessDirectoryUnknown_ReturnsUnusableDefault()
    {
        using var provider = BuildConfiguredLocator(null);
        provider.GetRequiredService<FakeAgentHostEnvironment>().ProcessDirectory = null;

        var location = provider.GetRequiredService<AgentCliLocator>().Locate();

        Assert.Equal(new AgentCliLocation
        {
            Path = string.Empty,
            Source = AgentCliPathSource.Default,
            IsUsable = false,
            Problem = "Studio could not determine its own folder."
        }, location);
    }

    /// <summary>Uses the existing absolute override path.</summary>
    [Fact]
    public void Locate_ExistingAbsoluteOverride_ReturnsUsableOverride()
    {
        var overridePath = CreateOverride("override");
        using var provider = BuildConfiguredLocator(overridePath);

        AssertUsableOverride(overridePath, provider.GetRequiredService<AgentCliLocator>().Locate());
    }

    /// <summary>Rejects invalid overrides even when the default executable exists.</summary>
    [Theory]
    [InlineData(false, "The CLI path setting must be an absolute path to DeckFlow.CLI.exe.")]
    [InlineData(true, "No file exists at the CLI path setting.")]
    public void Locate_InvalidOverrideWithDefaultPresent_ReturnsUnusableOverride(
        bool useAbsolutePath, string problem)
    {
        File.WriteAllText(DefaultPath, string.Empty);
        var overridePath = Path.Combine("missing", AgentCliLocator.DefaultFileName);
        if (useAbsolutePath)
        {
            overridePath = Path.Combine(_directory.FullName, overridePath);
        }

        using var provider = BuildConfiguredLocator(overridePath);

        Assert.Equal(new AgentCliLocation
        {
            Path = overridePath,
            Source = AgentCliPathSource.Override,
            IsUsable = false,
            Problem = problem
        }, provider.GetRequiredService<AgentCliLocator>().Locate());
    }

    /// <summary>Treats empty and whitespace-only settings as invalid overrides.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void Locate_WhitespaceOverrideWithDefaultPresent_ReturnsUnusableOverride(string overridePath)
    {
        File.WriteAllText(DefaultPath, string.Empty);
        using var provider = BuildConfiguredLocator(overridePath);

        Assert.Equal(new AgentCliLocation
        {
            Path = overridePath,
            Source = AgentCliPathSource.Override,
            IsUsable = false,
            Problem = "The CLI path setting must be an absolute path to DeckFlow.CLI.exe."
        }, provider.GetRequiredService<AgentCliLocator>().Locate());
    }

    /// <summary>Binds the CLI path from the Workbench configuration section.</summary>
    [Fact]
    public void Locate_OverrideFromConfigurationKey_ReturnsOverride()
    {
        var overridePath = CreateOverride("configured");
        using var provider = BuildWorkbench(overridePath);

        AssertUsableOverride(overridePath, provider.GetRequiredService<AgentCliLocator>().Locate());
    }

    /// <summary>Reads the updated configuration through the existing locator instance.</summary>
    [Fact]
    public void Locate_ConfigurationReloaded_SameLocatorReturnsNewPath()
    {
        var firstPath = CreateOverride("first");
        var secondPath = CreateOverride("second");
        using var provider = BuildWorkbench(firstPath);
        var configuration = (IConfigurationRoot)provider.GetRequiredService<IConfiguration>();
        var locator = provider.GetRequiredService<AgentCliLocator>();
        AssertUsableOverride(firstPath, locator.Locate());

        configuration["AgentWorkbench:CliPath"] = secondPath;
        configuration.Reload();

        AssertUsableOverride(secondPath, locator.Locate());
    }

    /// <inheritdoc />
    public void Dispose() => _directory.Delete(recursive: true);

    private ServiceProvider BuildConfiguredLocator(string? cliPath)
    {
        var services = new ServiceCollection();
        services.AddOptions<AgentWorkbenchOptions>().Configure(options => options.CliPath = cliPath);
        services.AddSingleton<AgentCliLocator>();
        services.AddSingleton(new FakeAgentHostEnvironment { ProcessDirectory = _directory.FullName });
        services.AddSingleton<IAgentHostEnvironment>(provider => provider.GetRequiredService<FakeAgentHostEnvironment>());
        return services.BuildServiceProvider();
    }

    private ServiceProvider BuildWorkbench(string cliPath)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(_ => new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["AgentWorkbench:CliPath"] = cliPath })
            .Build());
        services.AddAgentWorkbench();
        services.AddSingleton<IAgentHostEnvironment>(new FakeAgentHostEnvironment
        {
            ProcessDirectory = _directory.FullName
        });
        return services.BuildServiceProvider();
    }

    private string CreateOverride(string folder)
    {
        var directory = _directory.CreateSubdirectory(folder);
        var path = Path.Combine(directory.FullName, AgentCliLocator.DefaultFileName);
        File.WriteAllText(path, string.Empty);
        return path;
    }

    private static void AssertUsableOverride(string path, AgentCliLocation location) =>
        Assert.Equal(new AgentCliLocation
        {
            Path = path,
            Source = AgentCliPathSource.Override,
            IsUsable = true
        }, location);
}
