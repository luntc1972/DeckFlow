using System.Diagnostics;
using DeckFlow.Core.Agent;
using DeckFlow.Studio.Extensions;
using DeckFlow.Studio.Services.Agent;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace DeckFlow.Studio.Tests.Services.Agent;

/// <summary>Tests the filesystem-only Workbench setup check.</summary>
public sealed class AgentSetupCheckTests : IDisposable
{
    private const string CliPathKey = "AgentWorkbench:CliPath";
    private static readonly DateTimeOffset CheckedAt = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);

    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory();
    private readonly FakeAgentHostEnvironment _host = new();
    private readonly CountingRunRootProbe _probe = new();

    /// <summary>Creates a usable default CLI and a separate run root.</summary>
    public AgentSetupCheckTests()
    {
        _host.ProcessDirectory = _directory.FullName;
        _host.Variables[IAgentHostEnvironment.RunRootVariable] =
            _directory.CreateSubdirectory("data").FullName;
        File.WriteAllText(Path.Combine(_directory.FullName, AgentCliLocator.DefaultFileName), string.Empty);
    }

    /// <summary>Reports readiness, the normalized root, and the default CLI for a supported setup.</summary>
    [Fact]
    public void Check_SupportedSetup_ReportsReady()
    {
        var configuredRoot = Path.Combine(_directory.FullName, ".", "data");
        _host.Variables[IAgentHostEnvironment.RunRootVariable] = configuredRoot;

        var result = CreateCheck().Check();

        Assert.True(result.IsReady);
        Assert.Empty(result.Problems);
        Assert.Equal(Path.GetFullPath(configuredRoot), result.RunRootDisplay);
        Assert.Equal(AgentRunRootVolume.LocalFixedNtfs, result.Volume);
        Assert.Equal("local fixed NTFS drive", result.VolumeLabel);
        Assert.Equal(AgentCliPathSource.Default, result.Cli.Source);
        Assert.Equal(Path.Combine(_directory.FullName, AgentCliLocator.DefaultFileName), result.Cli.Path);
        Assert.Equal(CheckedAt, result.CheckedAt);
        Assert.Equal(1, _probe.Calls);
    }

    /// <summary>Reports an unsupported host when Studio is outside Windows.</summary>
    [Fact]
    public void Check_NonWindowsHost_ReportsUnsupportedHost()
    {
        _host.IsWindows = false;

        var result = CreateCheck().Check();

        Assert.False(result.IsReady);
        Assert.Equal(AgentSetupProblemKind.UnsupportedHost, Assert.Single(result.Problems).Kind);
    }

    /// <summary>Explains which folder to set when the run root is missing.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    public void Check_RunRootNotSet_FixStepNamesDataFolderNotAgentRuns(string? configuredRoot)
    {
        _host.Variables.Remove(IAgentHostEnvironment.RunRootVariable);
        if (configuredRoot is not null)
        {
            _host.Variables.Add(IAgentHostEnvironment.RunRootVariable, configuredRoot);
        }

        var result = CreateCheck(_ => throw new InvalidOperationException("Root inspection should be skipped.")).Check();

        Assert.False(result.IsReady);
        var problem = Assert.Single(result.Problems);
        Assert.Equal(AgentSetupProblemKind.RunRootNotSet, problem.Kind);
        Assert.StartsWith("MTG_DATA_DIR is not set.", problem.FixStep);
        AssertDataFolderExample(problem.FixStep);
        Assert.Equal("not set", result.RunRootDisplay);
        Assert.Equal("not checked (no run root)", result.VolumeLabel);
        Assert.Null(result.Volume);
        Assert.Equal(0, _probe.Calls);
    }

    /// <summary>Rejects unusable paths before inspecting the root or its volume.</summary>
    [Theory]
    [InlineData("relative")]
    [InlineData(@"\\server\share\data")]
    [InlineData("../data")]
    public void Check_RelativeRunRoot_ReportsOnlyRunRootInvalidAndSkipsProbe(string configuredRoot)
    {
        _host.Variables[IAgentHostEnvironment.RunRootVariable] = configuredRoot;

        var result = CreateCheck(_ => throw new InvalidOperationException("Root inspection should be skipped.")).Check();

        Assert.False(result.IsReady);
        var problem = Assert.Single(result.Problems);
        Assert.Equal(AgentSetupProblemKind.RunRootInvalid, problem.Kind);
        Assert.StartsWith("MTG_DATA_DIR is not a usable Windows folder path.", problem.FixStep);
        AssertDataFolderExample(problem.FixStep);
        Assert.Equal(configuredRoot, result.RunRootDisplay);
        Assert.Equal("not checked (run root not usable)", result.VolumeLabel);
        Assert.Null(result.Volume);
        Assert.Equal(0, _probe.Calls);
    }

    /// <summary>Recognizes both Git directory and worktree file markers.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Check_RunRootBelowGitMarker_ReportsRunRootInsideGitWorktree(bool markerIsDirectory)
    {
        var marker = Path.Combine(_directory.FullName, ".git");
        if (markerIsDirectory)
        {
            Directory.CreateDirectory(marker);
        }
        else
        {
            File.WriteAllText(marker, "gitdir: worktree-metadata");
        }

        var result = CreateCheck().Check();

        Assert.False(result.IsReady);
        var problem = Assert.Single(result.Problems);
        Assert.Equal(AgentSetupProblemKind.RunRootInsideGitWorktree, problem.Kind);
        Assert.StartsWith("The MTG_DATA_DIR folder is inside a Git worktree.", problem.FixStep);
        AssertDataFolderExample(problem.FixStep);
    }

    /// <summary>Rejects a file or missing directory after link inspection and still checks the volume.</summary>
    [Theory]
    [InlineData(FileAttributes.Normal, "is a file")]
    [InlineData(null, "does not exist")]
    public void Check_RunRootIsFileOrMissing_ReportsInvalidAndChecksVolume(FileAttributes? attributes, string cause)
    {
        var root = Path.Combine(_directory.FullName, "unusable");
        _host.Variables[IAgentHostEnvironment.RunRootVariable] = root;
        var inspectedLinks = false;
        var check = CreateCheck(path =>
        {
            Assert.Equal(root, path);
            inspectedLinks = true;
            return false;
        }, path =>
        {
            Assert.True(inspectedLinks);
            Assert.Equal(root, path);
            return attributes;
        });

        var result = check.Check();

        Assert.False(result.IsReady);
        var problem = Assert.Single(result.Problems);
        Assert.Equal(AgentSetupProblemKind.RunRootInvalid, problem.Kind);
        Assert.Contains(cause, problem.FixStep);
        Assert.Equal(AgentRunRootVolume.LocalFixedNtfs, result.Volume);
        Assert.Equal(1, _probe.Calls);
        Assert.False(Directory.Exists(root));
    }

    /// <summary>Reports missing roots and files using the real filesystem attribute reader.</summary>
    [Theory]
    [InlineData("missing", false, "does not exist")]
    [InlineData("missing/child", false, "does not exist")]
    [InlineData("file", true, "is a file")]
    public void Check_RealRunRootIsMissingOrFile_ReportsMatchingInvalidCause(string relativePath, bool createFile, string cause)
    {
        var root = Path.Combine(_directory.FullName, relativePath);
        if (createFile)
        {
            File.WriteAllText(root, "Not a directory.");
        }

        _host.Variables[IAgentHostEnvironment.RunRootVariable] = root;

        var result = CreateCheck().Check();

        Assert.False(result.IsReady);
        var problem = Assert.Single(result.Problems);
        Assert.Equal(AgentSetupProblemKind.RunRootInvalid, problem.Kind);
        Assert.Contains(cause, problem.FixStep);
    }

    /// <summary>Reports a link or junction in an ancestor of the run root.</summary>
    [Fact]
    public void Check_RunRootBelowJunction_ReportsRunRootLinked()
    {
        var container = Directory.CreateTempSubdirectory();
        var target = container.CreateSubdirectory("target");
        target.CreateSubdirectory("data");
        var link = Path.Combine(container.FullName, "link");
        try
        {
            CreateDirectoryLink(link, target.FullName);
            _host.Variables[IAgentHostEnvironment.RunRootVariable] = Path.Combine(link, "data");

            var result = CreateCheck().Check();

            Assert.False(result.IsReady);
            var problem = Assert.Single(result.Problems);
            Assert.Equal(AgentSetupProblemKind.RunRootLinked, problem.Kind);
            Assert.Contains("link or junction", problem.FixStep);
            Assert.Contains("plain folder", problem.FixStep);
        }
        finally
        {
            if (Directory.Exists(link))
            {
                Directory.Delete(link);
            }

            target.Delete(recursive: true);
            container.Delete();
        }
    }

    /// <summary>Reports inspection failures without probing the volume.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Check_RunRootInspectionThrows_ReportsRunRootInvalid(bool accessDenied)
    {
        Exception inspectionFailure = accessDenied ? new UnauthorizedAccessException() : new IOException();
        var result = CreateCheck(_ => throw inspectionFailure).Check();

        Assert.False(result.IsReady);
        var problem = Assert.Single(result.Problems);
        Assert.Equal(AgentSetupProblemKind.RunRootInvalid, problem.Kind);
        Assert.Contains("run root could not be inspected", problem.FixStep);
        AssertDataFolderExample(problem.FixStep);
        Assert.Equal("not checked (run root not usable)", result.VolumeLabel);
        Assert.Null(result.Volume);
        Assert.Equal(0, _probe.Calls);
    }

    /// <summary>Reports unsupported volumes with specific display labels.</summary>
    [Theory]
    [InlineData(AgentRunRootVolume.NonNtfs, "fixed drive that is not NTFS")]
    [InlineData(AgentRunRootVolume.Network, "network drive")]
    [InlineData(AgentRunRootVolume.LocalLinux, "Linux file system")]
    [InlineData(AgentRunRootVolume.Unknown, "unknown or removable drive")]
    public void Check_UnsupportedVolume_ReportsNotReadyWithVolumeLabel(AgentRunRootVolume volume, string label)
    {
        _probe.Volume = volume;

        var result = CreateCheck().Check();

        Assert.False(result.IsReady);
        var problem = Assert.Single(result.Problems);
        Assert.Equal(AgentSetupProblemKind.UnsupportedVolume, problem.Kind);
        Assert.StartsWith("The MTG_DATA_DIR path is not on a local NTFS drive.", problem.FixStep);
        AssertDataFolderExample(problem.FixStep);
        Assert.Equal(volume, result.Volume);
        Assert.Equal(label, result.VolumeLabel);
        Assert.Equal(1, _probe.Calls);
    }

    /// <summary>Preserves the default CLI location when the executable is absent.</summary>
    [Fact]
    public void Check_MissingDefaultCli_ReportsCliNotUsableWithLocation()
    {
        var expectedPath = Path.Combine(_directory.FullName, AgentCliLocator.DefaultFileName);
        File.Delete(expectedPath);

        var result = CreateCheck().Check();

        Assert.False(result.IsReady);
        var problem = Assert.Single(result.Problems);
        Assert.Equal(AgentSetupProblemKind.CliNotUsable, problem.Kind);
        Assert.NotNull(result.Cli.Problem);
        Assert.Contains(result.Cli.Problem, problem.FixStep);
        Assert.Equal(expectedPath, result.Cli.Path);
        Assert.Equal(AgentCliPathSource.Default, result.Cli.Source);
    }

    /// <summary>Uses the updated CLI override after reloading the same configuration.</summary>
    [Fact]
    public void Check_CliPathSettingChangedAndReloaded_NextCheckUsesNewPath()
    {
        var missingPath = Path.Combine(_directory.FullName, "missing", AgentCliLocator.DefaultFileName);
        var existingPath = Path.Combine(_directory.FullName, AgentCliLocator.DefaultFileName);
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [CliPathKey] = missingPath })
            .Build();
        using var provider = CreateWorkbenchServices(configuration).BuildServiceProvider();

        using (var firstScope = provider.CreateScope())
        {
            var first = firstScope.ServiceProvider.GetRequiredService<IAgentSetupCheck>().Check();
            Assert.Equal(AgentSetupProblemKind.CliNotUsable, Assert.Single(first.Problems).Kind);
            Assert.Equal(missingPath, first.Cli.Path);
            Assert.Equal(AgentCliPathSource.Override, first.Cli.Source);
        }

        configuration[CliPathKey] = existingPath;
        configuration.Reload();

        using var secondScope = provider.CreateScope();
        var second = secondScope.ServiceProvider.GetRequiredService<IAgentSetupCheck>().Check();
        Assert.True(second.IsReady);
        Assert.Equal(existingPath, second.Cli.Path);
        Assert.Equal(AgentCliPathSource.Override, second.Cli.Source);
    }

    /// <summary>Reports concurrent setup problems with their respective fixes.</summary>
    [Fact]
    public void Check_MultipleSetupProblems_ReportsEachWithAFixStep()
    {
        _host.IsWindows = false;
        _host.Variables.Clear();
        _host.ProcessDirectory = null;

        var result = CreateCheck().Check();

        Assert.False(result.IsReady);
        Assert.Collection(result.Problems,
            problem => Assert.Equal(AgentSetupProblemKind.UnsupportedHost, problem.Kind),
            problem => Assert.Equal(AgentSetupProblemKind.RunRootNotSet, problem.Kind),
            problem => Assert.Equal(AgentSetupProblemKind.CliNotUsable, problem.Kind));
        Assert.All(result.Problems, problem => Assert.False(string.IsNullOrWhiteSpace(problem.FixStep)));
        Assert.Equal(result.Problems.Count, result.Problems.Select(problem => problem.FixStep).Distinct().Count());
    }

    /// <summary>Checks a usable setup without starting a process or changing files.</summary>
    [Fact]
    public void Check_UsableSetup_DoesNotStartProcessOrWriteFiles()
    {
        var starter = new FakeAgentCliProcessStarter();
        var services = CreateWorkbenchServices(new ConfigurationBuilder().Build());
        services.AddSingleton<IAgentCliProcessStarter>(starter);
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        var result = scope.ServiceProvider.GetRequiredService<IAgentSetupCheck>().Check();

        Assert.True(result.IsReady);
        Assert.Empty(starter.Calls);
        Assert.Empty(Directory.EnumerateFileSystemEntries(result.RunRootDisplay));
        Assert.Equal(
            new[] { result.RunRootDisplay, result.Cli.Path }.Order(),
            Directory.EnumerateFileSystemEntries(_directory.FullName).Order());
        Assert.Equal(0L, new FileInfo(result.Cli.Path).Length);
    }

    /// <summary>Preserves the case and characters of the resolved run root.</summary>
    [Fact]
    public void Check_MixedCaseNonAsciiRunRoot_DisplaysResolvedPath()
    {
        var runRoot = _directory.CreateSubdirectory("DonnéesMiXtes").FullName;
        _host.Variables[IAgentHostEnvironment.RunRootVariable] = runRoot;

        var result = CreateCheck().Check();

        Assert.True(result.IsReady);
        Assert.Equal(runRoot, result.RunRootDisplay);
    }

    /// <inheritdoc />
    public void Dispose() => _directory.Delete(recursive: true);

    private AgentSetupCheck CreateCheck(Func<string, bool>? inspectRoot = null, Func<string, FileAttributes?>? rootAttributes = null)
    {
        var options = new OptionsMonitor<AgentWorkbenchOptions>(
            new OptionsFactory<AgentWorkbenchOptions>([], []),
            [],
            new OptionsCache<AgentWorkbenchOptions>());
        var locator = new AgentCliLocator(options, _host);
        var timeProvider = new FakeSuppressionTimeProvider(CheckedAt);
        return inspectRoot is null && rootAttributes is null
            ? new AgentSetupCheck(_host, _probe, locator, timeProvider)
            : new AgentSetupCheck(_host, _probe, locator, timeProvider,
                inspectRoot ?? AgentRunRootRules.HasReparsePointComponent, rootAttributes);
    }

    private IServiceCollection CreateWorkbenchServices(IConfiguration configuration)
    {
        var services = new ServiceCollection();
        services.AddSingleton(configuration);
        services.AddAgentWorkbench();
        services.AddSingleton<IAgentHostEnvironment>(_host);
        services.AddSingleton<IAgentRunRootProbe>(_probe);
        return services;
    }

    private static void AssertDataFolderExample(string fixStep)
    {
        Assert.Contains(@"%LOCALAPPDATA%\DeckFlow", fixStep);
        Assert.Contains("run store adds agent-runs under it", fixStep);
        Assert.DoesNotMatch(@"[\\/]agent-runs\b", fixStep);
    }

    private static void CreateDirectoryLink(string link, string target)
    {
        if (!OperatingSystem.IsWindows())
        {
            Directory.CreateSymbolicLink(link, target);
            return;
        }

        using var process = Process.Start(new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = $"/d /c mklink /J \"{link}\" \"{target}\"",
            UseShellExecute = false,
            CreateNoWindow = true
        })!;
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
    }

    private sealed class CountingRunRootProbe : IAgentRunRootProbe
    {
        public int Calls { get; private set; }

        public AgentRunRootVolume Volume { get; set; } = AgentRunRootVolume.LocalFixedNtfs;

        public AgentRunRootVolume GetVolume(string fullPath)
        {
            Calls++;
            return Volume;
        }
    }
}
