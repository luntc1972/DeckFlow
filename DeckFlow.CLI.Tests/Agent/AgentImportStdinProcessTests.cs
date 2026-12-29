using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DeckFlow.CLI.Agent;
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
            var startInfo = AgentCliProcess.CreateCliStartInfo(
                "tool", "diff", "--moxfield", "-", "--archidekt", targetPath, "--knowledge-source", "local");
            startInfo.Environment["MTG_DATA_DIR"] = directory.FullName;
            // A BOM also exercises the installed reader on hosts whose default console encoding is UTF-8.
            byte[] wireBytes = [.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes("1 Jötun Grunt\n99 Plains\n")];

            var (exitCode, stdout, stderr) = await AgentCliProcess.RunCliAsync(startInfo, wireBytes);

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

        var startInfo = AgentCliProcess.CreateCliStartInfo("agent", "import", fixture.RunId.ToString("D"), "--authorization", authorizationPath);
        startInfo.Environment["MTG_DATA_DIR"] = fixture.DataDirectory;
        startInfo.Environment.Remove("DECKFLOW_AGENT_SUPERVISED");
        startInfo.Environment.Remove("DECKFLOW_AGENT_RUN_ID");

        var (exitCode, stdout, stderr) = await AgentCliProcess.RunCliAsync(startInfo, wireBytes);

        Assert.True(exitCode == expectedExitCode,
            $"Expected exit code {expectedExitCode}, got {exitCode}. Stdout: {stdout} Stderr: {stderr}");
        using var envelope = JsonDocument.Parse(stdout);
        Assert.Equal(expectedError.ToString(), envelope.RootElement.GetProperty("error").GetProperty("code").GetString());
    }
}
