using System.Security.Cryptography;
using System.Text.Json;
using DeckFlow.CLI.Agent;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Tests.Agent.Fixtures;
using Xunit;

namespace DeckFlow.Core.Tests.Agent;

public sealed partial class AgentCommandTests
{
    private static readonly TimeSpan RejectProcessSetupTimeout = TimeSpan.FromSeconds(60);

    /// <summary>Reasons that must survive operating-system argument passing and CLI parsing.</summary>
    public static TheoryData<string> RejectProcessReasons => new()
    {
        "Keep the original deck.",
        "--help",
        "-x",
        "/mnt/c/deck",
        "C:\\deck\\",
        "Keep \"this\" path\\",
        "Keep this.\nTry again.",
        "Jötun, für später",
        " \tKeep it.\t ",
        "Keep $HOME; <this> & that | $(text) -- literally",
        new string('x', 2048)
    };

    /// <summary>Reads the exact reason from a fresh open of the run store after the child exits.</summary>
    [Theory]
    [MemberData(nameof(RejectProcessReasons))]
    public async Task Reject_ReasonThroughRealProcess_IsStoredUnchanged(string reason)
    {
        using var run = new Fixture();
        await run.InitAsync().WaitAsync(RejectProcessSetupTimeout);
        var previewId = await run.PreviewCutAsync().WaitAsync(RejectProcessSetupTimeout);
        var hash = run.State.RevisionPreviews[previewId];

        AssertOk(await RejectThroughProcessAsync(run, previewId, hash, reason), "reject");

        var decision = Assert.Single(run.State.Decisions);
        Assert.Equal(AgentOperation.Reject, decision.Operation);
        Assert.Equal(reason, decision.Rationale);
    }

    /// <summary>Rejects a mismatched preview hash without recording a decision or replacing the preview.</summary>
    [Fact]
    public async Task Reject_WrongHashThroughRealProcess_StoresNothing()
    {
        using var run = new Fixture();
        await run.InitAsync().WaitAsync(RejectProcessSetupTimeout);
        var previewId = await run.PreviewCutAsync().WaitAsync(RejectProcessSetupTimeout);
        var before = run.State;
        var hash = before.RevisionPreviews[previewId];
        var wrongHash = Convert.ToHexStringLower(SHA256.HashData("different preview"u8));
        Assert.NotEqual(hash, wrongHash);
        Assert.Empty(before.Decisions);
        Assert.Equal(run.InitialId, before.CurrentRevisionId);

        var result = await RejectThroughProcessAsync(run, previewId, wrongHash, "Keep the original deck.");

        AssertError(result, "reject", nameof(AgentErrorCode.StaleRevision), AgentCommandExitCodes.Rejected);
        var after = run.State;
        Assert.Empty(after.Decisions);
        Assert.Equal(before.CurrentRevisionId, after.CurrentRevisionId);
        Assert.Equal(hash, after.RevisionPreviews[previewId]);
        Assert.Equal(before.RevisionPreviews.Count, after.RevisionPreviews.Count);
    }

    private static async Task<CommandResult> RejectThroughProcessAsync(Fixture run, string previewId, string hash, string reason)
    {
        var volume = new DriveInfoAgentRunRootProbe().GetVolume(run.Root);
        Assert.True(volume is AgentRunRootVolume.LocalFixedNtfs or AgentRunRootVolume.LocalLinux,
            $"The fixture data directory must be on a LocalFixedNtfs or LocalLinux volume: {run.Root} ({volume}).");

        var startInfo = AgentCliProcess.CreateCliStartInfo(
            "agent", "reject", run.RunId, previewId, "--expected-preview-hash", hash, "--", reason);
        startInfo.Environment["MTG_DATA_DIR"] = run.Root;
        startInfo.Environment.Remove("DECKFLOW_AGENT_SUPERVISED");
        startInfo.Environment.Remove("DECKFLOW_AGENT_RUN_ID");

        var (exitCode, stdout, stderr) = await AgentCliProcess.RunCliAsync(startInfo, wireBytes: null);

        Assert.True(!string.IsNullOrWhiteSpace(stdout), $"The CLI returned no envelope (exit code {exitCode}). Stderr: {stderr}");
        using var envelope = JsonDocument.Parse(stdout);
        return new CommandResult(exitCode, envelope.RootElement.Clone());
    }
}
