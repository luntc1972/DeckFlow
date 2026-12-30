using System.Diagnostics;
using System.Text.Json;
using DeckFlow.Studio.Extensions;
using DeckFlow.Studio.Services.Agent;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace DeckFlow.Studio.Tests.TestDoubles;

internal static class AgentRealCli
{
    internal static readonly TimeSpan ProcessTimeout = TimeSpan.FromMinutes(2);

    internal static async Task<(int ExitCode, JsonElement Envelope)> RunAsync(
        string cliPath, string runRoot, bool supervised, params string[] arguments)
    {
        var startInfo = new ProcessStartInfo(cliPath)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        foreach (var name in startInfo.Environment.Keys
            .Where(name => name.StartsWith("DECKFLOW_AGENT_", StringComparison.OrdinalIgnoreCase)).ToArray())
        {
            startInfo.Environment.Remove(name);
        }

        startInfo.Environment[IAgentHostEnvironment.RunRootVariable] = runRoot;
        if (supervised)
        {
            startInfo.Environment["DECKFLOW_AGENT_SUPERVISED"] = "1";
        }

        startInfo.ArgumentList.Add("agent");
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("The CLI did not start.");
        try
        {
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            await Task.WhenAll(stdout, stderr, process.WaitForExitAsync()).WaitAsync(ProcessTimeout);

            var output = await stdout;
            if (string.IsNullOrWhiteSpace(output))
            {
                throw new InvalidOperationException($"The CLI exited with code {process.ExitCode} without an envelope. {await stderr}");
            }

            return (process.ExitCode, JsonSerializer.Deserialize<JsonElement>(output));
        }
        finally
        {
            if (!process.HasExited)
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException) when (process.HasExited)
                {
                    // The process exited between the check and the kill.
                }

                await process.WaitForExitAsync().WaitAsync(ProcessTimeout);
            }
        }
    }

    internal static ServiceProvider BuildProvider(string cliPath, string runRoot,
        IAgentCliProcessStarter? starter = null)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["AgentWorkbench:CliPath"] = cliPath })
            .Build();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddAgentWorkbench();
        services.AddSingleton<IAgentHostEnvironment>(new RunRootHostEnvironment(runRoot));
        if (starter is not null)
        {
            services.AddSingleton<IAgentCliProcessStarter>(starter);
        }

        return services.BuildServiceProvider();
    }

    internal static string FindCli()
    {
        var framework = new FileInfo(typeof(AgentRealCli).Assembly.Location).Directory!;
        var configuration = framework.Parent!.Name;
        for (DirectoryInfo? directory = framework; directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "DeckFlow.sln")))
            {
                return Path.Combine(directory.FullName, "DeckFlow.CLI", "bin", configuration, framework.Name, "DeckFlow.CLI.exe");
            }
        }

        throw new InvalidOperationException($"Could not find DeckFlow.sln above the test assembly directory {framework.FullName}.");
    }

    private sealed class RunRootHostEnvironment(string runRoot) : IAgentHostEnvironment
    {
        private readonly SystemAgentHostEnvironment _host = new();

        /// <inheritdoc />
        public bool IsWindows => _host.IsWindows;

        /// <inheritdoc />
        public string? ProcessDirectory => _host.ProcessDirectory;

        /// <inheritdoc />
        public string? GetEnvironmentVariable(string name) => name == IAgentHostEnvironment.RunRootVariable
            ? runRoot
            : _host.GetEnvironmentVariable(name);
    }
}
