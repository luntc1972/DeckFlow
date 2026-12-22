using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DeckFlow.CLI.Agent;
using DeckFlow.CLI.Tests;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Tests.Agent.Fixtures;
using Xunit;

namespace DeckFlow.Core.Tests.Agent;

/// <summary>Exercises redirected stdin in a CLI child process.</summary>
public sealed class AgentImportStdinProcessTests
{
    /// <summary>Authorization for the BOM-prefixed wire bytes reaches the import budget gate.</summary>
    [Fact]
    public async Task Import_RedirectedBomStdinAuthorizedForWireBytes_PassesAuthorizationGate()
    {
        using var fixture = new AgentAnalyzeCommandFixture(proposals: 0, sealBudgetAtSystemTime: true);

        await AssertImportErrorAsync(fixture, authorizeWireBytes: true, AgentCommandExitCodes.Exhausted,
            AgentErrorCode.BudgetExhausted);

        Assert.Empty(fixture.State.AnalyzeVersions);
    }

    /// <summary>Authorization for the decoded text does not match the BOM-prefixed wire bytes.</summary>
    [Fact]
    public async Task Import_RedirectedBomStdinAuthorizedForDecodedText_RejectsNotAuthorized()
    {
        using var fixture = new AgentAnalyzeCommandFixture(proposals: 0, sealBudgetAtSystemTime: true);

        await AssertImportErrorAsync(fixture, authorizeWireBytes: false, AgentCommandExitCodes.Rejected,
            AgentErrorCode.ImportNotAuthorized);
    }

    /// <summary>Preserves a non-ASCII card name when reading a UTF-8 deck from stdin.</summary>
    [Fact]
    public async Task Diff_RedirectedUtf8Stdin_PreservesCardName()
    {
        var directory = Directory.CreateTempSubdirectory("DeckFlowCliDiff-");
        try
        {
            var targetPath = Path.Combine(directory.FullName, "target.txt");
            await File.WriteAllTextAsync(targetPath, "100 Plains\n");
            // Why: The local knowledge source requires this file to exist; diff does not read it.
            await File.WriteAllBytesAsync(Path.Combine(directory.FullName, "category-knowledge.db"), []);
            var startInfo = CreateCliStartInfo(
                "tool", "diff", "--moxfield", "-", "--archidekt", targetPath, "--knowledge-source", "local");
            startInfo.Environment["MTG_DATA_DIR"] = directory.FullName;
            // A BOM also exercises the installed reader on hosts whose default console encoding is UTF-8.
            byte[] wireBytes = [.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes("1 Jötun Grunt\n99 Plains\n")];

            var (exitCode, stdout, stderr) = await RunCliAsync(startInfo, wireBytes);

            Assert.True(exitCode == 0, $"Expected exit code 0, got {exitCode}. Stdout: {stdout} Stderr: {stderr}");
            using var envelope = JsonDocument.Parse(stdout);
            var card = Assert.Single(envelope.RootElement.GetProperty("data").GetProperty("toAdd").EnumerateArray());
            Assert.Equal("Jötun Grunt", card.GetProperty("name").GetString());
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static async Task AssertImportErrorAsync(AgentAnalyzeCommandFixture fixture, bool authorizeWireBytes,
        int expectedExitCode, AgentErrorCode expectedError)
    {
        var volume = new DriveInfoAgentRunRootProbe().GetVolume(fixture.DataDirectory);
        Assert.True(volume is AgentRunRootVolume.LocalFixedNtfs or AgentRunRootVolume.LocalLinux,
            $"The fixture data directory must be on a LocalFixedNtfs or LocalLinux volume: {fixture.DataDirectory} ({volume}).");

        var json = AgentAnalyzeCommandFixture.DeckJson();
        var textBytes = Encoding.UTF8.GetBytes(json);
        byte[] wireBytes = [.. Encoding.UTF8.Preamble, .. textBytes];
        var hash = Convert.ToHexStringLower(SHA256.HashData(authorizeWireBytes ? wireBytes : textBytes));
        var authorizationPath = fixture.Authorize(json, hash: hash);

        var startInfo = CreateCliStartInfo("agent", "import", fixture.RunId.ToString("D"), "--authorization", authorizationPath);
        startInfo.Environment["MTG_DATA_DIR"] = fixture.DataDirectory;
        startInfo.Environment.Remove("DECKFLOW_AGENT_SUPERVISED");
        startInfo.Environment.Remove("DECKFLOW_AGENT_RUN_ID");

        var (exitCode, stdout, stderr) = await RunCliAsync(startInfo, wireBytes);

        Assert.True(exitCode == expectedExitCode,
            $"Expected exit code {expectedExitCode}, got {exitCode}. Stdout: {stdout} Stderr: {stderr}");
        using var envelope = JsonDocument.Parse(stdout);
        Assert.Equal(expectedError.ToString(), envelope.RootElement.GetProperty("error").GetProperty("code").GetString());
    }

    private static ProcessStartInfo CreateCliStartInfo(params string[] arguments)
    {
        var configuration = new FileInfo(typeof(AgentImportStdinProcessTests).Assembly.Location).Directory!.Parent!.Name;
        var cliPath = Path.Combine(AgentStdinEncodingTests.GetRepoRoot(), "DeckFlow.CLI", "bin", configuration,
            "net10.0", "DeckFlow.CLI.dll");
        Assert.True(File.Exists(cliPath), $"The CLI build is missing: {cliPath}");

        var startInfo = new ProcessStartInfo
        {
            FileName = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet",
            ArgumentList = { cliPath },
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8
        };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        return startInfo;
    }

    private static async Task<(int ExitCode, string Stdout, string Stderr)> RunCliAsync(ProcessStartInfo startInfo, byte[] wireBytes)
    {
        using var process = Process.Start(startInfo);
        Assert.NotNull(process);

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
        var stderr = process.StandardError.ReadToEndAsync(timeout.Token);
        try
        {
            await process.StandardInput.BaseStream.WriteAsync(wireBytes, timeout.Token);
            process.StandardInput.Close();
            await Task.WhenAll(process.WaitForExitAsync(timeout.Token), stdout, stderr);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }

            throw new TimeoutException("The CLI child process did not finish within 60 seconds.");
        }

        return (process.ExitCode, await stdout, await stderr);
    }
}
