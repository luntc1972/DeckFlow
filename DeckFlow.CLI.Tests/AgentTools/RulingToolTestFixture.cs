using System.CommandLine;
using System.Text.Json;
using DeckFlow.CLI.AgentTools;
using DeckFlow.CLI.AgentTools.Rulings;
using DeckFlow.CLI.Tests.AgentTools.Rulings;
using Xunit;

namespace DeckFlow.Core.Tests.AgentTools;

internal sealed class RulingToolTestFixture : IDisposable
{
    private readonly RulingsTestFolder _folder = new();

    internal static DateTimeOffset SavedAt { get; } = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
    internal string FolderPath => _folder.Path;
    internal RulingsStore Store => new(FolderPath, new FixedTimeProvider(SavedAt));

    internal void Save(string card, string deck, bool waiting = false, RulingSavedBy savedBy = RulingSavedBy.Owner)
    {
        Store.Save(new RulingException
        {
            Name = card,
            Add = ["ramp"],
            Remove = ["wincons"],
            Reason = "Counts as ramp."
        }, waiting, deck, nameChecked: true, savedBy: savedBy);
    }

    internal Task<(int ExitCode, JsonElement Envelope)> InvokeAsync(string command, bool includeFolder = true,
        CancellationToken cancellationToken = default) =>
        InvokeAsync(command, new object(), includeFolder, cancellationToken);

    /// <summary>Invokes a tool with the supplied service registered in the test host.</summary>
    internal async Task<(int ExitCode, JsonElement Envelope)> InvokeAsync<TService>(string command, TService service,
        bool includeFolder = true, CancellationToken cancellationToken = default)
        where TService : class
    {
        using var host = new AgentToolTestHost();
        using var stdout = new StringWriter();
        string folderOption = includeFolder ? $" --rulings-dir \"{FolderPath}\"" : string.Empty;
        int exitCode = await host.InvokeAsync($"tool {command}{folderOption}", service, stdout)
            .WaitAsync(cancellationToken);
        using var json = JsonDocument.Parse(stdout.ToString());
        return (exitCode, json.RootElement.Clone());
    }

    /// <summary>Invokes a tool through the real host with explicit data and rulings folders.</summary>
    internal static async Task<(int ExitCode, JsonElement Envelope)> InvokeRealHostAsync(string command, string dataFolder,
        string rulingsFolder, string[]? options = null, CancellationToken cancellationToken = default)
    {
        using var stdout = new StringWriter();
        var root = new RootCommand
        {
            AgentToolCommands.Build(AgentToolHost.Build, (_, _) => Task.CompletedTask, _ => null,
                stdout, TextWriter.Null, TextReader.Null)
        };
        int exitCode = await AgentToolCommandLine.InvokeAsync(root,
            ["tool", command, "--data-dir", dataFolder, "--rulings-dir", rulingsFolder, .. options ?? []])
            .WaitAsync(cancellationToken);
        using var json = JsonDocument.Parse(stdout.ToString());
        return (exitCode, json.RootElement.Clone());
    }

    internal static JsonElement AssertSuccess((int ExitCode, JsonElement Envelope) result)
    {
        Assert.Equal(AgentToolExitCodes.Ok, result.ExitCode);
        Assert.True(result.Envelope.GetProperty("ok").GetBoolean());
        return result.Envelope.GetProperty("data");
    }

    internal static void AssertInputError((int ExitCode, JsonElement Envelope) result, string expectedMessage) =>
        Assert.Equal(expectedMessage, AssertInputError(result));

    /// <summary>Checks that the command returned an input error and returns its message.</summary>
    internal static string AssertInputError((int ExitCode, JsonElement Envelope) result)
    {
        Assert.Equal(AgentToolExitCodes.ToolError, result.ExitCode);
        Assert.False(result.Envelope.GetProperty("ok").GetBoolean());
        var error = result.Envelope.GetProperty("error");
        Assert.Equal("input", error.GetProperty("code").GetString());
        return Assert.IsType<string>(error.GetProperty("message").GetString());
    }

    /// <summary>Deletes the temporary rulings folder.</summary>
    public void Dispose() => _folder.Dispose();
}
