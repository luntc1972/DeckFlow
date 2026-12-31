using System.Collections.Concurrent;
using System.CommandLine;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using DeckFlow.CLI.Agent;
using DeckFlow.CLI.AgentTools;
using DeckFlow.CLI.AgentTools.Commands;
using DeckFlow.CLI.AgentTools.Dto;
using DeckFlow.CLI.CategoryKnowledgeApi;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Bracket;
using DeckFlow.Core.CutLab;
using DeckFlow.Core.Diffing;
using DeckFlow.Core.Integration.Scryfall;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Tests.Agent.Fixtures;
using DeckFlow.Core.Tests.AgentTools;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Loading;
using DeckFlow.Core.Manabase;
using DeckFlow.Core.Models;
using DeckFlow.Core.Reporting;
using DeckFlow.Hosting.Http;
using DeckFlow.Web.Models;
using DeckFlow.Web.Services;
using DeckFlow.Web.Services.CutLab;
using DeckFlow.Web.Services.FeatureFlags;
using DeckFlow.Web.Services.Goldfish;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using DeckFlow.Core.Analysis;
using DeckFlow.Core.Analysis.Comparison;
using DeckFlow.Core.Commander;
using DeckFlow.Core.Analysis.Packets;

namespace DeckFlow.Core.Tests.Agent;

public sealed partial class AgentCommandTests
{
    private static readonly Guid Commander = Guid.Parse("00000000-0000-0000-0000-000000000001");
    private static readonly Guid Land = Guid.Parse("00000000-0000-0000-0000-000000000002");
    private static readonly Guid Cut = Guid.Parse("00000000-0000-0000-0000-000000000003");

    /// <summary>Verifies that preview parses the selected file like a change sent on stdin.</summary>
    [Fact]
    public async Task Preview_InputFileInInputDir_ParsesLikeStdin()
    {
        using var run = new Fixture();
        await run.InitAsync();
        var input = Change(run.InitialId, removes: [Card(Cut)], rationale: "Cut the test card.");
        var stdin = AssertOk(await run.InvokeAsync(input, "preview", run.RunId), "preview");
        run.EnvironmentOverrides["DECKFLOW_AGENT_INPUT_DIR"] = run.Root;
        File.WriteAllText(Path.Combine(run.Root, "changes.json"), input);

        var file = AssertOk(await run.InvokeAsync("{", "preview", run.RunId, "--input", "changes.json"), "preview");

        var stdinData = stdin.GetProperty("data");
        var fileData = file.GetProperty("data");
        Assert.Equal(stdinData.GetProperty("changes").GetRawText(), fileData.GetProperty("changes").GetRawText());
        Assert.Equal(stdinData.GetProperty("untrusted").GetRawText(), fileData.GetProperty("untrusted").GetRawText());
    }

    /// <summary>Verifies that preview rejects path syntax before attempting to read a file.</summary>
    [Theory]
    [InlineData("../x.json")]
    [InlineData("sub/x.json")]
    [InlineData("sub\\x.json")]
    [InlineData("/x.json")]
    [InlineData("/mnt/c/x.json")]
    [InlineData("C:x.json")]
    [InlineData(".")]
    [InlineData("..")]
    public async Task Preview_InputNameWithDirectory_RejectsInvalidInput(string name)
    {
        using var run = new Fixture();
        await run.InitAsync();
        run.EnvironmentOverrides["DECKFLOW_AGENT_INPUT_DIR"] = run.Root;

        var result = await run.InvokeAsync(Change(run.InitialId), "preview", run.RunId, "--input", name);

        AssertError(result, "preview", "MalformedInput", AgentCommandExitCodes.MalformedInput);
        Assert.Equal("--input requires a plain file name.", Text(result.Json.GetProperty("error"), "message"));
    }

    /// <summary>Verifies that preview file input requires a configured session input directory.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task Preview_InputWithoutInputDirEnv_RejectsInvalidInput(string? inputDir)
    {
        using var run = new Fixture();
        await run.InitAsync();
        if (inputDir is not null)
        {
            run.EnvironmentOverrides["DECKFLOW_AGENT_INPUT_DIR"] = inputDir;
        }

        var result = await run.InvokeAsync(Change(run.InitialId), "preview", run.RunId, "--input", "changes.json");

        AssertError(result, "preview", "MalformedInput", AgentCommandExitCodes.MalformedInput);
    }

    /// <summary>Verifies that preview rejects a file name missing from the session input directory.</summary>
    [Fact]
    public async Task Preview_InputMissingFile_RejectsInvalidInput()
    {
        using var run = new Fixture();
        await run.InitAsync();
        const string sentinel = "preview-missing-file-sentinel";
        run.EnvironmentOverrides["DECKFLOW_AGENT_INPUT_DIR"] = run.Root;
        File.WriteAllText(Path.Combine(run.Root, "other.json"), Change(run.InitialId, removes: [Card(Cut)], rationale: sentinel));

        var result = await run.InvokeAsync("", "preview", run.RunId, "--input", "missing.json");

        AssertError(result, "preview", "MalformedInput", AgentCommandExitCodes.MalformedInput);
        Assert.DoesNotContain(sentinel, result.Json.GetRawText());
    }

    /// <summary>Verifies that preview rejects a directory selected as an input file.</summary>
    [Fact]
    public async Task Preview_InputNameIsDirectory_RejectsInvalidInput()
    {
        using var run = new Fixture();
        await run.InitAsync();
        const string sentinel = "preview-directory-file-sentinel";
        run.EnvironmentOverrides["DECKFLOW_AGENT_INPUT_DIR"] = run.Root;
        var directory = Directory.CreateDirectory(Path.Combine(run.Root, "changes.json"));
        File.WriteAllText(Path.Combine(directory.FullName, "nested.json"), Change(run.InitialId, removes: [Card(Cut)], rationale: sentinel));

        var result = await run.InvokeAsync("", "preview", run.RunId, "--input", "changes.json");

        AssertError(result, "preview", "MalformedInput", AgentCommandExitCodes.MalformedInput);
        Assert.DoesNotContain(sentinel, result.Json.GetRawText());
        Assert.Equal("--input requires a regular file directly in DECKFLOW_AGENT_INPUT_DIR.",
            Text(result.Json.GetProperty("error"), "message"));
    }

    /// <summary>Verifies that preview rejects a symbolic link to a file outside the session input directory.</summary>
    [Fact]
    public async Task Preview_InputSymlinkInInputDir_RejectsInvalidInput()
    {
        using var run = new Fixture();
        await run.InitAsync();
        const string sentinel = "preview-symlink-target-sentinel";
        var inputDir = Directory.CreateDirectory(Path.Combine(run.Root, "input")).FullName;
        run.EnvironmentOverrides["DECKFLOW_AGENT_INPUT_DIR"] = inputDir;
        var targetPath = Path.Combine(run.Root, "outside.json");
        File.WriteAllText(targetPath, Change(run.InitialId, removes: [Card(Cut)], rationale: sentinel));
        try
        {
            File.CreateSymbolicLink(Path.Combine(inputDir, "changes.json"), targetPath);
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException or PlatformNotSupportedException)
        {
            throw Xunit.Sdk.SkipException.ForSkip($"Cannot create a file symbolic link for the preview input test: {exception.Message}");
        }

        var result = await run.InvokeAsync("", "preview", run.RunId, "--input", "changes.json");

        AssertError(result, "preview", "MalformedInput", AgentCommandExitCodes.MalformedInput);
        Assert.DoesNotContain(sentinel, result.Json.GetRawText());
    }

    /// <summary>Verifies that preview file input uses the same byte limit as stdin.</summary>
    [Fact]
    public async Task Preview_InputFileOverCap_RejectsInvalidInput()
    {
        using var run = new Fixture();
        await run.InitAsync();
        run.EnvironmentOverrides["DECKFLOW_AGENT_INPUT_DIR"] = run.Root;
        // Why: Valid JSON with trailing whitespace isolates the byte cap from parser rejection.
        var input = Change(run.InitialId, removes: [Card(Cut)]).PadRight(256 * 1024 + 1);
        File.WriteAllText(Path.Combine(run.Root, "changes.json"), input);

        var result = await run.InvokeAsync("", "preview", run.RunId, "--input", "changes.json");

        Assert.Equal("The change set exceeds 256 KiB.", AssertSetupError(result, "preview", run.Root));
    }

    /// <summary>Verifies that a malformed input file does not expose its contents or resolved path.</summary>
    [Fact]
    public async Task Preview_InputRejection_DoesNotEchoFileContent()
    {
        using var run = new Fixture();
        await run.InitAsync();
        const string sentinel = "preview-secret-sentinel";
        run.EnvironmentOverrides["DECKFLOW_AGENT_INPUT_DIR"] = run.Root;
        var path = Path.Combine(run.Root, "changes.json");
        File.WriteAllText(path, sentinel);

        var result = await run.InvokeAsync("", "preview", run.RunId, "--input", "changes.json");

        AssertError(result, "preview", "MalformedInput", AgentCommandExitCodes.MalformedInput);
        var message = Text(result.Json.GetProperty("error"), "message");
        Assert.DoesNotContain(sentinel, message);
        Assert.DoesNotContain(path, message);
    }

    [Theory]
    [InlineData("{")]
    [InlineData("""{"adds":[],"removes":[]}""")]
    [InlineData("""{"baseRevisionId":12,"adds":[],"removes":[]}""")]
    [InlineData("unknown")]
    [InlineData("oversized")]
    public async Task Command_MalformedChange_StableErrorEnvelope(string payload)
    {
        using var run = new Fixture();
        await run.InitAsync();
        var input = payload switch
        {
            "unknown" => $$"""{"baseRevisionId":"{{run.InitialId}}","adds":[],"removes":[],"authorization":"extra"}""",
            "oversized" => new string(' ', 256 * 1024 + 1),
            _ => payload
        };

        var result = await run.InvokeAsync(input, "preview", run.RunId);
        AssertError(result, "preview", "MalformedInput", AgentCommandExitCodes.MalformedInput);
        Assert.Equal(run.RunId, Text(result.Json, "runId"));
        Assert.Equal(run.InitialId, result.Json.GetProperty("revisionId").GetGuid());
        Assert.Equal(JsonValueKind.Null, result.Json.GetProperty("data").ValueKind);
        Assert.Empty(run.State.Reservations);
        Assert.Empty(run.State.RevisionPreviews);
    }

    [Fact]
    public async Task Command_UnknownTool_Rejects()
    {
        using var run = new Fixture();
        await run.InitAsync();
        var result = await run.InvokeAsync("", "observe", run.RunId, run.InitialId.ToString("D"), "primer");
        AssertError(result, "observe", nameof(AgentErrorCode.ObservationUnsupported), AgentCommandExitCodes.Rejected);
        Assert.Empty(run.State.Reservations);
        Assert.Equal(0, run.ProviderCalls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Command_ExhaustedBudget_OnlySafeOperations(bool deadline)
    {
        using var run = new Fixture(proposals: deadline ? 10 : 2);
        await run.InitAsync();
        var preview = await run.PreviewCutAsync();
        var applied = await run.InvokeAsync("", "apply", run.RunId, preview);
        AssertOk(applied, "apply");
        var current = run.State.CurrentRevisionId;
        var pending = AssertOk(await run.InvokeAsync(Change(current), "preview", run.RunId), "preview");
        var pendingId = Text(pending, "previewId");
        if (deadline)
        {
            run.Clock.Now = run.State.RunSpec.Authorization.Budget.Deadline;
        }

        var error = deadline ? nameof(AgentErrorCode.DeadlineExpired) : nameof(AgentErrorCode.BudgetExhausted);
        var currentText = current.ToString("D");
        var initialText = run.InitialId.ToString("D");
        var reservations = run.State.Reservations.Count;
        foreach (var command in new[]
        {
            new[] { "observe", run.RunId, currentText, "commander-categories" },
            new[] { "discover", run.RunId, currentText, "--role", "ramp" },
            new[] { "preview", run.RunId },
            new[] { "apply", run.RunId, pendingId },
            new[] { "rollback", run.RunId, currentText, initialText }
        })
        {
            if (!deadline && (command[0] is "preview" or "apply"))
            {
                continue;
            }

            var result = await run.InvokeAsync(Change(current), command);
            AssertError(result, command[0], error, AgentCommandExitCodes.Exhausted);
        }

        if (!deadline)
        {
            var replay = AssertOk(await run.InvokeAsync(Change(current), "preview", run.RunId), "preview");
            Assert.Equal(pendingId, Text(replay, "previewId"));
            Assert.Equal(reservations, run.State.Reservations.Count);
            var newPreview = await run.InvokeAsync(Change(current, removes: [Card(Land)]), "preview", run.RunId);
            AssertError(newPreview, "preview", nameof(AgentErrorCode.BudgetExhausted), AgentCommandExitCodes.Exhausted);

            using var applyRun = new Fixture(proposals: 1, acceptedRevisions: 1);
            await applyRun.InitAsync();
            var lastPreview = await applyRun.PreviewCutAsync();
            AssertOk(await applyRun.InvokeAsync("", "apply", applyRun.RunId, lastPreview), "apply");
            AssertError(await applyRun.InvokeAsync("", "apply", applyRun.RunId, lastPreview),
                "apply", nameof(AgentErrorCode.BudgetExhausted), AgentCommandExitCodes.Exhausted);
        }

        AssertOk(await run.InvokeAsync("", "status", run.RunId), "status");
        AssertOk(await run.InvokeAsync("", "reject", run.RunId, pendingId, "Keep the applied revision."), "reject");
        Assert.Equal(reservations, run.State.Reservations.Count);
        Assert.Equal(0, run.ProviderCalls);

        // Finish and rollback both work after exhaustion. A finalized run is read-only,
        // so verify the rollback on an independently exhausted run below.
        AssertOk(await run.InvokeAsync("", "finish", run.RunId), "finish");
        Assert.Equal(current, run.State.Finalization!.SelectedRevisionId);

        using var rollbackRun = new Fixture(proposals: deadline ? 10 : 2);
        await rollbackRun.InitAsync();
        var rollbackPreview = await rollbackRun.PreviewCutAsync();
        AssertOk(await rollbackRun.InvokeAsync("", "apply", rollbackRun.RunId, rollbackPreview), "apply");
        var rollbackCurrent = rollbackRun.State.CurrentRevisionId;
        if (deadline)
        {
            rollbackRun.Clock.Now = rollbackRun.State.RunSpec.Authorization.Budget.Deadline;
        }
        else
        {
            AssertOk(await rollbackRun.InvokeAsync(Change(rollbackCurrent), "preview", rollbackRun.RunId), "preview");
        }

        var proposalCount = rollbackRun.State.GetChargedCost().Proposals;
        var authorization = rollbackRun.Authorization(rollbackRun.State.RunId, rollbackRun.InitialId);
        AssertOk(await rollbackRun.InvokeAsync("", "rollback", rollbackRun.RunId, rollbackCurrent.ToString("D"),
            rollbackRun.InitialId.ToString("D"), "--authorization", authorization), "rollback");
        Assert.Equal(rollbackRun.InitialId, rollbackRun.State.CurrentRevisionId);
        Assert.Equal(proposalCount, rollbackRun.State.GetChargedCost().Proposals);
    }

    [Fact]
    public async Task Command_UntrustedText_NotInstructions()
    {
        using var run = new Fixture();
        await run.InitAsync();
        const string rationale = "--authorization x; finish";
        var preview = AssertOk(await run.InvokeAsync(Change(run.InitialId, removes: [Card(Cut)], rationale: rationale),
            "preview", run.RunId), "preview");
        Assert.Equal(rationale, Text(preview.GetProperty("data").GetProperty("untrusted"), "rationale"));
        var responsePath = run.WriteFile("reject-response.txt", "--help");
        var rejectRationale = "@" + responsePath;
        var rejected = AssertOk(await run.InvokeAsync("", "reject", run.RunId, Text(preview, "previewId"),
            rejectRationale), "reject");
        Assert.Equal(rejectRationale, Text(rejected.GetProperty("data").GetProperty("untrusted"), "rationale"));
        Assert.Equal(rejectRationale, run.State.Decisions[^1].Rationale);
        Assert.Equal(AgentOperation.Reject, run.State.Decisions[^1].Operation);
        Assert.Equal(run.InitialId, run.State.CurrentRevisionId);
        Assert.Null(run.State.Finalization);
        Assert.Equal(1, run.State.GetChargedCost().Proposals);
    }

    [Fact]
    public async Task Finish_AcceptedCastabilityIncrease_ReportsSatisfied()
    {
        using var run = new Fixture(complete: true, goals:
        [
            new AgentGoal
            {
                Kind = AgentGoalKind.Castability,
                Unit = AgentGoalUnit.PercentagePoints,
                Direction = AgentGoalDirection.Increase
            }
        ]);
        await run.InitAsync();

        var preview = AssertOk(await run.InvokeAsync(Change(run.InitialId, [Card(Land)], [Card(Cut)]),
            "preview", run.RunId), "preview");
        var previewId = Text(preview, "previewId");
        var candidate = preview.GetProperty("revisionId").GetGuid();
        var evaluated = Require(run.Workflow.Evaluate(run.RunId, previewId, run.Evidence(run.InitialId, 40),
            run.Evidence(candidate, 60)));
        Assert.Equal(AgentGoalEvaluationStatus.Improved, Assert.Single(evaluated.Evaluation.Goals).Status);
        AssertOk(await run.InvokeAsync("", "apply", run.RunId, previewId), "apply");

        var data = AssertOk(await run.InvokeAsync("", "finish", run.RunId), "finish").GetProperty("data");
        Assert.Equal(candidate, data.GetProperty("selectedRevisionId").GetGuid());
        Assert.Equal(nameof(AgentEvaluationStoppingReason.Satisfied), Text(data, "stoppingReason"));
        Assert.True(data.GetProperty("strategicallyComplete").GetBoolean());
        Assert.Empty(data.GetProperty("unmetRequirements").EnumerateArray());
    }

    [Fact]
    public async Task Finish_AcceptedEditWithUnmetGoal_RecordsNoStoppingReason()
    {
        using var run = new Fixture(complete: true, goals:
        [
            new AgentGoal
            {
                Kind = AgentGoalKind.Castability,
                Unit = AgentGoalUnit.PercentagePoints,
                Direction = AgentGoalDirection.Increase,
                Floor = 70
            }
        ]);
        await run.InitAsync();

        var blocked = await run.InvokeAsync("", "finish", run.RunId);
        AssertError(blocked, "finish", nameof(AgentErrorCode.NoEligibleRevision), AgentCommandExitCodes.Rejected);
        Assert.Equal(JsonValueKind.Null, blocked.Json.GetProperty("data").ValueKind);
        var status = blocked.Json.GetProperty("status");
        Assert.Equal(run.InitialId, status.GetProperty("currentRevisionId").GetGuid());
        var unknown = Assert.Single(status.GetProperty("unmetRequirements").EnumerateArray());
        Assert.Equal("Castability", Text(unknown, "kind"));
        Assert.Equal("Unknown", Text(unknown, "status"));
        Assert.False(string.IsNullOrWhiteSpace(Text(unknown, "reason")));
        Assert.Null(run.State.Finalization);

        var expected = AssertOk(await run.InvokeAsync(Change(run.InitialId, [Card(Land)], [Card(Cut)]),
            "preview", run.RunId), "preview");
        var previewId = Text(expected, "previewId");
        var candidate = expected.GetProperty("revisionId").GetGuid();
        var evaluated = Require(run.Workflow.Evaluate(run.RunId, previewId, run.Evidence(run.InitialId, 40),
            run.Evidence(candidate, 60)));
        Assert.Equal(AgentEvaluationDecision.Accepted, evaluated.Evaluation.Decision);
        Assert.Null(evaluated.Evaluation.StoppingReason);
        AssertOk(await run.InvokeAsync("", "apply", run.RunId, previewId), "apply");

        var data = AssertOk(await run.InvokeAsync("", "finish", run.RunId), "finish").GetProperty("data");
        Assert.True(data.GetProperty("ruleValid").GetBoolean());
        Assert.Equal(JsonValueKind.Null, data.GetProperty("stoppingReason").ValueKind);
        Assert.False(data.GetProperty("strategicallyComplete").GetBoolean());
        Assert.Equal(candidate, data.GetProperty("selectedRevisionId").GetGuid());
        var unmet = Assert.Single(data.GetProperty("unmetRequirements").EnumerateArray());
        Assert.Equal("Castability", Text(unmet, "kind"));
        Assert.False(unmet.GetProperty("meetsBounds").GetBoolean());
        Assert.False(string.IsNullOrWhiteSpace(Text(unmet, "reason")));
        Assert.Equal(0, run.ProviderCalls);

        var decision = Assert.Single(run.State.Decisions, decision => decision.Operation == AgentOperation.Finish);
        var blob = run.Store.ReadBlob(run.RunId, Assert.Single(decision.EvidenceHashes));
        Assert.Null(blob.Error);
        var stored = blob.Value.Deserialize<AgentEvaluationResult>(AgentCommandJson.Stored);
        Assert.NotNull(stored);
        Assert.Null(stored.StoppingReason);
        Assert.Null(Require(run.Store.BuildOutcome(run.RunId)).StoppingReason);
    }

    [Fact]
    public async Task Finish_InitialRevisionReportsComputedDeckHash()
    {
        using var run = new Fixture(complete: true);
        await run.InitAsync();

        var expected = AgentRunStore.RevisionContentHash(run.Spec.InitialDeck);
        Assert.Equal(expected, run.State.RunSpec.Authorization.InputHash);

        var finish = AssertOk(await run.InvokeAsync("", "finish", run.RunId), "finish").GetProperty("data");
        Assert.Equal(run.InitialId, finish.GetProperty("selectedRevisionId").GetGuid());
        Assert.Equal(expected, Text(finish, "deckHash"));
    }

    [Fact]
    public async Task Init_CandidateBoardsInRunSpec_ReloadsInInputOrder()
    {
        using var run = new Fixture();
        var spec = JsonSerializer.SerializeToNode(run.Spec, AgentCommandJson.Output)!.AsObject();
        spec["candidateBoards"] = JsonNode.Parse($$"""
            [
              {"kind":"Considering","cardIds":["{{Cut:D}}","{{Land:D}}"]},
              {"kind":"Maybeboard","cardIds":["{{Land:D}}"]}
            ]
            """);
        File.WriteAllText(run.SpecPath, spec.ToJsonString());

        await run.InitAsync();

        var stored = run.State.RunSpec;
        Assert.NotNull(stored.CandidateBoards);
        Assert.Collection(stored.CandidateBoards,
            board =>
            {
                Assert.Equal(AgentCandidateBoardKind.Considering, board.Kind);
                Assert.Equal(new[] { Cut, Land }, board.CardIds);
            },
            board =>
            {
                Assert.Equal(AgentCandidateBoardKind.Maybeboard, board.Kind);
                Assert.Equal(new[] { Land }, board.CardIds);
            });
    }

    [Fact]
    public async Task Init_OmittedCandidateBoards_AcceptsRunWithoutBoards()
    {
        using var run = new Fixture();
        var spec = JsonSerializer.SerializeToNode(run.Spec, AgentCommandJson.Output)!.AsObject();
        spec.Remove("candidateBoards");
        File.WriteAllText(run.SpecPath, spec.ToJsonString());

        await run.InitAsync();

        Assert.Null(run.State.RunSpec.CandidateBoards);
        Assert.Equal(AgentPoolMode.OriginalOnly, run.State.RunSpec.Pool.Mode);
    }

    [Fact]
    public async Task Init_MisspelledCandidateBoards_RejectsUnknownProperty()
    {
        using var run = new Fixture();
        var spec = JsonSerializer.SerializeToNode(run.Spec, AgentCommandJson.Output)!.AsObject();
        spec.Remove("candidateBoards");
        spec["candidateBoads"] = new JsonArray();
        File.WriteAllText(run.SpecPath, spec.ToJsonString());

        AssertError(await run.InvokeAsync("", "init", run.SpecPath, run.BudgetPath),
            "init", "MalformedInput", AgentCommandExitCodes.MalformedInput);
    }

    [Fact]
    public void SerializeCatalog_LegacyFixtureCards_MatchesLegacyBlobBytes()
    {
        const string expected = """{"cards":{"00000000-0000-0000-0000-000000000001":{"commanderFacts":{"faceTexts":[],"keywords":[],"oracleText":"","typeLine":"Legendary Creature \u2014 Human"},"legality":{"colorIdentity":["U"],"isBanned":false,"isSingletonExempt":false,"maxCopies":null},"name":"Fixture Commander"},"00000000-0000-0000-0000-000000000002":{"commanderFacts":null,"legality":{"colorIdentity":["U"],"isBanned":false,"isSingletonExempt":true,"maxCopies":null},"name":"Island"},"00000000-0000-0000-0000-000000000003":{"commanderFacts":null,"legality":{"colorIdentity":["U"],"isBanned":false,"isSingletonExempt":false,"maxCopies":null},"name":"Fixture Cut"}},"kind":"deckflow.agent.card-catalog.v2"}""";
        const string expectedHash = "a590bd0ba25926dc9a3366a74d084e92e90571f3f30817a78b2dbcb913cb2f37";
        var catalog = new AgentRunCardCatalog(AgentRunCardCatalog.BlobKind,
            new Dictionary<Guid, AgentRunCatalogCard>
            {
                [Guid.Parse("00000000-0000-0000-0000-000000000001")] = new()
                {
                    Name = "Fixture Commander",
                    CommanderFacts = new AgentCommanderFacts
                    {
                        TypeLine = "Legendary Creature — Human",
                        OracleText = "",
                        Keywords = [],
                        FaceTexts = []
                    },
                    Legality = Legality(false)
                },
                [Guid.Parse("00000000-0000-0000-0000-000000000002")] = new()
                {
                    Name = "Island",
                    Legality = Legality(true)
                },
                [Guid.Parse("00000000-0000-0000-0000-000000000003")] = new()
                {
                    Name = "Fixture Cut",
                    Legality = Legality(false)
                }
            });

        var bytes = AgentRunStore.Canonicalize(JsonSerializer.SerializeToElement(catalog, AgentCommandJson.Stored));

        Assert.Equal(expected, System.Text.Encoding.UTF8.GetString(bytes));
        Assert.Equal(expectedHash, AgentHash.Sha256(bytes));

        static DeckFlow.Core.Modular.ModularCardLegalityFacts Legality(bool singletonExempt) => new()
        {
            ColorIdentity = ["U"],
            IsBanned = false,
            IsSingletonExempt = singletonExempt
        };
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [InlineData(null)]
    public void SerializeCatalog_HasPowerToughness_OmitsNullAndRoundTrips(bool? hasPowerToughness)
    {
        var cardId = Guid.Parse("00000000-0000-0000-0000-000000000001");
        var catalog = new AgentRunCardCatalog(AgentRunCardCatalog.BlobKind,
            new Dictionary<Guid, AgentRunCatalogCard>
            {
                [cardId] = new()
                {
                    Name = "Fixture Commander",
                    CommanderFacts = new AgentCommanderFacts { HasPowerToughness = hasPowerToughness }
                }
            });

        var bytes = AgentRunStore.Canonicalize(JsonSerializer.SerializeToElement(catalog, AgentCommandJson.Stored));

        using var document = JsonDocument.Parse(bytes);
        var commanderFacts = document.RootElement.GetProperty("cards").GetProperty(cardId.ToString())
            .GetProperty("commanderFacts");
        Assert.Equal(hasPowerToughness.HasValue, commanderFacts.TryGetProperty("hasPowerToughness", out _));

        var restored = JsonSerializer.Deserialize<AgentRunCardCatalog>(bytes, AgentCommandJson.Stored);
        Assert.Equal(hasPowerToughness, restored!.Cards[cardId].CommanderFacts!.HasPowerToughness);
    }

    [Fact]
    public void Open_VersionOneStateWithoutCandidateBoards_Loads()
    {
        using var run = new Fixture();
        var (runId, _) = WriteLegacyStateFixture(run);
        var loaded = Require(run.Store.Open(runId));
        Assert.Equal(1, loaded.SchemaVersion);
        Assert.Equal(1, loaded.RunSpec.SchemaVersion);
        Assert.Null(loaded.RunSpec.CandidateBoards);
    }

    /// <summary>Re-serializes the checked-in legacy state and verifies its original canonical payload and hash.</summary>
    [Fact]
    public void SerializeState_LegacyFixture_MatchesCanonicalBytesAndSha256()
    {
        using var run = new Fixture();
        var (runId, state) = WriteLegacyStateFixture(run);
        var loaded = Require(run.Store.Open(runId));
        var bytes = AgentRunStore.Canonicalize(JsonSerializer.SerializeToElement(loaded, AgentRunStore.JsonOptions));

        using var fixture = JsonDocument.Parse(state);
        var payload = fixture.RootElement.GetProperty("payload");
        Assert.Equal(System.Text.Encoding.UTF8.GetBytes(payload.GetRawText()), bytes);
        Assert.Equal(fixture.RootElement.GetProperty("sha256").GetString(), AgentHash.Sha256(bytes));
    }

    private static (string RunId, string State) WriteLegacyStateFixture(Fixture run)
    {
        const string runId = "11a10755-7f0f-4b90-ace4-3dbdacca40df";
        // This fixture was emitted by the bffdb93b writer.
        const string state = """{"sha256":"36dbc281f9ab707f782e33ab9a8102017e4c369e2152a5efb172e8b7982655f5","payload":{"analyzeVersions":{},"blobHashes":["76198b6fa3080d2b651498fba7b16ad94fc1495340cac5313b4b9bda3ef50ef4","a590bd0ba25926dc9a3366a74d084e92e90571f3f30817a78b2dbcb913cb2f37"],"catalogExtensionHashes":[],"currentRevisionId":"d38d6174-62ac-4e50-ba22-d4e9720f88c5","decisions":[],"finalization":null,"goalJudgments":{},"goalMeasurements":{},"initialRevisionId":"d38d6174-62ac-4e50-ba22-d4e9720f88c5","intentRevisions":[],"observationCache":{},"observationHealth":[],"observationSource":null,"reservations":[],"revisionHashes":{"d38d6174-62ac-4e50-ba22-d4e9720f88c5":"76198b6fa3080d2b651498fba7b16ad94fc1495340cac5313b4b9bda3ef50ef4"},"revisionPreviews":{},"runId":"11a10755-7f0f-4b90-ace4-3dbdacca40df","runSpec":{"authorization":{"authorizedBy":1,"batchLimits":{"adds":0,"removes":15},"budget":{"contentHash":"1f6a8a59e1a178b9754cef0847ed510b09dc00d8bffa433210887f1099a950c5","deadline":"2026-12-13T12:20:00\u002B00:00","filePath":"C:\\df-v1\\deckflow-agent-command-sznk2l1n.wdn\\budget.json","limits":{"acceptedRevisions":6,"duration":"00:20:00","observations":10,"proposals":10},"startedAt":"2026-12-13T12:00:00\u002B00:00"},"inputHash":"591ac61c0437ed6f0c3f65b8e35784925be80ea59628230f688b9b6a77f4adcf","knowledgeSource":0,"mode":0,"pool":{"entries":[{"cardId":"00000000-0000-0000-0000-000000000001","quantity":1,"zone":1},{"cardId":"00000000-0000-0000-0000-000000000002","quantity":99,"zone":0},{"cardId":"00000000-0000-0000-0000-000000000003","quantity":1,"zone":0}],"explicitUserApproval":true,"mode":0,"originalEntries":[{"cardId":"00000000-0000-0000-0000-000000000001","quantity":1,"zone":1},{"cardId":"00000000-0000-0000-0000-000000000002","quantity":99,"zone":0},{"cardId":"00000000-0000-0000-0000-000000000003","quantity":1,"zone":0}],"removalsOnly":true},"providers":[],"runFamilyId":"11a10755-7f0f-4b90-ace4-3dbdacca40df"},"cardIntents":[],"castabilityBasis":0,"commanders":[{"cardId":"00000000-0000-0000-0000-000000000001","slot":1}],"constraints":{"gameChangerCap":null,"legalQuantityExceptions":[],"lockedCards":[],"prohibitedCards":[],"removableRequiredIntentCards":[],"requiredPackages":[]},"format":"commander","goals":[],"initialDeckHash":"591ac61c0437ed6f0c3f65b8e35784925be80ea59628230f688b9b6a77f4adcf","initialStrategy":null,"mode":0,"parentRunId":null,"pool":{"entries":[{"cardId":"00000000-0000-0000-0000-000000000001","quantity":1,"zone":1},{"cardId":"00000000-0000-0000-0000-000000000002","quantity":99,"zone":0},{"cardId":"00000000-0000-0000-0000-000000000003","quantity":1,"zone":0}],"explicitUserApproval":true,"mode":0,"originalEntries":[{"cardId":"00000000-0000-0000-0000-000000000001","quantity":1,"zone":1},{"cardId":"00000000-0000-0000-0000-000000000002","quantity":99,"zone":0},{"cardId":"00000000-0000-0000-0000-000000000003","quantity":1,"zone":0}],"removalsOnly":true},"runId":"11a10755-7f0f-4b90-ace4-3dbdacca40df","schemaVersion":1,"toolSettings":{"bracket":null,"featureFlags":{},"parameters":{},"seed":null}},"runtime":null,"schemaVersion":1,"updatedAt":"2026-12-13T12:00:00\u002B00:00"}}""";
        const string catalog = """{"cards":{"00000000-0000-0000-0000-000000000001":{"commanderFacts":{"faceTexts":[],"keywords":[],"oracleText":"","typeLine":"Legendary Creature \u2014 Human"},"legality":{"colorIdentity":["U"],"isBanned":false,"isSingletonExempt":false,"maxCopies":null},"name":"Fixture Commander"},"00000000-0000-0000-0000-000000000002":{"commanderFacts":null,"legality":{"colorIdentity":["U"],"isBanned":false,"isSingletonExempt":true,"maxCopies":null},"name":"Island"},"00000000-0000-0000-0000-000000000003":{"commanderFacts":null,"legality":{"colorIdentity":["U"],"isBanned":false,"isSingletonExempt":false,"maxCopies":null},"name":"Fixture Cut"}},"kind":"deckflow.agent.card-catalog.v2"}""";
        const string revision = """{"baseRevisionId":null,"createdAt":"2026-12-13T12:00:00\u002B00:00","deckHash":"591ac61c0437ed6f0c3f65b8e35784925be80ea59628230f688b9b6a77f4adcf","entries":[{"cardId":"00000000-0000-0000-0000-000000000001","quantity":1,"zone":1},{"cardId":"00000000-0000-0000-0000-000000000002","quantity":99,"zone":0},{"cardId":"00000000-0000-0000-0000-000000000003","quantity":1,"zone":0}],"intentRevisionId":"00000000-0000-0000-0000-000000000000","revisionId":"d38d6174-62ac-4e50-ba22-d4e9720f88c5"}""";

        var runsDirectory = Path.Combine(run.Root, "agent-runs");
        if (!OperatingSystem.IsWindows())
        {
            AgentStoreTestDirectories.Create(runsDirectory);
        }

        var directory = AgentStoreTestDirectories.Create(Path.Combine(runsDirectory, runId));
        var blobs = OperatingSystem.IsWindows()
            ? directory.CreateSubdirectory("blobs")
            : AgentStoreTestDirectories.Create(Path.Combine(directory.FullName, "blobs"));
        File.WriteAllText(Path.Combine(directory.FullName, "state.json"), state);
        File.WriteAllText(Path.Combine(blobs.FullName, "a590bd0ba25926dc9a3366a74d084e92e90571f3f30817a78b2dbcb913cb2f37.json"), catalog);
        File.WriteAllText(Path.Combine(blobs.FullName, "76198b6fa3080d2b651498fba7b16ad94fc1495340cac5313b4b9bda3ef50ef4.json"), revision);

        return (runId, state);
    }

    [Fact]
    public async Task Init_EdhrecCommanderNamePermission_ParsesAndSeals()
    {
        using var run = new Fixture();
        var spec = JsonSerializer.SerializeToNode(run.Spec, AgentCommandJson.Output)!.AsObject();
        spec["providers"] = JsonNode.Parse("""[{"provider":"Edhrec","allowedData":["CommanderName"]}]""");
        File.WriteAllText(run.SpecPath, spec.ToJsonString());

        await run.InitAsync();

        var permission = Assert.Single(run.State.RunSpec.Authorization.Providers);
        Assert.Equal(AgentProvider.Edhrec, permission.Provider);
        Assert.Equal(AgentProviderData.CommanderName, Assert.Single(permission.AllowedData));
        Assert.Empty(permission.ApprovedLocalPaths);
    }

    [Fact]
    public async Task Init_RejectsUserSuppliedInitialDeckHash()
    {
        using var run = new Fixture();
        var spec = JsonSerializer.SerializeToNode(run.Spec, AgentCommandJson.Output)!.AsObject();
        spec["initialDeckHash"] = new string('a', 64);
        File.WriteAllText(run.SpecPath, spec.ToJsonString());

        AssertError(await run.InvokeAsync("", "init", run.SpecPath, run.BudgetPath),
            "init", "MalformedInput", AgentCommandExitCodes.MalformedInput);
    }

    [Fact]
    public async Task Finish_ExactImportableListAndDiff_MatchesRevision()
    {
        using var run = new Fixture();
        await run.InitAsync();
        var preview = await run.PreviewCutAsync();
        AssertOk(await run.InvokeAsync("", "apply", run.RunId, preview), "apply");
        var current = run.State.CurrentRevisionId;
        var final = AssertOk(await run.InvokeAsync("", "finish", run.RunId), "finish");
        var data = final.GetProperty("data");
        var decklist = Text(data.GetProperty("untrusted"), "decklist");
        Assert.Equal(string.Join(Environment.NewLine, "Commander:", "1 Fixture Commander", "", "99 Island"), decklist);
        Assert.Equal(current, data.GetProperty("selectedRevisionId").GetGuid());
        Assert.Equal(run.InitialId, data.GetProperty("initialRevisionId").GetGuid());
        Assert.Equal(Require(run.Store.ReadRevision(run.RunId, current)).DeckHash, Text(data, "deckHash"));
        Assert.Empty(data.GetProperty("adds").EnumerateArray());
        var cut = Assert.Single(data.GetProperty("removes").EnumerateArray());
        Assert.Equal(Cut, cut.GetProperty("cardId").GetGuid());
        Assert.Equal(1, cut.GetProperty("quantity").GetInt32());
        Assert.Equal("MainDeck", Text(cut, "zone"));
        Assert.Equal(data.GetRawText(), AssertOk(await run.InvokeAsync("", "finish", run.RunId), "finish").GetProperty("data").GetRawText());
        Assert.Equal(0, run.ProviderCalls);
    }

    [Fact]
    public async Task Init_WithoutUserAuthorizationFile_Rejects()
    {
        using var run = new Fixture();
        var missingBudget = await run.InvokeAsync("", "init", run.SpecPath, run.BudgetPath + ".absent");
        AssertError(missingBudget, "init", nameof(AgentErrorCode.MissingUserBudgetFile), AgentCommandExitCodes.Rejected);
        var missingSpec = await run.InvokeAsync("", "init", run.SpecPath + ".absent", run.BudgetPath);
        AssertError(missingSpec, "init", nameof(AgentErrorCode.UserAuthorizationRequired), AgentCommandExitCodes.Rejected);
        var missingArgument = await run.InvokeAsync("", "init", run.SpecPath);
        AssertError(missingArgument, "init", "MalformedInput", AgentCommandExitCodes.MalformedInput);
        var unknownBudgetField = run.WriteFile("bad-budget.json",
            """{"observations":10,"proposals":10,"acceptedRevisions":6,"durationMinutes":20,"override":true}""");
        AssertError(await run.InvokeAsync("", "init", run.SpecPath, unknownBudgetField),
            "init", "MalformedInput", AgentCommandExitCodes.MalformedInput);
        Assert.False(Directory.Exists(Path.Combine(run.Root, "agent-runs")));
    }

    [Fact]
    public async Task Init_RejectsCardFactsInRunSpec()
    {
        using var run = new Fixture();
        var spec = JsonSerializer.SerializeToNode(run.Spec, AgentCommandJson.Output)!;
        var commander = spec["canonicalCards"]![AgentCommandTests.Commander.ToString("D")]!.AsObject();
        foreach (var factField in new[] { "commanderFacts", "legality", "colorIdentity" })
        {
            commander[factField] = new JsonObject();
            File.WriteAllText(run.SpecPath, spec.ToJsonString());
            AssertError(await run.InvokeAsync("", "init", run.SpecPath, run.BudgetPath),
                "init", "MalformedInput", AgentCommandExitCodes.MalformedInput);
            commander.Remove(factField);
        }

        Assert.False(Directory.Exists(Path.Combine(run.Root, "agent-runs")));
    }

    [Fact]
    public async Task Preview_MissingResolvedCommanderFacts_ReportsUnknown()
    {
        using var run = new Fixture(hasCommanderFacts: false);
        await run.InitAsync();

        var preview = AssertOk(await run.InvokeAsync(Change(run.InitialId, removes: [Card(Cut)]),
            "preview", run.RunId), "preview");
        var evaluation = preview.GetProperty("data").GetProperty("evaluation");
        Assert.Equal("ExplorationOnly", Text(evaluation, "decision"));
        Assert.Contains(evaluation.GetProperty("gates").EnumerateArray(), gate =>
            Text(gate, "status") == "Unknown"
            && Text(gate, "validationReason") == nameof(AgentDeckValidationReason.CommanderEligibilityUnknown));

        var result = await run.InvokeAsync("", "apply", run.RunId, Text(preview, "previewId"));
        AssertError(result, "apply", nameof(AgentErrorCode.RevisionEvidenceMissing), AgentCommandExitCodes.Rejected);
        Assert.Contains(nameof(AgentDeckValidationReason.CommanderEligibilityUnknown),
            Text(result.Json.GetProperty("error"), "message"));
        Assert.Equal(run.InitialId, run.State.CurrentRevisionId);
    }

    [Fact]
    public async Task Preview_TuneAddOutsideResolvedCatalog_RejectsAndChargesProposal()
    {
        using var run = new Fixture(complete: true, providers:
        [
            new AgentProviderPermission
            {
                Provider = AgentProvider.Scryfall,
                AllowedData = [AgentProviderData.CardId, AgentProviderData.CardName]
            }
        ]);
        await run.InitAsync();

        var unresolved = Guid.Parse("00000000-0000-0000-0000-000000000004");
        var result = await run.InvokeAsync(Change(run.InitialId, [Card(unresolved)], [Card(Cut)]),
            "preview", run.RunId);
        AssertError(result, "preview", nameof(AgentErrorCode.RevisionEvidenceMissing), AgentCommandExitCodes.Rejected);
        Assert.Contains(unresolved.ToString("D"), Text(result.Json.GetProperty("error"), "message"));
        Assert.Equal(run.InitialId, run.State.CurrentRevisionId);
        var used = result.Json.GetProperty("status").GetProperty("budget").GetProperty("used");
        Assert.Equal(1, used.GetProperty("proposals").GetInt32());
    }

    /// <summary>Reports per-goal omissions for the sealed production source without provider requests.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RoleCount_ProdSource_Omitted(bool useDefaultProducer)
    {
        using var fixture = new AgentRoleCountProducerFixture();
        using var run = new Fixture(complete: true, knowledgeSource: AgentProvider.ProductionCategories,
            providers:
            [
                new AgentProviderPermission { Provider = AgentProvider.Scryfall, AllowedData = [AgentProviderData.CardName] },
                new AgentProviderPermission { Provider = AgentProvider.ProductionCategories, AllowedData = [AgentProviderData.CardName] }
            ]);
        await run.InitLegacyRunWithGoalsAsync([AgentAnalyzeWorkflowFixture.RoleGoal()]);
        var change = Change(run.InitialId, [Card(Land)], [Card(Cut)]);
        var preview = AssertOk(await run.InvokeWithGoalEvidenceFactoryAsync(change,
            useDefaultProducer ? null :
                _ => fixture.Create(run.Store, run.Spec.CanonicalCards.ToDictionary(
                    pair => pair.Key, pair => pair.Value.Name)),
            "preview", run.RunId), "preview");

        var goal = Assert.Single(preview.GetProperty("data").GetProperty("evaluation").GetProperty("goals").EnumerateArray());
        Assert.Equal("Unknown", Text(goal, "status"));
        Assert.Contains("knowledge snapshot not identifiable", Text(goal, "reason"));
        Assert.Empty(fixture.Requests);
        Assert.Empty(fixture.CategoryInputs);
        Assert.Equal(0, run.ProviderCalls);
    }

    /// <summary>Produces Castability through the default CLI factory using injected card facts.</summary>
    [Fact]
    public async Task Preview_DefaultFactory_ProducesCastabilityEvidence()
    {
        using var run = new Fixture(complete: true, resolveReplacement: true, goals:
        [
            new AgentGoal
            {
                Kind = AgentGoalKind.Castability,
                Unit = AgentGoalUnit.PercentagePoints,
                Direction = AgentGoalDirection.Increase
            }
        ], providers:
        [
            new AgentProviderPermission
            {
                Provider = AgentProvider.Scryfall,
                AllowedData = [AgentProviderData.CardId, AgentProviderData.CardName]
            }
        ]);
        await run.InitAsync();
        var names = run.Spec.CanonicalCards.ToDictionary(pair => pair.Key, pair => pair.Value.Name);
        names.Add(FullDeckReplacement, "Fixture Replacement");
        var source = new AgentCastabilityProducerFixture(id =>
            AgentCastabilityProducerFixture.CardFacts(id, names[id], id == Land, id == AgentCommandTests.Commander));
        using var stdin = new StringReader(Change(run.InitialId, [Card(FullDeckReplacement)], [Card(Cut)]));
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var root = new RootCommand
        {
            AgentCommands.Build(name => name == "MTG_DATA_DIR" ? run.Root : null, stdout, stderr, stdin, run.Clock,
                new Probe(), cardResolutionServices: () => new ServiceCollection()
                    .AddSingleton<IAgentCardFacts>(source)
                    .BuildServiceProvider())
        };

        var code = await AgentToolCommandLine.InvokeAsync(root, ["agent", "preview", run.RunId]);

        Assert.Equal("", stderr.ToString());
        using var output = JsonDocument.Parse(stdout.ToString());
        var preview = AssertOk(new CommandResult(code, output.RootElement), "preview");
        var candidate = preview.GetProperty("revisionId").GetGuid();
        Assert.Single(run.State.CatalogExtensionHashes);
        Assert.Equal(1, run.State.GetChargedCost().Observations);
        Assert.Equal(2, source.Batches.Count);
        Assert.Equal<Guid>([FullDeckReplacement], source.Batches[0]);
        Assert.Equal<Guid>(names.Keys.Order(), source.Batches[1].Order());
        foreach (var revisionId in new[] { run.InitialId, candidate })
        {
            var evidence = Assert.IsType<AgentEvidence<AgentGoalObservation>>(run.State.GoalMeasurements[revisionId][0].Evidence);
            Assert.Equal("goal-castability", evidence.Tool);
            Assert.Equal(run.Clock.Now, evidence.ObservedAt);
        }
    }

    /// <summary>Measures a tune preview after resolving an addition outside the original catalog.</summary>
    [Fact]
    public async Task Preview_ProducerSurvivesResolutionRebuild()
    {
        var producer = new AgentGoalEvidenceProducerFixture();
        using var run = new Fixture(complete: true, goals: [AgentAnalyzeWorkflowFixture.RoleGoal()],
            providers:
            [
                new AgentProviderPermission
                {
                    Provider = AgentProvider.Scryfall,
                    AllowedData = [AgentProviderData.CardId, AgentProviderData.CardName]
                }
            ],
            goalEvidenceProducer: producer, resolveReplacement: true);
        await run.InitAsync();
        Assert.Empty(run.State.CatalogExtensionHashes);

        var preview = AssertOk(await run.InvokeAsync(Change(run.InitialId, [Card(FullDeckReplacement)], [Card(Cut)]),
            "preview", run.RunId), "preview");

        Assert.Single(run.State.CatalogExtensionHashes);
        Assert.Equal(1, producer.Calls);
        Assert.Contains(preview.GetProperty("revisionId").GetGuid(), run.State.GoalMeasurements.Keys);
    }

    /// <summary>Assigns roles to tune additions using the catalog loaded after resolution.</summary>
    [Fact]
    public async Task Preview_ResolvedAddition_ProducesRoleCountEvidence()
    {
        using var roleCount = new AgentRoleCountProducerFixture();
        using var run = new Fixture(complete: true, resolveReplacement: true, goals: [AgentAnalyzeWorkflowFixture.RoleGoal()],
            providers:
            [
                new AgentProviderPermission
                {
                    Provider = AgentProvider.Scryfall,
                    AllowedData = [AgentProviderData.CardId, AgentProviderData.CardName]
                }
            ]);
        await run.InitAsync();
        Assert.Empty(run.State.CatalogExtensionHashes);

        var preview = AssertOk(await run.InvokeWithGoalEvidenceFactoryAsync(
            Change(run.InitialId, [Card(FullDeckReplacement)], [Card(Cut)]),
            _ => roleCount.Create(run.Store, AgentCommandSession.ReadCatalog(run.Store, run.State).Names),
            "preview", run.RunId), "preview");

        var candidate = preview.GetProperty("revisionId").GetGuid();
        var measurement = run.State.GoalMeasurements[candidate][0];
        Assert.Null(measurement.OmissionReason);
        Assert.NotNull(measurement.Evidence);
        Assert.Contains(roleCount.CategoryInputs, names => names.Contains("Fixture Replacement"));
    }

    /// <summary>Applies a tune preview evaluated with evidence for a sealed role goal.</summary>
    [Fact]
    public async Task Apply_ProducedEvidence_AllowsTuneApply()
    {
        var producer = new AgentGoalEvidenceProducerFixture();
        using var run = new Fixture(complete: true, goals: [AgentAnalyzeWorkflowFixture.RoleGoal()],
            goalEvidenceProducer: producer);
        await run.InitAsync();

        var preview = AssertOk(await run.InvokeAsync(Change(run.InitialId, [Card(Land)], [Card(Cut)]),
            "preview", run.RunId), "preview");
        Assert.Equal(1, producer.Calls);
        AssertOk(await run.InvokeAsync("", "apply", run.RunId, Text(preview, "previewId")), "apply");
        Assert.Equal(preview.GetProperty("revisionId").GetGuid(), run.State.CurrentRevisionId);
    }

    /// <summary>Applies a stored preview with an exhausted Observation budget.</summary>
    [Fact]
    public async Task Apply_ObservationsExhausted_StillApplies()
    {
        using var run = new Fixture(observations: 1);
        await run.InitAsync();
        var preview = await run.PreviewCutAsync();
        run.SpendObservation();

        AssertOk(await run.InvokeAsync("", "apply", run.RunId, preview), "apply");
        Assert.Equal(1, run.State.GetChargedCost().AcceptedRevisions);
    }

    /// <summary>Retries omitted measurement on a cached preview after spending the last Proposal.</summary>
    [Fact]
    public async Task Preview_ReplayAfterLastProposal_Remeasures()
    {
        var producer = new AgentGoalEvidenceProducerFixture { OmitFirstMeasurement = true };
        using var run = new Fixture(proposals: 1, complete: true, goals: [AgentAnalyzeWorkflowFixture.RoleGoal()],
            goalEvidenceProducer: producer);
        await run.InitAsync();
        var change = Change(run.InitialId, [Card(Land)], [Card(Cut)]);
        var first = AssertOk(await run.InvokeAsync(change, "preview", run.RunId), "preview");
        var firstGoal = Assert.Single(first.GetProperty("data").GetProperty("evaluation").GetProperty("goals").EnumerateArray());
        Assert.Equal("Unknown", Text(firstGoal, "status"));
        Assert.Equal(1, producer.Calls);
        var proposals = run.State.GetChargedCost().Proposals;
        Assert.Equal(1, proposals);

        var replay = AssertOk(await run.InvokeAsync(change, "preview", run.RunId), "preview");

        Assert.Equal(Text(first, "previewId"), Text(replay, "previewId"));
        Assert.Equal(2, producer.Calls);
        Assert.Equal(proposals, run.State.GetChargedCost().Proposals);
        var replayGoal = Assert.Single(replay.GetProperty("data").GetProperty("evaluation").GetProperty("goals").EnumerateArray());
        Assert.Equal("Improved", Text(replayGoal, "status"));
    }

    /// <summary>Replays a stored preview without reserving another Proposal.</summary>
    [Fact]
    public async Task Preview_StoredReplay_ReservesNoAdditionalProposal()
    {
        using var run = new Fixture();
        await run.InitAsync();
        var change = Change(run.InitialId, removes: [Card(Cut)]);
        var first = AssertOk(await run.InvokeAsync(change, "preview", run.RunId), "preview");
        var afterFirst = run.State;
        Assert.Equal(1, afterFirst.GetChargedCost().Proposals);

        var replay = AssertOk(await run.InvokeAsync(change, "preview", run.RunId), "preview");

        Assert.Equal(Text(first, "previewId"), Text(replay, "previewId"));
        var afterReplay = run.State;
        Assert.Equal(afterFirst.GetChargedCost().Proposals, afterReplay.GetChargedCost().Proposals);
        Assert.Equal(afterFirst.Reservations.Count, afterReplay.Reservations.Count);
    }

    [Theory]
    [InlineData("entry", null, false)]
    [InlineData("goalIndex", null, false)]
    [InlineData("goalIndex", "null", false)]
    [InlineData("goalIndex", "1", false)]
    [InlineData("goalIndex", "2", false)]
    [InlineData("duplicate", null, false)]
    [InlineData("baseline", null, false)]
    [InlineData("candidate", "null", false)]
    [InlineData("baseline.assessment", null, false)]
    [InlineData("baseline.assessment", "null", false)]
    [InlineData("candidate.assessment", "1", false)]
    [InlineData("candidate.assessment", "\"Good\"", false)]
    [InlineData("candidate.assessment", "\"Unfavorable, Neutral\"", false)]
    [InlineData("baseline.reason", null, false)]
    [InlineData("candidate.reason", "null", false)]
    [InlineData("baseline.reason", "\"   \"", false)]
    [InlineData("reasonLength", "2048", true)]
    [InlineData("reasonLength", "2049", false)]
    public async Task Preview_StrategicInput_MissingNullInvalidDuplicateOrLongReason_Rejects(
        string field, string? replacement, bool valid)
    {
        using var run = new Fixture(complete: true, goals:
        [
            new AgentGoal { Kind = AgentGoalKind.StrategicAssessment },
            AgentAnalyzeWorkflowFixture.RoleGoal()
        ]);
        await run.InitAsync();
        var input = JsonNode.Parse(Change(run.InitialId, [Card(Land)], [Card(Cut)]))!.AsObject();
        var judgment = JsonNode.Parse("""
            {
                "goalIndex": 0,
                "baseline": { "assessment": "Neutral", "reason": "One engine outlet." },
                "candidate": { "assessment": "Favorable", "reason": "Two engine outlets." }
            }
            """)!.AsObject();
        var assessments = new JsonArray(judgment);
        input["strategicAssessments"] = assessments;

        switch (field)
        {
            case "entry":
                assessments[0] = null;
                break;
            case "duplicate":
                assessments.Add(judgment.DeepClone());
                break;
            case "reasonLength":
                judgment["candidate"]!["reason"] = new string('r',
                    int.Parse(replacement!, System.Globalization.CultureInfo.InvariantCulture));
                break;
            default:
                var path = field.Split('.');
                var owner = path.Length == 1 ? judgment : judgment[path[0]]!.AsObject();
                if (replacement is null)
                {
                    owner.Remove(path[^1]);
                }
                else
                {
                    owner[path[^1]] = JsonNode.Parse(replacement);
                }
                break;
        }

        var result = await run.InvokeAsync(input.ToJsonString(), "preview", run.RunId);

        if (valid)
        {
            var preview = AssertOk(result, "preview");
            var reported = Assert.Single(preview.GetProperty("data").GetProperty("qualitativeJudgment").EnumerateArray());
            Assert.Equal("model judgment", Text(reported, "source"));
            Assert.Equal("Favorable", Text(reported, "candidateAssessment"));
            Assert.Equal(1, run.State.GetChargedCost().Proposals);
        }
        else
        {
            AssertError(result, "preview", "MalformedInput", AgentCommandExitCodes.MalformedInput);
            Assert.Equal(0, run.State.GetChargedCost().Proposals);
            Assert.Empty(run.State.GoalJudgments);
        }
    }

    [Fact]
    public async Task Finish_MeasuredInitialRevision_AlreadySatisfiedWithoutApply()
    {
        var producer = new AgentGoalEvidenceProducerFixture();
        using var run = new Fixture(complete: true, goals: [AgentAnalyzeWorkflowFixture.RoleGoal(floor: 1)],
            goalEvidenceProducer: producer);
        await run.InitAsync();
        AssertOk(await run.InvokeAsync(Change(run.InitialId, [Card(Land)], [Card(Cut)]),
            "preview", run.RunId), "preview");

        var finish = AssertOk(await run.InvokeAsync("", "finish", run.RunId), "finish").GetProperty("data");

        Assert.Equal(run.InitialId, finish.GetProperty("selectedRevisionId").GetGuid());
        Assert.Equal("AlreadySatisfied", Text(finish, "stoppingReason"));
        Assert.True(finish.GetProperty("strategicallyComplete").GetBoolean());
        Assert.Equal(1, producer.Calls);
        Assert.Equal(0, run.State.GetChargedCost().AcceptedRevisions);
    }

    [Fact]
    public async Task Finish_MeasuredGoalsMetWithUnfavorableStrategy_ReportsIncomplete()
    {
        using var run = new Fixture(complete: true, goals:
        [
            AgentAnalyzeWorkflowFixture.RoleGoal(floor: 1),
            new AgentGoal { Kind = AgentGoalKind.StrategicAssessment }
        ], goalEvidenceProducer: new AgentGoalEvidenceProducerFixture());
        await run.InitAsync();

        var unfavorable = new AgentStrategicJudgment
        {
            Assessment = AgentQualitativeAssessment.Unfavorable,
            Reason = "The deck lacks support for its commander."
        };
        var change = JsonSerializer.Serialize(new
        {
            BaseRevisionId = run.InitialId,
            Adds = new[] { Card(Land) },
            Removes = new[] { Card(Cut) },
            StrategicAssessments = new[]
            {
                new AgentPreviewStrategicAssessment
                {
                    GoalIndex = 1,
                    Baseline = unfavorable,
                    Candidate = unfavorable
                }
            }
        }, AgentCommandJson.Output);
        // Why: Preview records the baseline evidence while leaving the initial deck unedited.
        AssertOk(await run.InvokeAsync(change, "preview", run.RunId), "preview");

        var finish = AssertOk(await run.InvokeAsync("", "finish", run.RunId), "finish").GetProperty("data");

        Assert.Equal(run.InitialId, finish.GetProperty("selectedRevisionId").GetGuid());
        Assert.Equal(nameof(AgentEvaluationStoppingReason.AlreadySatisfied), Text(finish, "stoppingReason"));
        Assert.False(finish.GetProperty("strategicallyComplete").GetBoolean());
        var unmet = Assert.Single(finish.GetProperty("unmetRequirements").EnumerateArray());
        Assert.Equal(nameof(AgentGoalKind.StrategicAssessment), Text(unmet, "kind"));
        var judgment = Assert.Single(finish.GetProperty("qualitativeJudgment").EnumerateArray());
        Assert.Equal(nameof(AgentQualitativeAssessment.Unfavorable), Text(judgment, "candidateAssessment"));
        Assert.Equal(0, run.State.GetChargedCost().AcceptedRevisions);
    }

    /// <summary>Preserves the ordered JSON fields of preview and finish judgments.</summary>
    [Fact]
    public async Task QualitativeJudgment_PreviewAndFinish_KeepFieldOrder()
    {
        using var run = new Fixture(complete: true, goals:
        [
            AgentAnalyzeWorkflowFixture.RoleGoal(floor: 1),
            new AgentGoal { Kind = AgentGoalKind.StrategicAssessment }
        ], goalEvidenceProducer: new AgentGoalEvidenceProducerFixture());
        await run.InitAsync();

        var judgment = new AgentStrategicJudgment
        {
            Assessment = AgentQualitativeAssessment.Unfavorable,
            Reason = "The deck lacks support for its commander."
        };
        var change = JsonSerializer.Serialize(new
        {
            BaseRevisionId = run.InitialId,
            Adds = new[] { Card(Land) },
            Removes = new[] { Card(Cut) },
            StrategicAssessments = new[]
            {
                new AgentPreviewStrategicAssessment { GoalIndex = 1, Baseline = judgment, Candidate = judgment }
            }
        }, AgentCommandJson.Output);

        var preview = AssertOk(await run.InvokeAsync(change, "preview", run.RunId), "preview");
        var finish = AssertOk(await run.InvokeAsync("", "finish", run.RunId), "finish");

        var expected = new[] { "source", "goalIndex", "status", "candidateAssessment", "reason", "evidenceIds" };
        foreach (var result in new[] { preview, finish })
        {
            var entry = Assert.Single(result.GetProperty("data").GetProperty("qualitativeJudgment").EnumerateArray());
            Assert.Equal(expected, entry.EnumerateObject().Select(property => property.Name));
        }
    }

    /// <summary>Reports partial exhaustion while deck advancement remains possible.</summary>
    [Fact]
    public async Task Status_ObservationsSpentProposalsLeft_ReportsActiveWithExhaustedCounters()
    {
        using var run = new Fixture(observations: 1);
        await run.InitAsync();
        run.SpendObservation();

        var status = AssertOk(await run.InvokeAsync("", "status", run.RunId), "status").GetProperty("status");

        Assert.Equal("Active", Text(status, "state"));
        var budget = status.GetProperty("budget");
        Assert.Equal("Observations", Assert.Single(budget.GetProperty("exhaustedCounters").EnumerateArray()).GetString());
        Assert.True(budget.GetProperty("remaining").GetProperty("proposals").GetInt32() > 0);
    }

    /// <summary>Lists sealed goals in order before any evaluation exists.</summary>
    [Theory]
    [InlineData(true, "Tune")]
    [InlineData(false, "Trim")]
    public async Task Status_FreshRun_ListsEverySealedGoalWithKind(bool complete, string mode)
    {
        using var run = new Fixture(complete: complete, goals:
        [
            AgentAnalyzeWorkflowFixture.RoleGoal(),
            new AgentGoal { Kind = AgentGoalKind.StrategicAssessment }
        ]);
        await run.InitAsync();

        var data = AssertOk(await run.InvokeAsync("", "status", run.RunId), "status").GetProperty("data");
        var goals = data.GetProperty("goals");
        var sealedGoals = run.State.RunSpec.Goals;

        Assert.Equal(mode, Text(data, "mode"));
        Assert.Equal(run.Spec.Goals.Count, goals.GetArrayLength());
        Assert.Equal(sealedGoals.Count, goals.GetArrayLength());
        for (var index = 0; index < run.Spec.Goals.Count; index++)
        {
            Assert.Equal(index, goals[index].GetProperty("goalIndex").GetInt32());
            Assert.Equal(run.Spec.Goals[index].Kind.ToString(), Text(goals[index], "kind"));
            Assert.Equal(sealedGoals[index].Kind.ToString(), Text(goals[index], "kind"));
        }
    }

    /// <summary>Keeps an applied strategic goal visible after it is met.</summary>
    [Fact]
    public async Task Status_AfterStrategicGoalMet_StillListsStrategicGoalKind()
    {
        const int strategicGoalIndex = 1;
        var status = await StatusAfterStrategicPreviewAsync(strategicGoalIndex, new AgentStrategicJudgment
        {
            Assessment = AgentQualitativeAssessment.Favorable,
            Reason = "Two engine outlets."
        });

        Assert.DoesNotContain(status.GetProperty("status").GetProperty("unmetRequirements").EnumerateArray(),
            goal => Text(goal, "kind") == nameof(AgentGoalKind.StrategicAssessment));
        var goals = status.GetProperty("data").GetProperty("goals");
        Assert.Equal(2, goals.GetArrayLength());
        var strategicGoal = goals[strategicGoalIndex];
        Assert.Equal(strategicGoalIndex, strategicGoal.GetProperty("goalIndex").GetInt32());
        Assert.Equal(nameof(AgentGoalKind.StrategicAssessment), Text(strategicGoal, "kind"));
    }

    [Fact]
    public async Task Status_StrategicGoalNotFavorable_ListsItUnmet()
    {
        const int strategicGoalIndex = 1;
        var status = await StatusAfterStrategicPreviewAsync(strategicGoalIndex, new AgentStrategicJudgment
        {
            Assessment = AgentQualitativeAssessment.Neutral,
            Reason = "One engine outlet."
        });

        var unmet = Assert.Single(status.GetProperty("status").GetProperty("unmetRequirements").EnumerateArray(),
            goal => Text(goal, "kind") == nameof(AgentGoalKind.StrategicAssessment));
        Assert.Equal(strategicGoalIndex, unmet.GetProperty("goalIndex").GetInt32());
        Assert.Equal(nameof(AgentGoalEvaluationStatus.Assessed), Text(unmet, "status"));
    }

    [Fact]
    public async Task Status_TuneRun_ReportsTuneMode()
    {
        using var run = new Fixture(complete: true);
        await run.InitAsync();

        var data = AssertOk(await run.InvokeAsync("", "status", run.RunId), "status").GetProperty("data");

        Assert.Equal("Tune", Text(data, "mode"));
    }

    /// <summary>Reports the Build mode and exact starting command zone.</summary>
    [Fact]
    public async Task Status_BuildRun_ReportsBuildModeAndCommanderDraft()
    {
        using var run = new Fixture(configureSpec: spec => spec with
        {
            Mode = AgentMode.Build,
            InitialDeck = [Card(Commander, zone: AgentZone.CommandZone)],
            PoolMode = AgentPoolMode.ApprovedList,
            ApprovedPool = [Card(Land, 99)],
            ApproveAllLegal = false,
            Goals = []
        });
        await run.InitAsync();

        var data = AssertOk(await run.InvokeAsync("", "status", run.RunId), "status").GetProperty("data");

        Assert.Equal("Build", Text(data, "mode"));
        var commander = Assert.Single(data.GetProperty("decklist").EnumerateArray());
        Assert.Equal(Commander, commander.GetProperty("cardId").GetGuid());
        Assert.Equal(nameof(AgentZone.CommandZone), Text(commander, "zone"));
        Assert.Equal(1, commander.GetProperty("quantity").GetInt32());
    }

    [Fact]
    public async Task Status_TrimRun_ReportsTrimMode()
    {
        using var run = new Fixture();
        await run.InitAsync();

        var data = AssertOk(await run.InvokeAsync("", "status", run.RunId), "status").GetProperty("data");

        Assert.Equal("Trim", Text(data, "mode"));
    }

    [Fact]
    public async Task Status_TuneRun_ReturnsCurrentRevisionDecklistWithNames()
    {
        using var run = new Fixture(complete: true);
        await run.InitAsync();

        var data = AssertOk(await run.InvokeAsync("", "status", run.RunId), "status").GetProperty("data");

        Assert.Equal(run.InitialId, data.GetProperty("decklistRevisionId").GetGuid());
        Assert.Equal(new[]
        {
            (Cut, "Fixture Cut", 1, nameof(AgentZone.MainDeck)),
            (Land, "Island", 98, nameof(AgentZone.MainDeck)),
            (Commander, "Fixture Commander", 1, nameof(AgentZone.CommandZone))
        }, data.GetProperty("decklist").EnumerateArray().Select(entry =>
            (entry.GetProperty("cardId").GetGuid(), Text(entry, "name"),
                entry.GetProperty("quantity").GetInt32(), Text(entry, "zone"))));
    }

    [Fact]
    public async Task Status_RunWithValidGoldfishSettings_ReportsValid()
    {
        using var run = new AgentGoldfishTests.GoldfishFixture();
        await run.InitAsync(AgentGoldfishTests.GoldfishParameters());

        var goldfish = (await ReadGoldfishRunStatusDataAsync(run)).GetProperty("goldfish");

        Assert.True(goldfish.GetProperty("isValid").GetBoolean());
        Assert.Equal(JsonValueKind.Null, goldfish.GetProperty("rejection").ValueKind);

        var (code, observation) = await run.ObserveAsync();
        Assert.True(code == AgentCommandExitCodes.Ok, observation.GetRawText());
        Assert.False(observation.GetProperty("status").TryGetProperty("goldfish", out _));
    }

    /// <summary>Reports sealed goldfish validity for active, finalized, and expired trim runs.</summary>
    [Theory]
    [InlineData("Active")]
    [InlineData("Finalized")]
    [InlineData("DeadlineExpired")]
    public async Task Status_TrimRun_ReportsGoldfishValidityAcrossRunStates(string state)
    {
        using var run = new Fixture(configureSpec: spec => spec with
        {
            Constraints = spec.Constraints with
            {
                RequiredPackages = [new AgentRequiredPackage { Id = "island", Cards = [spec.InitialDeck.Single(card => card.CardId == Land)] }]
            },
            ToolSettings = new AgentToolSettings { Parameters = AgentGoldfishTests.GoldfishParameters(), Seed = 7 }
        });
        await run.InitAsync();
        if (state == "Finalized")
        {
            AssertOk(await run.InvokeAsync("", "apply", run.RunId, await run.PreviewCutAsync()), "apply");
            AssertOk(await run.InvokeAsync("", "finish", run.RunId), "finish");
        }
        else if (state == "DeadlineExpired")
        {
            run.Clock.Now = run.State.RunSpec.Authorization.Budget.Deadline;
        }

        var envelope = AssertOk(await run.InvokeAsync("", "status", run.RunId), "status");
        var data = envelope.GetProperty("data");
        var goldfish = data.GetProperty("goldfish");

        Assert.Equal("Trim", Text(data, "mode"));
        Assert.Equal(state, Text(envelope.GetProperty("status"), "state"));
        Assert.True(goldfish.GetProperty("isValid").GetBoolean());
        Assert.Equal(JsonValueKind.Null, goldfish.GetProperty("rejection").ValueKind);
    }

    [Fact]
    public async Task Status_RunWithoutGoldfishSettings_ReportsMissingParameter()
    {
        using var run = new Fixture(complete: true);
        await run.InitAsync();

        var data = AssertOk(await run.InvokeAsync("", "status", run.RunId), "status").GetProperty("data");
        var goldfish = data.GetProperty("goldfish");

        Assert.False(goldfish.GetProperty("isValid").GetBoolean());
        var rejection = goldfish.GetProperty("rejection");
        Assert.Equal(AgentGoldfishSettings.PackageParameter, Text(rejection, "parameterName"));
        Assert.Equal(nameof(AgentGoldfishSettingsRejectionReason.Missing), Text(rejection, "reason"));
    }

    [Fact]
    public async Task Status_RunWithInvalidGoldfishSetting_ReportsThatParameterAndReason()
    {
        using var run = new AgentGoldfishTests.GoldfishFixture();
        await run.InitAsync(AgentGoldfishTests.GoldfishParameters(trials: "2.5"));

        var goldfish = (await ReadGoldfishRunStatusDataAsync(run)).GetProperty("goldfish");

        Assert.False(goldfish.GetProperty("isValid").GetBoolean());
        var rejection = goldfish.GetProperty("rejection");
        Assert.Equal(AgentGoldfishSettings.TrialsParameter, Text(rejection, "parameterName"));
        Assert.Equal(nameof(AgentGoldfishSettingsRejectionReason.InvalidInteger), Text(rejection, "reason"));
    }

    [Fact]
    public async Task Status_GoldfishValidity_DoesNotExposeSettingValues()
    {
        using var run = new AgentGoldfishTests.GoldfishFixture();
        await run.InitAsync(AgentGoldfishTests.GoldfishParameters(trials: "173", maxTurn: "19"), seed: 7519);

        var data = await ReadGoldfishRunStatusDataAsync(run);
        Assert.True(data.GetProperty("goldfish").GetProperty("isValid").GetBoolean());

        var serialized = JsonSerializer.Serialize(data);
        foreach (var value in new[] { "island", "173", "19", "7519" })
        {
            Assert.DoesNotContain(JsonSerializer.Serialize(value), serialized);
        }
        Assert.DoesNotContain(":173", serialized);
        Assert.DoesNotContain(":19", serialized);
        Assert.DoesNotContain(":7519", serialized);
    }

    private static async Task<JsonElement> ReadGoldfishRunStatusDataAsync(AgentGoldfishTests.GoldfishFixture run)
    {
        var (code, output) = await run.InvokeAsync("status", run.RunId);
        Assert.True(code == AgentCommandExitCodes.Ok, output.GetRawText());
        return output.GetProperty("data");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Status_AfterAppliedRevision_ReturnsNewRevisionDecklist(bool finalized)
    {
        using var run = new Fixture();
        await run.InitAsync();
        var applied = AssertOk(await run.InvokeAsync("", "apply", run.RunId, await run.PreviewCutAsync()), "apply");
        if (finalized)
        {
            AssertOk(await run.InvokeAsync("", "finish", run.RunId), "finish");
        }

        var data = AssertOk(await run.InvokeAsync("", "status", run.RunId), "status").GetProperty("data");

        var revisionId = data.GetProperty("decklistRevisionId").GetGuid();
        Assert.NotEqual(run.InitialId, revisionId);
        Assert.Equal(applied.GetProperty("revisionId").GetGuid(), revisionId);
        Assert.Equal(new[] { Land, Commander }, data.GetProperty("decklist").EnumerateArray()
            .Select(entry => entry.GetProperty("cardId").GetGuid()));
    }

    [Fact]
    public async Task Status_CardWithoutStoredName_StillListed()
    {
        using var run = new Fixture();
        await run.InitAsync();
        var spec = run.State.RunSpec;
        var revision = Require(run.Store.ReadRevision(run.RunId, run.InitialId));
        var runId = Guid.NewGuid();
        Require(run.Store.Create(spec with
        {
            RunId = runId,
            Authorization = spec.Authorization with { RunFamilyId = runId }
        }, revision));

        var data = AssertOk(await run.InvokeAsync("", "status", runId.ToString("D")), "status").GetProperty("data");

        var entries = data.GetProperty("decklist").EnumerateArray().ToArray();
        Assert.Equal(3, entries.Length);
        var unnamed = Assert.Single(entries, entry => entry.GetProperty("cardId").GetGuid() == Cut);
        Assert.True(!unnamed.TryGetProperty("name", out var name) || name.ValueKind == JsonValueKind.Null);
        Assert.Equal(1, unnamed.GetProperty("quantity").GetInt32());
        Assert.Equal(nameof(AgentZone.MainDeck), Text(unnamed, "zone"));
    }

    [Fact]
    public async Task Status_DoesNotChargeBudgetOrMutateState()
    {
        using var run = new Fixture();
        await run.InitAsync();
        run.SpendObservation();
        var beforeCost = run.State.GetChargedCost();
        var beforeFiles = SnapshotFiles();

        var data = AssertOk(await run.InvokeAsync("", "status", run.RunId), "status").GetProperty("data");

        Assert.Equal(run.InitialId, data.GetProperty("decklistRevisionId").GetGuid());
        Assert.NotEmpty(data.GetProperty("decklist").EnumerateArray());
        Assert.Equal(beforeCost, run.State.GetChargedCost());
        Assert.Equal(beforeFiles, SnapshotFiles());
        Assert.Equal(0, run.ProviderCalls);

        (string Path, string Hash)[] SnapshotFiles() =>
            Directory.GetFiles(run.Root, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)
                .Select(path => (path, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))))).ToArray();
    }

    [Fact]
    public async Task Status_DecklistOrder_IsDeterministic()
    {
        using var run = new Fixture();
        await run.InitAsync();
        var spec = run.State.RunSpec;
        var revision = Require(run.Store.ReadRevision(run.RunId, run.InitialId));
        var runId = Guid.NewGuid();
        var catalog = new AgentRunCardCatalog(AgentRunCardCatalog.BlobKind,
            new Dictionary<Guid, AgentRunCatalogCard>
            {
                [Commander] = new() { Name = "A" },
                [Cut] = new() { Name = "B" },
                [Land] = new() { Name = "B" }
            });
        Require(run.Store.Create(spec with
        {
            RunId = runId,
            Authorization = spec.Authorization with { RunFamilyId = runId }
        }, revision with { Entries = revision.Entries.Reverse().ToArray() },
            [JsonSerializer.SerializeToElement(catalog, AgentCommandJson.Stored)]));

        var data = AssertOk(await run.InvokeAsync("", "status", runId.ToString("D")), "status").GetProperty("data");

        Assert.Equal(new[] { Land, Cut, Commander }, data.GetProperty("decklist").EnumerateArray()
            .Select(entry => entry.GetProperty("cardId").GetGuid()));
    }

    [Fact]
    public async Task OtherCommandEnvelope_StatusBlock_HasNoDecklistOrMode()
    {
        using var run = new Fixture();
        await run.InitAsync();

        var data = AssertOk(await run.InvokeAsync("", "status", run.RunId), "status").GetProperty("data");
        Assert.NotEmpty(data.GetProperty("decklist").EnumerateArray());

        var envelope = AssertOk(await run.InvokeAsync("", "observe", run.RunId, run.InitialId.ToString("D"),
            "commander-categories"), "observe");

        var status = envelope.GetProperty("status");
        Assert.Equal(JsonValueKind.Object, status.ValueKind);
        Assert.False(status.TryGetProperty("decklist", out _));
        Assert.False(status.TryGetProperty("decklistRevisionId", out _));
        Assert.False(status.TryGetProperty("mode", out _));
        Assert.False(ContainsDecklist(status));

        static bool ContainsDecklist(JsonElement element) => element.ValueKind switch
        {
            JsonValueKind.Object => element.EnumerateObject().Any(property =>
                property.Name is "decklist" or "decklistRevisionId" || ContainsDecklist(property.Value)),
            JsonValueKind.Array => element.EnumerateArray().Any(ContainsDecklist),
            _ => false
        };
    }

    [Fact]
    public async Task Budget_CumulativeAcrossProcesses_NoReset()
    {
        using var run = new Fixture();
        await run.InitAsync();
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(run.BudgetPath))),
            run.State.RunSpec.Authorization.Budget.ContentHash);
        var first = await run.InvokeAsync("", "observe", run.RunId, run.InitialId.ToString("D"), "commander-categories");
        AssertOk(first, "observe");
        Assert.Equal(1, run.State.GetChargedCost().Observations);
        AssertOk(await run.InvokeAsync("", "observe", run.RunId, run.InitialId.ToString("D"), "commander-categories"), "observe");
        Assert.Equal(2, run.State.GetChargedCost().Observations);

        var preview = await run.PreviewCutAsync();
        AssertOk(await run.InvokeAsync("", "apply", run.RunId, preview), "apply");
        var before = run.State;
        File.WriteAllText(run.SpecPath, JsonSerializer.Serialize(run.Spec with { RunId = before.RunId }, AgentCommandJson.Output));
        var duplicate = await run.InvokeAsync("", "init", run.SpecPath, run.BudgetPath);
        AssertError(duplicate, "init", nameof(AgentErrorCode.RunAlreadyExists), AgentCommandExitCodes.Rejected);
        Assert.Equal(before.CurrentRevisionId, run.State.CurrentRevisionId);
        var status = AssertOk(await run.InvokeAsync("", "status", run.RunId), "status").GetProperty("status");
        var used = status.GetProperty("budget").GetProperty("used");
        Assert.Equal(2, used.GetProperty("observations").GetInt32());
        Assert.Equal(1, used.GetProperty("proposals").GetInt32());
        Assert.Equal(1, used.GetProperty("acceptedRevisions").GetInt32());
        Assert.Equal(before.GetChargedCost(), run.State.GetChargedCost());
    }

    [Theory]
    [InlineData("absent")]
    [InlineData("other run")]
    [InlineData("other target")]
    [InlineData("malformed")]
    [InlineData("missing")]
    [InlineData("unreadable")]
    public async Task Rollback_AbsentOrInvalidAuthorization_ChargesOnlyWhenAbsent(string kind)
    {
        using var run = new Fixture();
        await run.InitAsync();
        var preview = await run.PreviewCutAsync();
        AssertOk(await run.InvokeAsync("", "apply", run.RunId, preview), "apply");
        var before = run.State;
        var current = before.CurrentRevisionId.ToString("D");
        var target = run.InitialId.ToString("D");
        var path = kind switch
        {
            "other run" => run.Authorization(Land, run.InitialId),
            "other target" => run.Authorization(before.RunId, before.CurrentRevisionId),
            "malformed" => run.WriteFile("rollback.json", "{"),
            "missing" => Path.Combine(run.Root, "missing-rollback.json"),
            "unreadable" => run.Root,
            _ => null
        };
        var args = new List<string> { "rollback", run.RunId, current, target };
        if (path is not null)
        {
            args.AddRange(["--authorization", path]);
        }

        var denied = await run.InvokeAsync("", args.ToArray());
        if (path is null)
        {
            Assert.Equal(AgentCommandExitCodes.Rejected, denied.Code);
            Assert.False(denied.Json.GetProperty("ok").GetBoolean());
            Assert.Equal(before.GetChargedCost().Proposals + 1, run.State.GetChargedCost().Proposals);
        }
        else
        {
            AssertError(denied, "rollback", nameof(AgentErrorCode.UserAuthorizationRequired), AgentCommandExitCodes.Rejected);
            Assert.Equal(before.GetChargedCost(), run.State.GetChargedCost());
            Assert.Equal(before.Decisions.Count, run.State.Decisions.Count);
        }
        Assert.Equal(before.CurrentRevisionId, run.State.CurrentRevisionId);
        var charged = run.State.GetChargedCost();
        var valid = run.Authorization(before.RunId, run.InitialId);
        AssertOk(await run.InvokeAsync("", "rollback", run.RunId, current, target, "--authorization", valid), "rollback");
        Assert.Equal(charged, run.State.GetChargedCost());
        Assert.Equal(run.InitialId, run.State.CurrentRevisionId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Command_DiscoverUnderPoolOnlyTrim_RejectsNoProviderCall(bool useObserve)
    {
        using var run = new Fixture(deckTools: new DeckToolFakes());
        await run.InitAsync();
        var budget = run.State.GetChargedCost();
        var args = DiscoverArgs(run, useObserve, CutLabRoleKeys.Scorable[0]);

        AssertError(await run.InvokeAsync("", args), args[0], nameof(AgentErrorCode.UnsupportedPool),
            AgentCommandExitCodes.Rejected);
        Assert.Equal(budget, run.State.GetChargedCost());
        Assert.Empty(run.State.Reservations);
        Assert.Equal(0, run.ProviderCalls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Command_DiscoverUnknownRole_RejectsNoProviderCall(bool useObserve)
    {
        using var run = new Fixture(complete: true, deckTools: new DeckToolFakes());
        await run.InitAsync();
        var budget = run.State.GetChargedCost();
        var args = DiscoverArgs(run, useObserve, "unknown-role");

        AssertError(await run.InvokeAsync("", args), args[0], nameof(AgentErrorCode.InvalidRunInput),
            AgentCommandExitCodes.Rejected);
        Assert.Equal(budget, run.State.GetChargedCost());
        Assert.Empty(run.State.Reservations);
        Assert.Equal(0, run.ProviderCalls);
    }

    [Theory]
    [InlineData("cutlab", typeof(ICutLabAnalysisService))]
    [InlineData("manabase", typeof(IManabaseRunService))]
    [InlineData("analysis", typeof(IDeckAnalysisPacketService))]
    [InlineData("compare", typeof(IDeckComparisonService))]
    [InlineData("diff", typeof(IDeckSyncService))]
    [InlineData("category-suggest", typeof(ICategorySuggestionService))]
    public void Command_ObserveDeckTool_SealedHostResolvesRootAndSuppressedProviders(string tool, Type rootType)
    {
        var options = new AgentToolHostOptions(AgentKnowledgeSource.Local, Path.GetTempPath(), AppContext.BaseDirectory, Api: null);
        var budget = new AgentObservationRequestBudget(() => new NoNetworkHandler());
        using var host = AgentToolHost.Build(options, budget, new Dictionary<string, bool>(), needsLocalKnowledge: false,
            configureServices: services => AgentObservationSession.ConfigureDeckToolServices(services,
                new Dictionary<string, DeckEntry[]>(), reason => throw new InvalidOperationException(reason)));
        using var scope = host.CreateScope();
        var services = scope.ServiceProvider;

        Assert.True(rootType.IsInstanceOfType(services.GetRequiredService(rootType)), tool);
        Assert.IsType<AgentObservationEdhrecTheme>(Assert.Single(services.GetServices<IEdhrecCommanderThemeService>()));
        Assert.IsType<AgentObservationTaggerLookup>(Assert.Single(services.GetServices<IScryfallTaggerLookupService>()));
        Assert.IsType<AgentObservationEdhTop16>(Assert.Single(services.GetServices<IEdhTop16Client>()));
        Assert.IsType<AgentObservationMechanicLookup>(Assert.Single(services.GetServices<IMechanicLookupService>()));
    }

    [Fact]
    public async Task Observe_CutLabOn100CardDeck_ReturnsObservationUnsupported()
    {
        using var run = new Fixture(complete: true, deckTools: new DeckToolFakes());
        await run.InitAsync();

        var response = await run.InvokeAsync("", await DeckToolArgsAsync(run, "cutlab"));

        AssertError(response, "observe", nameof(AgentErrorCode.ObservationUnsupported), AgentCommandExitCodes.Rejected);
    }

    [Fact]
    public async Task Observe_CutLabOn100CardDeck_SkipsChargeEvidenceAndService()
    {
        var tools = new DeckToolFakes();
        using var run = new Fixture(complete: true, deckTools: tools);
        await run.InitAsync();
        var before = run.State;

        await run.InvokeAsync("", await DeckToolArgsAsync(run, "cutlab"));

        var after = run.State;
        Assert.Equal(before.GetChargedCost().Observations, after.GetChargedCost().Observations);
        Assert.Empty(after.Reservations);
        Assert.Equal(before.BlobHashes.ToArray(), after.BlobHashes.ToArray());
        Assert.Equal(0, run.ProviderCalls);
        Assert.Equal(0, tools.CutLabCalls);
    }

    [Theory]
    [InlineData("Legendary Planeswalker — Human", true, 100)]
    [InlineData("Legendary Creature — Human", false, 99)]
    [InlineData("Legendary Creature — Human // Land", true, 99)]
    public async Task Observe_CutLabCommanderCannotBeConfirmed_InvokesServiceAndChargesObservation(
        string commanderTypeLine, bool verifyCommanderIdentity, int mainDeckQuantity)
    {
        var tools = new DeckToolFakes();
        using var run = new Fixture(deckTools: tools, configureSpec: spec => spec with
        {
            InitialDeck = [Card(Commander, zone: AgentZone.CommandZone), Card(Land, mainDeckQuantity)],
            ToolSettings = spec.ToolSettings with { Bracket = 4 },
        }, commanderTypeLine: commanderTypeLine, verifyCommanderIdentity: verifyCommanderIdentity);
        await run.InitAsync();

        var response = await run.InvokeAsync("", await DeckToolArgsAsync(run, "cutlab"));

        AssertOk(response, "observe");
        Assert.Equal(1, run.State.GetChargedCost().Observations);
        Assert.Equal(1, tools.CutLabCalls);
        // The typed seam receives the stored entries themselves, not a pasted revision id.
        Assert.Equal(2, tools.CutLabEntries.Count);
        Assert.Contains(tools.CutLabEntries, entry => entry.Board == "commander" && entry.Quantity == 1);
        Assert.Contains(tools.CutLabEntries, entry => entry.Board == "mainboard" && entry.Quantity == mainDeckQuantity);
        var options = Assert.IsType<CutLabAnalysisOptions>(tools.CutLabOptions);
        // The sealed run bracket reaches the analyzer unchanged rather than defaulting to null.
        Assert.Equal(4, options.Bracket);
        Assert.Null(options.PriorState);
        Assert.False(options.IncludeSideboard);
        Assert.False(options.IncludeMaybeboard);
        Assert.Equal(string.Empty, options.SelectedCommander);
    }

    [Fact]
    public async Task Observe_CutLabCommanderAlsoInMainDeck_RefusesWithoutCharging()
    {
        var tools = new DeckToolFakes();
        using var run = new Fixture(deckTools: tools, configureSpec: spec => spec with
        {
            InitialDeck = [Card(Commander, zone: AgentZone.CommandZone), Card(Commander), Card(Land, 100)]
        });
        await run.InitAsync();

        var response = await run.InvokeAsync("", await DeckToolArgsAsync(run, "cutlab"));

        AssertError(response, "observe", nameof(AgentErrorCode.ObservationUnsupported), AgentCommandExitCodes.Rejected);
        Assert.Equal(0, run.State.GetChargedCost().Observations);
        Assert.Equal(0, tools.CutLabCalls);
    }

    [Fact]
    public async Task Observe_CutLabAboveMaximumPool_ReturnsObservationUnsupported()
    {
        var tools = new DeckToolFakes();
        using var run = new Fixture(deckTools: tools, configureSpec: spec => spec with
        {
            InitialDeck = [Card(Commander, zone: AgentZone.CommandZone), Card(Land, 150), Card(Cut)]
        });
        await run.InitAsync();

        var response = await run.InvokeAsync("", await DeckToolArgsAsync(run, "cutlab"));

        AssertError(response, "observe", nameof(AgentErrorCode.ObservationUnsupported), AgentCommandExitCodes.Rejected);
        Assert.Equal(0, run.State.GetChargedCost().Observations);
        Assert.Equal(0, tools.CutLabCalls);
    }

    [Fact]
    public async Task Observe_CutLabSpellbookServerError_RecordsPartialHealthWithoutCaching()
    {
        var requests = new ConcurrentQueue<Uri>();
        using var run = new Fixture(knowledgeSource: AgentProvider.ProductionCategories, requests: requests,
            fullDeck: FullDeckCards(oversized: true), spellbookStatusCode: HttpStatusCode.InternalServerError);
        await run.InitAsync();

        var response = await run.InvokeAsync("", await DeckToolArgsAsync(run, "cutlab"));
        var evidence = AssertOk(response, "observe").GetProperty("data");

        Assert.Contains(requests, uri => DeckToolTransport.Provider(uri.Host) == AgentProvider.Spellbook);
        Assert.False(evidence.GetProperty("result").GetProperty("comboDataAvailable").GetBoolean());
        Assert.Contains(evidence.GetProperty("warnings").EnumerateArray(),
            warning => warning.GetString() == "Commander Spellbook combo data was unavailable.");
        Assert.Equal(nameof(AgentEvidenceStatus.Partial), Text(evidence, "status"));
        Assert.Equal(nameof(AgentEvidenceCompleteness.Partial), Text(evidence, "completeness"));
        var health = Assert.Single(run.State.ObservationHealth, entry => entry.Tool == "cutlab");
        Assert.Equal(AgentEvidenceStatus.Partial, health.Status);
        Assert.Contains("Commander Spellbook", health.Reason, StringComparison.Ordinal);
        Assert.Empty(run.State.ObservationCache);
    }

    [Fact]
    public async Task Observe_CutLabCategoryRedirect_ReportsStoredGuidanceInErrorAndStatus()
    {
        using var run = new Fixture(knowledgeSource: AgentProvider.ProductionCategories, requests: new ConcurrentQueue<Uri>(),
            fullDeck: FullDeckCards(oversized: true), categoryRedirect: new Uri("https://prefix-Fixture-Key.test/final?fixture-key"));
        await run.InitAsync();

        var response = await run.InvokeAsync("", await DeckToolArgsAsync(run, "cutlab"));

        AssertError(response, "observe", nameof(AgentErrorCode.ObservationFailed), AgentCommandExitCodes.Rejected);
        Assert.Equal(JsonValueKind.Null, response.Json.GetProperty("data").ValueKind);
        var stored = Assert.Single(run.State.ObservationHealth, entry => entry.Tool == "cutlab").Reason;
        Assert.Contains("knowledge-unavailable: Redirected", stored);
        Assert.Contains("prefix-[redacted].test", stored);
        Assert.Contains("Set DECKFLOW_AGENT_API_URL to the final address", stored);
        Assert.Equal(stored, Text(response.Json.GetProperty("error"), "message"));

        var status = AssertOk(await run.InvokeAsync("", "status", run.RunId), "status");
        var health = Assert.Single(status.GetProperty("status").GetProperty("evidence")
            .GetProperty("observationHealth").EnumerateArray(), entry => Text(entry, "tool") == "cutlab");
        Assert.Equal(stored, Text(health, "reason"));
        Assert.DoesNotContain("fixture-key", response.Json.GetRawText(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("fixture-key", status.GetRawText(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Observe_CutLabSpellbookErrorAndEdhrecSuppression_RecordsBothReasons()
    {
        using var run = new Fixture(knowledgeSource: AgentProvider.ProductionCategories,
            requests: new ConcurrentQueue<Uri>(), fullDeck: FullDeckCards(oversized: true),
            spellbookStatusCode: HttpStatusCode.InternalServerError);
        await run.InitAsync();

        var response = await run.InvokeAsync("", await DeckToolArgsAsync(run, "cutlab"));
        var evidence = AssertOk(response, "observe").GetProperty("data");
        var health = Assert.Single(run.State.ObservationHealth, entry => entry.Tool == "cutlab");

        const string expected = "Commander Spellbook combo data was unavailable. EDHREC commander themes were suppressed.";
        Assert.Equal(expected, Text(evidence, "diagnostic"));
        Assert.Equal(expected, health.Reason);
    }

    [Theory]
    [InlineData("cutlab", AgentProvider.ProductionCategories, "EDHREC commander themes were suppressed.")]
    public async Task Command_ObserveDeckTools_SealedHostSuppressesUnauthorizedProviders(
        string tool, AgentProvider knowledgeSource, string suppression)
    {
        var requests = new ConcurrentQueue<Uri>();
        // Why: Cut Lab only trims pools with at least 101 non-commander cards, so it observes a
        // 102-card trim fixture.
        using var run = new Fixture(complete: tool != "cutlab", knowledgeSource: knowledgeSource, requests: requests,
            fullDeck: tool == "cutlab" ? FullDeckCards(oversized: true) : null);
        await run.InitAsync();

        var response = await run.InvokeAsync("", await DeckToolArgsAsync(run, tool));
        var evidence = AssertOk(response, "observe").GetProperty("data");
        Assert.Equal(nameof(AgentEvidenceCompleteness.Partial), Text(evidence, "completeness"));
        Assert.Equal(nameof(AgentEvidenceStatus.Partial), Text(evidence, "status"));
        var warnings = evidence.GetProperty("warnings").EnumerateArray().Select(warning => warning.GetString()).ToArray();
        Assert.Contains(warnings, warning => warning?.Contains(suppression, StringComparison.Ordinal) == true);

        Assert.All(requests, uri => Assert.True(DeckToolTransport.IsFixtureHost(uri.Host), uri.AbsoluteUri));
        var providers = requests.Select(uri => DeckToolTransport.Provider(uri.Host)).OfType<AgentProvider>()
            .Distinct().Order().ToArray();
        Assert.Contains(tool == "cutlab" ? AgentProvider.Scryfall : AgentProvider.ProductionCategories, providers);
        Assert.Equal(providers[0].ToString(), Text(evidence, "provider"));
        Assert.Equal(requests.First(uri => DeckToolTransport.Provider(uri.Host) == providers[0]).GetLeftPart(UriPartial.Authority),
            Text(evidence.GetProperty("fingerprint"), "remoteEndpoint"));
        var contacted = warnings.Where(warning => warning?.StartsWith("Contacted providers include ", StringComparison.Ordinal) == true);
        if (providers.Length > 1)
        {
            Assert.Equal($"Contacted providers include {string.Join(", ", providers)}.", Assert.Single(contacted));
        }
        else
        {
            Assert.Empty(contacted);
        }
    }

    [Theory]
    [InlineData("cutlab")]
    [InlineData("manabase")]
    [InlineData("analysis")]
    [InlineData("compare")]
    [InlineData("diff")]
    [InlineData("category-suggest")]
    public async Task Command_ObserveDeckTools_FullDeck_WithinNestedCap(string tool)
    {
        var requests = new ConcurrentQueue<Uri>();
        var cards = FullDeckCards(oversized: tool == "cutlab");
        // Why: compare and diff need a second stored revision. A trim run from 101 cards makes the
        // one-card cut an accepted revision; a goal-free tune swap would stay exploration-only.
        // Cut Lab only trims pools with at least 101 non-commander cards, so it observes a
        // 102-card initial revision.
        var twoRevisions = tool is "compare" or "diff";
        var oversized = tool == "cutlab";
        using var run = new Fixture(complete: !twoRevisions && !oversized, knowledgeSource: AgentProvider.ProductionCategories,
            requests: requests, fullDeck: cards, configureSpec: spec => tool is "analysis" or "manabase"
                ? spec with
                {
                    ToolSettings = spec.ToolSettings with
                    {
                        FeatureFlags = DraftRunSpecTool.BuildDraftAnalysisFlags(FeatureFlagSeedDefaults.SeedDefaults)
                    }
                }
                : spec);
        await run.InitAsync();
        var revision = run.InitialId;
        if (twoRevisions)
        {
            AssertOk(await run.InvokeAsync("", "apply", run.RunId, await run.PreviewCutAsync()), "apply");
            revision = run.State.CurrentRevisionId;
        }

        Assert.Equal(oversized ? 102 : 100, Require(run.Store.ReadRevision(run.RunId, revision)).Entries.Count);
        string[] args = ["observe", run.RunId, revision.ToString("D"), tool];
        if (revision != run.InitialId)
        {
            args = [.. args, "--against", run.InitialId.ToString("D")];
        }

        var response = await run.InvokeAsync("", args);
        var hostCounts = string.Join(", ", requests.GroupBy(uri => uri.Host).OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => $"{group.Key}={group.Count()}"));
        var details = $"{tool}: {requests.Count} requests sent ({hostCounts}). {response.Json.GetRawText()}";
        var error = response.Json.GetProperty("error");
        Assert.True(requests.Count <= AgentCostTable.MaxDeckToolNestedRequests
            && (error.ValueKind == JsonValueKind.Null || Text(error, "code") != nameof(AgentErrorCode.NestedRequestCap)), details);
        Assert.True(response.Code == AgentCommandExitCodes.Ok, details);
        Assert.All(requests, uri => Assert.True(DeckToolTransport.IsFixtureHost(uri.Host), uri.AbsoluteUri));

        if (tool == "manabase")
        {
            Assert.DoesNotContain(requests, uri => DeckToolTransport.Provider(uri.Host) == AgentProvider.Spellbook);
        }

        if (tool == "analysis")
        {
            var evidence = response.Json.GetProperty("data");
            Assert.Equal(nameof(AgentEvidenceCompleteness.Complete), Text(evidence, "completeness"));
            var result = evidence.GetProperty("result");
            var coverage = result.GetProperty("coverage");
            Assert.Equal("complete", Text(coverage, "comboData"));
            Assert.Equal("complete", Text(coverage, "cardResolution"));
            Assert.Equal(100, coverage.GetProperty("resolvedCardCount").GetInt32());
            Assert.Equal(100, coverage.GetProperty("requiredCardCount").GetInt32());
            Assert.False(coverage.GetProperty("provisional").GetBoolean());
            Assert.Empty(coverage.GetProperty("reasonCodes").EnumerateArray());
            Assert.Equal(JsonValueKind.Number, result.GetProperty("powerBand").ValueKind);
            Assert.Equal(JsonValueKind.Number, result.GetProperty("speedBand").ValueKind);
            Assert.Equal(JsonValueKind.Number, result.GetProperty("controlBand").ValueKind);
            Assert.Equal(JsonValueKind.Number, result.GetProperty("consistencyBand").ValueKind);
        }
    }

    [Fact]
    public async Task Command_ObserveDeckTools_RulesDownloadsAreSingleFlight()
    {
        var requests = new ConcurrentQueue<Uri>();
        var landingPage = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var options = new AgentToolHostOptions(AgentKnowledgeSource.Local, Path.GetTempPath(), AppContext.BaseDirectory, Api: null);
        var budget = new AgentObservationRequestBudget(() => new DeckToolTransport(requests, FullDeckCards(), landingPage.Task));
        using var host = AgentToolHost.Build(options, budget, new Dictionary<string, bool>(), needsLocalKnowledge: false,
            configureServices: services => AgentObservationSession.ConfigureDeckToolServices(services,
                new Dictionary<string, DeckEntry[]>(), _ => { }));
        var lookup = host.GetRequiredService<IMechanicLookupService>();

        var results = Task.WhenAll(lookup.LookupAsync("Flying"), lookup.LookupAsync("Vigilance"), lookup.LookupAsync("Flash"));
        landingPage.SetResult();

        Assert.All(await results, result => Assert.True(result.Found, result.Query));
        Assert.Equal(new[] { "magic.wizards.com", "media.wizards.com" }, requests.Select(uri => uri.Host));
    }

    [Theory]
    [InlineData("edhrec")]
    [InlineData("scryfall-tagger")]
    [InlineData("render-api")]
    [InlineData("unmapped-client")]
    [InlineData("commander-banlist")]
    public async Task Observe_BlocksUnapprovedNamedClientRequestsAndChargesFailure(string clientName)
    {
        using var run = new Fixture();
        await run.InitAsync();
        var flags = run.State.RunSpec.ToolSettings.FeatureFlags;
        var options = new AgentToolHostOptions(AgentKnowledgeSource.Local, run.Root, AppContext.BaseDirectory, Api: null);
        var uri = new Uri("https://api.scryfall.com/cards/named?exact=Island");
        var requests = new ConcurrentQueue<Uri>();
        HttpRequestException? blocked = null;
        var session = new AgentObservationSession(run.Store, run.RunId, run.Root, null, run.Clock, _ => null,
            async (_, _, budget, token) =>
            {
                using var host = AgentToolHost.Build(options, budget, flags, needsLocalKnowledge: false);
                using var client = host.GetRequiredService<IHttpClientFactory>().CreateClient(clientName);
                try
                {
                    await client.GetStringAsync(uri, token);
                }
                catch (HttpRequestException exception)
                {
                    blocked = exception;
                }

                return new AgentToolEnvelope
                {
                    Ok = true,
                    Tool = "commander-categories",
                    KnowledgeSource = "local",
                    Data = new CommanderCategoriesData("Fixture Commander", [], [], 0,
                        new CardDeckTotalsData(0, new Dictionary<string, int>()))
                };
            }, transportHandlerFactory: () => new DeckToolTransport(requests, run.Spec.CanonicalCards), sealedFeatureFlags: flags);

        var result = await session.ObserveCommanderCategoriesAsync(AgentKnowledgeSource.Local, "Fixture Commander");
        Assert.NotNull(blocked);
        Assert.Equal(AgentErrorCode.ObservationFailed, result.Error);
        Assert.Equal(AgentEvidenceStatus.Unavailable, result.Value!.Status);
        Assert.Equal(1, run.State.GetChargedCost().Observations);
        Assert.Equal(AgentReservationStatus.Failed, Assert.Single(run.State.Reservations).Status);
        Assert.Empty(requests);

        using var ordinaryHost = AgentToolHost.Build(options, null, flags, needsLocalKnowledge: false,
            configureServices: services => services.AddHttpClient(clientName)
                .ConfigurePrimaryHttpMessageHandler(() => new DeckToolTransport(requests, run.Spec.CanonicalCards)));
        using var ordinaryClient = ordinaryHost.GetRequiredService<IHttpClientFactory>().CreateClient(clientName);
        await ordinaryClient.GetStringAsync(uri);
        Assert.Equal(uri, Assert.Single(requests));
    }

    private static readonly Guid FullDeckReplacement = Guid.Parse("00000000-0000-0000-0000-000000000004");

    private static readonly Guid FullDeckOversizedExtra = Guid.Parse("00000000-0000-0000-0000-000000000005");

    private static AgentCommandRunSpec SealAnalysisScore(AgentCommandRunSpec spec) => spec with
    {
        ToolSettings = spec.ToolSettings with
        {
            FeatureFlags = new Dictionary<string, bool>(spec.ToolSettings.FeatureFlags)
            {
                [DeckAnalysisPacketService.MultiAxisScoreFlag] = true
            }
        }
    };

    [Fact]
    public async Task Observe_AnalysisWithSealedScore_ProjectsBands()
    {
        var rationale = new DeckScoreRationale("Fixture signal");
        var score = new DeckMultiAxisScore(4, 3, 2, 1, rationale, rationale, rationale, rationale, 3, "Fixture cross-check", true);
        using var run = new Fixture(deckTools: new DeckToolFakes { AnalysisScore = score }, configureSpec: SealAnalysisScore);
        await run.InitAsync();

        var evidence = Assert.IsType<AgentEvidence<ObservedAnalysis>>(await run.ObserveDeckToolAsync("analysis"));
        var analysis = Assert.IsType<ObservedAnalysis>(evidence.Result);
        Assert.Equal(score.PowerBand, analysis.PowerBand);
        Assert.Equal(score.SpeedBand, analysis.SpeedBand);
        Assert.Equal(score.ControlBand, analysis.ControlBand);
        Assert.Equal(score.ConsistencyBand, analysis.ConsistencyBand);
        Assert.Equal(AgentEvidenceCompleteness.Complete, evidence.Completeness);
        var coverage = Assert.IsType<ObservedAnalysisCoverage>(analysis.Coverage);
        Assert.Equal("complete", coverage.ComboData);
        Assert.Equal("complete", coverage.CardResolution);
        Assert.Equal(2, coverage.ResolvedCardCount);
        Assert.Equal(2, coverage.RequiredCardCount);
        Assert.False(coverage.Provisional);
        Assert.Empty(coverage.ReasonCodes);
    }

    private static IReadOnlyDictionary<Guid, AgentCommandRunSpec.CardIdentity> FullDeckCards(bool oversized = false)
    {
        string[] places = ["Moonlit", "Cloudbank", "Mistveil", "Silverfin", "Tideglass", "Stormwatch", "Rimewater", "Windcrest", "Wavecrest", "Starlit", "Frostwake"];
        string[] kinds = ["Harbor", "Cove", "Reef", "Lookout", "Navigator", "Drake", "Sage", "Sentinel", "Skirmisher"];
        var cards = places.SelectMany(place => kinds, (place, kind) => $"{place} {kind}")
            .Select((name, index) => (Id: index == 0 ? Cut : new Guid(index, 0, 0, new byte[8]), Name: name))
            .ToDictionary(card => card.Id, card => new AgentCommandRunSpec.CardIdentity
            {
                Name = card.Name
            });
        cards.Add(AgentCommandTests.Commander, new AgentCommandRunSpec.CardIdentity
        {
            Name = "Aven Sky Marshal"
        });
        cards.Add(FullDeckReplacement, new AgentCommandRunSpec.CardIdentity
        {
            Name = "Seabreeze Harbor"
        });
        if (oversized)
        {
            cards.Add(FullDeckOversizedExtra, new AgentCommandRunSpec.CardIdentity
            {
                Name = "Seabreeze Lookout"
            });
        }

        return cards;
    }

    [Theory]
    [InlineData("cutlab", typeof(ObservedCutLab))]
    [InlineData("manabase", typeof(ObservedManabase))]
    [InlineData("analysis", typeof(ObservedAnalysis))]
    [InlineData("compare", typeof(ObservedCompare))]
    [InlineData("diff", typeof(ObservedDiff))]
    [InlineData("category-suggest", typeof(ObservedCategorySuggest))]
    public async Task Command_ObserveRemainingTools_TypedStructuredDataOnly(string tool, Type projection)
    {
        var tools = new DeckToolFakes();
        using var run = new Fixture(deckTools: tools,
            fullDeck: tool == "cutlab" ? FullDeckCards(oversized: true) : null,
            configureSpec: tool == "analysis" ? SealAnalysisScore : null);
        await run.InitAsync();
        var args = await DeckToolArgsAsync(run, tool);
        var evidence = await run.ObserveDeckToolAsync(tool);
        var evidenceType = typeof(AgentEvidence<>).MakeGenericType(projection);
        Assert.NotNull(evidence);
        Assert.Equal(evidenceType, evidence.GetType());
        Assert.Equal(projection, evidenceType.GetProperty("Result")!.GetValue(evidence)!.GetType());
        Assert.Equal(1, run.State.GetChargedCost().Observations);
        Assert.Equal(1, run.ProviderCalls);
        Assert.Equal(tool == "cutlab" ? 1 : 0, tools.CutLabCalls);

        var output = AssertOk(await run.InvokeAsync("", args), "observe").GetProperty("data");
        var result = output.GetProperty("result");
        var declared = projection.GetProperties()
            .Select(property => JsonNamingPolicy.CamelCase.ConvertName(property.Name)).Order().ToArray();
        Assert.Equal(declared, result.EnumerateObject().Select(property => property.Name).Order().ToArray());
        if (tool == "analysis")
        {
            var coverage = result.GetProperty("coverage");
            Assert.Equal(new[] { "cardResolution", "comboData", "provisional", "reasonCodes", "requiredCardCount", "resolvedCardCount" },
                coverage.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal).ToArray());
        }
        Assert.False(string.IsNullOrWhiteSpace(Text(output.GetProperty("fingerprint"), "localVersion")));
        Assert.Equal(2, run.State.GetChargedCost().Observations);
    }

    [Theory]
    [InlineData("cutlab")]
    [InlineData("manabase")]
    [InlineData("analysis")]
    [InlineData("compare")]
    [InlineData("diff")]
    [InlineData("category-suggest")]
    public async Task Command_ObserveRemainingTools_NoPromptPackets(string tool)
    {
        using var run = new Fixture(deckTools: new DeckToolFakes(),
            fullDeck: tool == "cutlab" ? FullDeckCards(oversized: true) : null,
            configureSpec: tool == "analysis" ? SealAnalysisScore : null);
        await run.InitAsync();
        var args = await DeckToolArgsAsync(run, tool);
        var output = AssertOk(await run.InvokeAsync("", args), "observe");
        var json = output.GetRawText();

        Assert.Equal(1, run.ProviderCalls);
        Assert.DoesNotContain(DeckToolFakes.Sentinel, json, StringComparison.Ordinal);
        Assert.DoesNotContain("packet", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("prompt", json, StringComparison.OrdinalIgnoreCase);
        var resultJson = output.GetProperty("data").GetProperty("result").GetRawText();
        foreach (var dropped in DeckToolFakes.DroppedFields(tool))
        {
            Assert.DoesNotContain($"\"{dropped}\"", resultJson, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static string[] DiscoverArgs(Fixture run, bool useObserve, string role) =>
        useObserve
            ? ["observe", run.RunId, run.InitialId.ToString("D"), "discover", "--role", role]
            : ["discover", run.RunId, run.InitialId.ToString("D"), "--role", role];

    /// <summary>Every bracket-dependent deck tool rejects a missing or mismatched ruleset seal.</summary>
    [Theory]
    [InlineData("analysis", null)]
    [InlineData("analysis", "previous-ruleset")]
    [InlineData("compare", null)]
    [InlineData("compare", "previous-ruleset")]
    [InlineData("cutlab", null)]
    [InlineData("cutlab", "previous-ruleset")]
    [InlineData("manabase", null)]
    [InlineData("manabase", "previous-ruleset")]
    public async Task Observe_DeckToolWithMissingOrMismatchedRuleset_Rejects(string tool, string? sealedId)
    {
        using var run = new Fixture(deckTools: new DeckToolFakes(),
            fullDeck: tool == "cutlab" ? FullDeckCards(oversized: true) : null,
            configureSpec: tool == "analysis" ? SealAnalysisScore : null);
        await run.InitAsync();
        var args = await DeckToolArgsAsync(run, tool);
        RewriteRulesetSeal(run.Root, run.RunId, sealedId);
        var providerCalls = run.ProviderCalls;

        AssertRulesetRejection(await run.InvokeAsync("", args), sealedId);
        Assert.Equal(providerCalls, run.ProviderCalls);
    }

    /// <summary>Empty and whitespace Commander ruleset seals are reported as missing.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public async Task Observe_BlankRulesetSeal_RejectsAsMissing(string sealedId)
    {
        using var run = new Fixture(deckTools: new DeckToolFakes(), configureSpec: SealAnalysisScore);
        await run.InitAsync();
        RewriteRulesetSeal(run.Root, run.RunId, sealedId);

        AssertRulesetRejection(await run.InvokeAsync("", await DeckToolArgsAsync(run, "analysis")), null);
        Assert.Equal(0, run.ProviderCalls);
    }

    /// <summary>A missing current ruleset cannot match a missing seal or invoke the tool.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public async Task Observe_MissingCurrentRulesetAndSeal_RejectsWithoutInvokingTool(string? currentId)
    {
        using var run = new Fixture(deckTools: new DeckToolFakes(), configureSpec: SealAnalysisScore);
        run.ReadCommanderRulesetId = () => currentId;
        await run.InitAsync();
        RewriteRulesetSeal(run.Root, run.RunId, null);

        var response = await run.InvokeAsync("", await DeckToolArgsAsync(run, "analysis"));

        AssertRulesetRejection(response, null, "unavailable");
        Assert.Contains("The current Commander ruleset could not be read.", Text(response.Json.GetProperty("error"), "message"));
        Assert.Equal(0, run.ProviderCalls);
    }

    /// <summary>A reader exception rejects the observation before the tool runs.</summary>
    [Fact]
    public async Task Observe_CurrentRulesetReaderThrows_RejectsWithoutInvokingTool()
    {
        using var run = new Fixture(deckTools: new DeckToolFakes(), configureSpec: SealAnalysisScore);
        run.ReadCommanderRulesetId = () => throw new InvalidOperationException("Fixture ruleset reader failed.");
        await run.InitAsync();

        var response = await run.InvokeAsync("", await DeckToolArgsAsync(run, "analysis"));

        AssertRulesetRejection(response, run.State.RunSpec.ToolSettings.CommanderRulesetId, "unavailable");
        Assert.Contains("The current Commander ruleset could not be read.", Text(response.Json.GetProperty("error"), "message"));
        Assert.Equal(0, run.ProviderCalls);
    }

    /// <summary>A cached observation cannot bypass the Commander ruleset guard.</summary>
    [Fact]
    public async Task Observe_CachedAnalysisWithMismatchedRuleset_RejectsWithoutInvokingTool()
    {
        using var run = new Fixture(deckTools: new DeckToolFakes(), configureSpec: SealAnalysisScore);
        var sealedId = AgentToolOptions.Ruleset.RulesetId;
        var currentId = sealedId;
        run.ReadCommanderRulesetId = () => currentId;
        await run.InitAsync();
        var args = await DeckToolArgsAsync(run, "analysis");
        AssertOk(await run.InvokeAsync("", args), "observe");
        Assert.Single(run.State.ObservationCache);
        var providerCalls = run.ProviderCalls;
        AssertOk(await run.InvokeAsync("", args), "observe");
        Assert.Equal(providerCalls, run.ProviderCalls);

        currentId = "different-current-ruleset";

        AssertRulesetRejection(await run.InvokeAsync("", args), sealedId, currentId);
        Assert.Single(run.State.ObservationCache);
        Assert.Equal(providerCalls, run.ProviderCalls);
    }

    /// <summary>Only candidates with a sealed bracket require a matching Commander ruleset seal.</summary>
    [Theory]
    [InlineData(4, null)]
    [InlineData(4, "previous-ruleset")]
    [InlineData(null, null)]
    [InlineData(null, "previous-ruleset")]
    public async Task Observe_CandidatesWithMissingOrMismatchedRuleset_RequiresSealOnlyWithBracket(int? bracket, string? sealedId)
    {
        var transport = new CandidateTransport(Page());
        using var run = CandidateRun(transport, bracket: bracket);
        await run.InitAsync();
        RewriteRulesetSeal(run.Root, run.RunId, sealedId);

        var response = await InvokeCandidatesAsync(run);

        if (bracket.HasValue)
        {
            AssertRulesetRejection(response, sealedId);
            Assert.Empty(transport.Requests);
            Assert.Empty(run.State.ObservationCache);
        }
        else
        {
            AssertOk(response, "observe");
            Assert.NotEmpty(transport.Requests);
        }
    }

    /// <summary>Goldfish observations still run on legacy specs without a ruleset seal.</summary>
    [Fact]
    public async Task Observe_GoldfishWithoutRulesetSeal_Succeeds()
    {
        using var run = new AgentGoldfishTests.GoldfishFixture();
        await run.InitAsync(AgentGoldfishTests.GoldfishParameters());
        RewriteRulesetSeal(run.Root, run.RunId, null);

        var (code, output) = await run.ObserveAsync();

        Assert.True(code == AgentCommandExitCodes.Ok, output.GetRawText());
    }

    /// <summary>Analysis sends the Commander tier, current name, and ruleset ID for preset and default tiers.</summary>
    [Theory]
    [InlineData(4, 4, "High-Power")]
    [InlineData(null, 3, "Clash")]
    public async Task Observe_AnalysisWithPresetOrDefaultTier_SendsTierNameAndRuleset(int? bracket, int tier, string name)
    {
        var tools = new DeckToolFakes();
        using var run = new Fixture(deckTools: tools, configureSpec: spec =>
            SealAnalysisScore(spec with { ToolSettings = spec.ToolSettings with { Bracket = bracket } }));
        await run.InitAsync();

        AssertOk(await run.InvokeAsync("", await DeckToolArgsAsync(run, "analysis")), "observe");

        var request = Assert.IsType<DeckAnalysisRequest>(tools.AnalysisRequest);
        Assert.Equal(tier, request.TargetCommanderBracketTier);
        Assert.Equal(name, request.TargetCommanderBracket);
        Assert.Equal(AgentToolOptions.Ruleset.RulesetId, request.CommanderRulesetId);
    }

    /// <summary>Manabase observation hands the stored entries to the typed run and keeps the revision ID as the request source.</summary>
    [Theory]
    [InlineData(4)]
    [InlineData(null)]
    public async Task Observe_Manabase_SendsStoredEntriesThroughLoadedDeckRoute(int? bracket)
    {
        var tools = new DeckToolFakes();
        using var run = new Fixture(deckTools: tools, configureSpec: spec =>
            spec with { ToolSettings = spec.ToolSettings with { Bracket = bracket } });
        await run.InitAsync();

        var output = AssertOk(await run.InvokeAsync("", await DeckToolArgsAsync(run, "manabase")), "observe")
            .GetProperty("data").GetProperty("result");

        Assert.Equal(1, tools.LoadedDeckCalls);
        var request = Assert.IsType<ManabaseRunRequest>(tools.LoadedDeckRequest);
        Assert.Equal(run.InitialId.ToString("D"), request.DeckSource);
        Assert.Equal(bracket, request.Bracket);
        var loaded = Assert.IsType<DeckSourceLoadResult>(tools.LoadedDeck);
        Assert.Null(loaded.FallbackNotice);
        Assert.Equal(
            [("Fixture Commander", 1, "commander"), ("Fixture Cut", 1, "mainboard"), ("Island", 99, "mainboard")],
            loaded.Entries.Select(entry => (entry.Name, entry.Quantity, entry.Board)).Order().ToArray());
        Assert.Equal(
            ["actualLands", "commanderChoices", "commanderSelectionRequired", "effectiveMode", "hasIssues",
                "requestedBracket", "requestedBracketSource", "targetLands", "unresolved"],
            output.EnumerateObject().Select(property => property.Name).Order().ToArray());
    }

    /// <summary>Compare sends both Commander tier fields and names with the current ruleset ID.</summary>
    [Fact]
    public async Task Observe_CompareWithSealedTier_SendsBothTiersAndRuleset()
    {
        var tools = new DeckToolFakes();
        using var run = new Fixture(deckTools: tools, configureSpec: spec =>
            spec with { ToolSettings = spec.ToolSettings with { Bracket = 4 } });
        await run.InitAsync();

        AssertOk(await run.InvokeAsync("", await DeckToolArgsAsync(run, "compare")), "observe");

        var request = Assert.IsType<DeckComparisonRequest>(tools.ComparisonRequest);
        Assert.Equal(4, request.DeckABracketTier);
        Assert.Equal(4, request.DeckBBracketTier);
        Assert.Equal("High-Power", request.DeckABracket);
        Assert.Equal("High-Power", request.DeckBBracket);
        Assert.Equal(AgentToolOptions.Ruleset.RulesetId, request.CommanderRulesetId);
    }

    private static void AssertRulesetRejection(CommandResult result, string? sealedId, string? currentId = null)
    {
        AssertError(result, "observe", nameof(AgentErrorCode.InvalidRunInput), AgentCommandExitCodes.Rejected);
        var message = Text(result.Json.GetProperty("error"), "message");
        Assert.Contains($"Sealed Commander ruleset: {sealedId ?? "none"}.", message);
        Assert.Contains($"Current Commander ruleset: {currentId ?? AgentToolOptions.Ruleset.RulesetId}.", message);
        Assert.Contains("The run must be re-initialised.", message);
    }

    private static void RewriteRulesetSeal(string root, string runId, string? sealedId)
    {
        var statePath = Path.Combine(root, "agent-runs", runId, "state.json");
        var state = JsonNode.Parse(File.ReadAllBytes(statePath))!.AsObject();
        var payload = state["payload"]!;
        var settings = payload["runSpec"]!["toolSettings"]!.AsObject();

        // The existing payload is in canonical key order. Keep that order and refresh the checksum.
        if (sealedId is null)
        {
            Assert.True(settings.Remove("commanderRulesetId"));
        }
        else
        {
            settings["commanderRulesetId"] = sealedId;
        }

        state["sha256"] = AgentHash.Sha256(JsonSerializer.SerializeToUtf8Bytes(payload));
        File.WriteAllText(statePath, state.ToJsonString());
    }

    private static async Task<string[]> DeckToolArgsAsync(Fixture run, string tool)
    {
        if (tool is not ("compare" or "diff"))
        {
            return ["observe", run.RunId, run.InitialId.ToString("D"), tool];
        }

        AssertOk(await run.InvokeAsync("", "apply", run.RunId, await run.PreviewCutAsync()), "apply");
        return ["observe", run.RunId, run.State.CurrentRevisionId.ToString("D"), tool, "--against", run.InitialId.ToString("D")];
    }

    private static async Task<JsonElement> StatusAfterStrategicPreviewAsync(int strategicGoalIndex, AgentStrategicJudgment candidate)
    {
        using var run = new Fixture(complete: true, goals:
        [
            AgentAnalyzeWorkflowFixture.RoleGoal(),
            new AgentGoal { Kind = AgentGoalKind.StrategicAssessment }
        ], goalEvidenceProducer: new AgentGoalEvidenceProducerFixture());
        await run.InitAsync();

        var change = JsonSerializer.Serialize(new
        {
            BaseRevisionId = run.InitialId,
            Adds = new[] { Card(Land) },
            Removes = new[] { Card(Cut) },
            StrategicAssessments = new[]
            {
                new AgentPreviewStrategicAssessment
                {
                    GoalIndex = strategicGoalIndex,
                    Baseline = new AgentStrategicJudgment
                    {
                        Assessment = AgentQualitativeAssessment.Neutral,
                        Reason = "One engine outlet."
                    },
                    Candidate = candidate
                }
            }
        }, AgentCommandJson.Output);
        var preview = AssertOk(await run.InvokeAsync(change, "preview", run.RunId), "preview");
        AssertOk(await run.InvokeAsync("", "apply", run.RunId, Text(preview, "previewId")), "apply");

        return AssertOk(await run.InvokeAsync("", "status", run.RunId), "status");
    }

    private static JsonElement AssertOk(CommandResult result, string command)
    {
        Assert.True(result.Code == AgentCommandExitCodes.Ok, result.Json.GetRawText());
        AssertEnvelope(result.Json, command, true);
        Assert.Equal(JsonValueKind.Null, result.Json.GetProperty("error").ValueKind);
        return result.Json;
    }

    private static void AssertError(CommandResult result, string command, string error, int exitCode)
    {
        Assert.True(result.Code == exitCode, result.Json.GetRawText());
        AssertEnvelope(result.Json, command, false);
        Assert.Equal(error, Text(result.Json.GetProperty("error"), "code"));
        Assert.False(string.IsNullOrWhiteSpace(Text(result.Json.GetProperty("error"), "message")));
    }

    private static void AssertEnvelope(JsonElement json, string command, bool ok)
    {
        Assert.Equal(1, json.GetProperty("schemaVersion").GetInt32());
        Assert.Equal(command, Text(json, "command"));
        Assert.Equal(ok, json.GetProperty("ok").GetBoolean());
    }

    private static string Text(JsonElement json, string property) => json.GetProperty(property).GetString()!;

    private static T Require<T>(AgentRunStoreResult<T> result) where T : class
    {
        Assert.True(result.Error is null, result.Diagnostic ?? result.Error.ToString());
        return Assert.IsType<T>(result.Value);
    }

    private static AgentCardQuantity Card(Guid id, int quantity = 1, AgentZone zone = AgentZone.MainDeck) => new()
    {
        CardId = id,
        Quantity = quantity,
        Zone = zone
    };

    private static string Change(Guid basis, IReadOnlyList<AgentCardQuantity>? adds = null,
        IReadOnlyList<AgentCardQuantity>? removes = null, string? rationale = null) =>
        JsonSerializer.Serialize(new
        {
            BaseRevisionId = basis,
            Adds = adds ?? [],
            Removes = removes ?? [],
            Rationale = rationale
        }, AgentCommandJson.Output);

    private sealed record CommandResult(int Code, JsonElement Json);

    [Fact]
    public async Task Rollback_SupervisedWithValidAuthorization_RejectsWithoutCharge()
    {
        using var run = new Fixture();
        await run.InitAsync();
        AssertOk(await run.InvokeAsync("", "apply", run.RunId, await run.PreviewCutAsync()), "apply");
        var before = run.State;
        var authorization = run.Authorization(before.RunId, run.InitialId);
        run.EnvironmentOverrides["DECKFLOW_AGENT_SUPERVISED"] = "1";

        var result = await run.InvokeAsync("", "rollback", run.RunId, before.CurrentRevisionId.ToString("D"),
            run.InitialId.ToString("D"), "--authorization", authorization);

        AssertError(result, "rollback", nameof(AgentErrorCode.UserAuthorizationRequired), AgentCommandExitCodes.Rejected);
        Assert.Equal(before.GetChargedCost(), run.State.GetChargedCost());
        Assert.Equal(before.CurrentRevisionId, run.State.CurrentRevisionId);
    }

    [Fact]
    public async Task Observe_DifferentLaunchedRunId_RejectsWithoutCharge()
    {
        using var run = new Fixture();
        await run.InitAsync();
        var before = run.State;
        run.EnvironmentOverrides["DECKFLOW_AGENT_RUN_ID"] = Guid.NewGuid().ToString("D");

        AssertError(await run.InvokeAsync("", "observe", run.RunId, run.InitialId.ToString("D"), "commander-categories"),
            "observe", nameof(AgentErrorCode.InvalidRunInput), AgentCommandExitCodes.Rejected);
        Assert.Equal(before.GetChargedCost(), run.State.GetChargedCost());
        Assert.Equal(before.CurrentRevisionId, run.State.CurrentRevisionId);

        run.EnvironmentOverrides["DECKFLOW_AGENT_RUN_ID"] = run.RunId.ToUpperInvariant();
        AssertOk(await run.InvokeAsync("", "status", run.RunId), "status");
    }

    private sealed class Fixture : IDisposable
    {
        private readonly FixtureFacts _facts;
        private readonly DeckToolFakes? _deckTools;
        private readonly ConcurrentQueue<Uri>? _requests;
        private readonly AgentGoalEvidenceProducerFixture? _goalEvidenceProducer;
        private readonly HttpStatusCode _spellbookStatusCode;
        private readonly Uri? _categoryRedirect;
        private readonly Func<HttpMessageHandler>? _candidateTransport;
        private readonly int _candidateRequestCap;
        private readonly bool _ownsRoot;
        private readonly ICanonicalCardNameResolver? _spellbookNames;

        internal Fixture(int proposals = 10, bool complete = false, IReadOnlyList<AgentGoal>? goals = null,
            bool hasCommanderFacts = true, DeckToolFakes? deckTools = null,
            AgentProvider knowledgeSource = AgentProvider.Local, ConcurrentQueue<Uri>? requests = null,
            IReadOnlyDictionary<Guid, AgentCommandRunSpec.CardIdentity>? fullDeck = null,
            IReadOnlyList<AgentProviderPermission>? providers = null,
            AgentGoalEvidenceProducerFixture? goalEvidenceProducer = null, bool resolveReplacement = false,
            int observations = 10, int acceptedRevisions = 6, HttpStatusCode spellbookStatusCode = HttpStatusCode.OK,
            Func<AgentCommandRunSpec, AgentCommandRunSpec>? configureSpec = null,
            Func<HttpMessageHandler>? candidateTransport = null, int candidateRequestCap = AgentCostTable.MaxNestedRequests,
            string commanderTypeLine = "Legendary Creature — Human", bool verifyCommanderIdentity = true,
            Uri? categoryRedirect = null, Fixture? reopen = null, ICanonicalCardNameResolver? spellbookNames = null,
            bool includeCardTypes = false)
        {
            Root = reopen?.Root ?? Directory.CreateTempSubdirectory("deckflow-agent-command-").FullName;
            _ownsRoot = reopen is null;
            _spellbookNames = spellbookNames;
            if (reopen is not null)
            {
                RunId = reopen.RunId;
                InitialId = reopen.InitialId;
                Clock.Now = reopen.Clock.Now;
            }

            _facts = new FixtureFacts(hasCommanderFacts, fullDeck?.ToDictionary(card => card.Key, card => card.Value.Name),
                resolveReplacement, commanderTypeLine, verifyCommanderIdentity, includeCardTypes);
            _deckTools = deckTools;
            _spellbookStatusCode = spellbookStatusCode;
            _categoryRedirect = categoryRedirect;
            _requests = requests;
            Spec = new AgentCommandRunSpec
            {
                SchemaVersion = 1,
                Mode = complete ? AgentMode.Tune : AgentMode.Trim,
                PoolMode = complete ? AgentPoolMode.AllLegal : AgentPoolMode.OriginalOnly,
                ApproveAllLegal = complete,
                Commanders =
                [
                    new AgentCommanderSlot
                    {
                        CardId = AgentCommandTests.Commander,
                        Slot = 1
                    }
                ],
                InitialDeck = fullDeck is null
                    ? [Card(AgentCommandTests.Commander, zone: AgentZone.CommandZone), Card(Land, complete ? 98 : 99), Card(Cut)]
                    : fullDeck.Keys.Where(id => !complete || id != FullDeckReplacement)
                        .Select(id => Card(id, zone: id == AgentCommandTests.Commander ? AgentZone.CommandZone : AgentZone.MainDeck)).ToArray(),
                KnowledgeSource = knowledgeSource,
                Providers = providers ?? (deckTools is null && requests is null ? [] :
                [
                    new AgentProviderPermission
                    {
                        Provider = AgentProvider.Scryfall,
                        AllowedData = [AgentProviderData.CardName]
                    },
                    new AgentProviderPermission
                    {
                        Provider = AgentProvider.Spellbook,
                        AllowedData = [AgentProviderData.CardName]
                    },
                    ..(knowledgeSource == AgentProvider.ProductionCategories ? new[]
                    {
                        new AgentProviderPermission
                        {
                            Provider = AgentProvider.ProductionCategories,
                            AllowedData = [AgentProviderData.CommanderName, AgentProviderData.CardName]
                        }
                    } : Array.Empty<AgentProviderPermission>())
                ]),
                Goals = goals ?? [],
                CanonicalCards = fullDeck ?? new Dictionary<Guid, AgentCommandRunSpec.CardIdentity>
                {
                    [AgentCommandTests.Commander] = new()
                    {
                        Name = "Fixture Commander"
                    },
                    [Land] = new()
                    {
                        Name = "Island"
                    },
                    [Cut] = new()
                    {
                        Name = "Fixture Cut"
                    }
                }
            };
            Spec = configureSpec?.Invoke(Spec) ?? Spec;
            _candidateTransport = candidateTransport;
            _candidateRequestCap = candidateRequestCap;
            SpecPath = reopen?.SpecPath ?? WriteFile("spec.json", JsonSerializer.Serialize(Spec, AgentCommandJson.Output));
            BudgetPath = reopen?.BudgetPath ?? WriteFile("budget.json",
                $$"""{"observations":{{observations}},"proposals":{{proposals}},"acceptedRevisions":{{acceptedRevisions}},"durationMinutes":20}""" + "\n");
            _goalEvidenceProducer = goalEvidenceProducer;
            if (_goalEvidenceProducer is not null)
                _goalEvidenceProducer.Clock = Clock;
        }

        internal string Root { get; }
        internal FixedClock Clock { get; } = new();
        internal AgentCommandRunSpec Spec { get; }
        internal string SpecPath { get; }
        internal string BudgetPath { get; }
        internal string RunId { get; private set; } = "";
        internal Guid InitialId { get; private set; }
        internal int ProviderCalls { get; private set; }
        internal Func<string?>? ReadCommanderRulesetId { get; set; }
        internal string? SwapSimulatorVersion { get; set; }
        internal bool UseSmallSwapRunner { get; init; }
        internal Action<AgentObservationRequestBudget>? AfterObservationTool { get; set; }
        internal bool ReturnObservationInputError { get; set; }
        internal Action<AgentRunStore>? ConfigureObservationStore { get; set; }
        internal AgentRunStore Store => new(Root, new Probe(), Clock);
        internal AgentRunState State => Require(Store.Open(RunId));
        internal Dictionary<string, string> EnvironmentOverrides { get; } = new();

        internal void SpendObservation()
        {
            var store = Store;
            var reservation = Require(store.Reserve(RunId, AgentOperation.Observe));
            Require(store.Complete(RunId, reservation.ReservationId, AgentReservationStatus.Failed));
        }

        internal AgentRevisionWorkflow Workflow
        {
            get
            {
                var catalog = AgentCommandSession.ReadCatalog(Store, State);
                return new AgentRevisionWorkflow(Store, new AgentDeckValidator(catalog, catalog), catalog.Names);
            }
        }

        internal async Task InitAsync()
        {
            var json = AssertOk(await InvokeAsync("", "init", SpecPath, BudgetPath), "init");
            RunId = Text(json, "runId");
            InitialId = json.GetProperty("revisionId").GetGuid();
            Assert.Equal(State.RunSpec.InitialDeckHash, Require(Store.ReadRevision(RunId, InitialId)).DeckHash);
        }

        internal async Task InitLegacyRunWithGoalsAsync(IReadOnlyList<AgentGoal> goals)
        {
            await InitAsync();
            var store = Store;
            var state = State;
            var revision = Require(store.ReadRevision(RunId, InitialId));
            var blobs = state.BlobHashes.Except(state.RevisionHashes.Values, StringComparer.Ordinal)
                .Select(hash =>
                {
                    var blob = store.ReadBlob(RunId, hash);
                    Assert.Null(blob.Error);
                    return blob.Value;
                }).ToArray();
            var runId = Guid.NewGuid();
            var spec = state.RunSpec with
            {
                RunId = runId,
                Authorization = state.RunSpec.Authorization with { RunFamilyId = runId },
                Goals = goals
            };

            // Seed a legacy run with goals that current initialization rejects.
            Require(store.Create(spec, revision, blobs));
            RunId = runId.ToString("D");
        }

        internal async Task<string> PreviewCutAsync() =>
            Text(AssertOk(await InvokeAsync(Change(InitialId, removes: [Card(Cut)]), "preview", RunId), "preview"), "previewId");

        internal Task<CommandResult> InvokeAsync(string input, params string[] args) =>
            InvokeWithGoalEvidenceFactoryAsync(input, _ => _goalEvidenceProducer, args);

        internal async Task<CommandResult> InvokeWithGoalEvidenceFactoryAsync(
            string input, Func<AgentRunDeckRulings, IAgentGoalEvidenceProducer?>? goalEvidenceProducerFactory, params string[] args)
        {
            using var stdin = new StringReader(input);
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            var root = new RootCommand
            {
                AgentCommands.Build(name => name == "MTG_DATA_DIR" ? Root : EnvironmentOverrides.GetValueOrDefault(name), stdout, stderr, stdin,
                    Clock, new Probe(), Observe, BuildCardResolutionServices, goalEvidenceProducerFactory)
            };
            var code = await AgentToolCommandLine.InvokeAsync(root, ["agent", .. args]);
            Assert.Equal("", stderr.ToString());
            var output = Assert.Single(stdout.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
            using var json = JsonDocument.Parse(output);
            return new CommandResult(code, json.RootElement.Clone());
        }

        internal async Task<object?> ObserveDeckToolAsync(string tool)
        {
            var session = CreateCommandSession(name => name == "MTG_DATA_DIR" ? Root : null);
            var state = State;
            return await session.ObserveAsync(new AgentCommands.Request
            {
                RunId = RunId,
                State = state
            }, tool, state.CurrentRevisionId, null, CancellationToken.None,
                tool is "compare" or "diff" ? InitialId.ToString("D") : null);
        }

        internal AgentCommands CreateCommandGroup(Func<string, string?> environment, TextWriter stdout, TextWriter stderr) =>
            AgentCommands.Build(environment, stdout, stderr, TextReader.Null, Clock, new Probe(), Observe,
                BuildCardResolutionServices);

        internal AgentCommandSession CreateCommandSession(Func<string, string?> environment) =>
            new(environment, TextReader.Null, Clock, new Probe(), Observe, BuildCardResolutionServices);

        internal string Authorization(Guid run, Guid target) =>
            WriteFile("rollback.json", JsonSerializer.Serialize(new
            {
                RunId = run,
                TargetRevisionId = target
            }, AgentCommandJson.Output));

        internal string WriteFile(string name, string content)
        {
            var path = Path.Combine(Root, name);
            File.WriteAllText(path, content);
            return path;
        }

        internal AgentRevisionEvidence Evidence(Guid revision, decimal value) => new()
        {
            Goals = new Dictionary<int, AgentEvidence<AgentGoalObservation>>
            {
                [0] = new()
                {
                    EvidenceId = revision,
                    Tool = "fixture",
                    Provider = AgentProvider.Local,
                    DeckRevisionId = revision,
                    ParameterHash = "fixture-parameters",
                    ObservedAt = Clock.Now,
                    Fingerprint = new AgentSourceFingerprint
                    {
                        Source = "fixture",
                        LocalContentHash = "snapshot"
                    },
                    Status = AgentEvidenceStatus.Available,
                    Freshness = AgentEvidenceFreshness.Fresh,
                    Completeness = AgentEvidenceCompleteness.Complete,
                    Result = new AgentGoalObservation
                    {
                        Value = value
                    }
                }
            }
        };

        public void Dispose()
        {
            if (_ownsRoot)
            {
                Directory.Delete(Root, recursive: true);
            }
        }

        internal AgentObservationSession Observe(AgentRunStore store, string runId, string root)
        {
            ConfigureObservationStore?.Invoke(store);
            if (_candidateTransport is not null && _requests is null)
            {
                return new AgentObservationSession(store, runId, root, root, Clock,
                    name => name switch
                    {
                        CategoryKnowledgeApiClientOptions.UrlEnvVar => $"https://{CandidateCategoryHost}/",
                        CategoryKnowledgeApiClientOptions.KeyEnvVar when Spec.KnowledgeSource == AgentProvider.ProductionCategories => "fixture-key",
                        _ => null,
                    }, transportHandlerFactory: _candidateTransport, sealedFeatureFlags: State.RunSpec.ToolSettings.FeatureFlags,
                    maxNestedRequests: _candidateRequestCap);
            }

            if (_requests is { } requests)
            {
                var observation = new AgentObservationSession(store, runId, root, root, Clock, GetEnvironment,
                    execute: async (invocation, invoke, budget, token) =>
                    {
                        var runner = new AgentToolRunner(
                            options => AgentToolHost.Build(options, budget, State.RunSpec.ToolSettings.FeatureFlags,
                                needsLocalKnowledge: invocation.Tool is not ("spellbook" or "candidates" or "goldfish")
                                    && (!AgentObservationSession.IsDeckTool(invocation.Tool)
                                        || invocation.Tool is "cutlab" or "manabase" or "category-suggest"),
                                configureServices: services =>
                                {
                                    invocation.ConfigureServices?.Invoke(services);
                                    if (_spellbookNames is not null)
                                    {
                                        services.AddSingleton(_spellbookNames);
                                    }

                                    if (UseSmallSwapRunner)
                                    {
                                        services.AddScoped<ISwapTestRunner, SmallSwapTestRunner>();
                                    }

                                    services.UseIsolatedSpellbookPipeline();
                                }, proofTargets: invocation.SpellbookProofTargets),
                            (_, _) => Task.CompletedTask, GetEnvironment, TextWriter.Null, TextWriter.Null);
                        var result = await runner.RunStructuredAsync(invocation, ReturnObservationInputError
                            ? (_, _) => throw new AgentToolInputException("Fixture input detail.")
                            : invoke, token);
                        AfterObservationTool?.Invoke(budget);

                        return result;
                    },
                    transportHandlerFactory: _candidateTransport ?? (() => new DeckToolTransport(requests,
                        Spec.CanonicalCards, spellbookStatusCode: _spellbookStatusCode, categoryRedirect: _categoryRedirect)),
                    sealedFeatureFlags: State.RunSpec.ToolSettings.FeatureFlags,
                    maxNestedRequests: _candidateRequestCap);

                static string? GetEnvironment(string name) => name switch
                {
                    CategoryKnowledgeApiClientOptions.UrlEnvVar => $"https://{DeckToolTransport.CategoryHost}",
                    CategoryKnowledgeApiClientOptions.KeyEnvVar => "fixture-key",
                    _ => null,
                };

                if (SwapSimulatorVersion is { } version)
                    observation.SwapTestSimulatorVersion = version;

                return observation;
            }

            return new AgentObservationSession(store, runId, root, null, Clock, _ => null,
                (invocation, invoke, _, token) =>
                {
                    ProviderCalls++;
                    if (_deckTools is not null)
                    {
                        return _deckTools.ExecuteAsync(invocation, invoke, token);
                    }

                    return Task.FromResult(new AgentToolEnvelope
                    {
                        Ok = true,
                        Tool = "commander-categories",
                        KnowledgeSource = "local",
                        Data = new CommanderCategoriesData("Fixture Commander", [], [], 0,
                            new CardDeckTotalsData(0, new Dictionary<string, int>()))
                    });
                }, readCommanderRulesetId: ReadCommanderRulesetId);
        }

        private ServiceProvider BuildCardResolutionServices() => new ServiceCollection()
            .AddSingleton<IAgentCommanderFacts>(_facts)
            .AddSingleton<IAgentCardFacts>(_facts)
            .BuildServiceProvider();
    }

    private sealed class DeckToolTransport(ConcurrentQueue<Uri> requests,
        IReadOnlyDictionary<Guid, AgentCommandRunSpec.CardIdentity> cards, Task? rulesLandingPage = null,
        HttpStatusCode spellbookStatusCode = HttpStatusCode.OK, Uri? categoryRedirect = null,
        Func<HttpResponseMessage>? spellbookResponse = null,
        IReadOnlySet<string>? collectionMisses = null, IReadOnlySet<string>? banned = null,
        Action<Uri>? beforeResponse = null, int comboPages = 1, bool includeSwapCombo = false,
        IReadOnlySet<string>? missingCommanderLegality = null) : HttpMessageHandler
    {
        internal const string CategoryHost = "observe-categories.example";
        private const string RulesText = """
            702. Keyword Abilities

            702.9. Flying
            702.9a Flying is an evasion ability.

            702.20. Vigilance
            702.20a Vigilance is a static ability.

            702.8. Flash
            702.8a Flash is a static ability.
            """;

        internal static AgentProvider? Provider(string host) => host switch
        {
            CategoryHost => AgentProvider.ProductionCategories,
            "api.scryfall.com" => AgentProvider.Scryfall,
            "backend.commanderspellbook.com" => AgentProvider.Spellbook,
            _ => null,
        };

        internal static bool IsFixtureHost(string host) => Provider(host) is not null
            || host is "mtgcommander.net" or "magic.wizards.com" or "media.wizards.com";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            requests.Enqueue(uri);
            beforeResponse?.Invoke(uri);
            if (uri.Host == CategoryHost && categoryRedirect is not null)
            {
                return new HttpResponseMessage(HttpStatusCode.Found) { Headers = { Location = categoryRedirect } };
            }

            switch (uri.Host, uri.AbsolutePath.Split('/').Last(segment => segment.Length > 0))
            {
                case (CategoryHost, "card-categories"):
                    return Json("[]");
                case (CategoryHost, "card-category-deck-counts" or "categories-for-names"):
                    return Json("{}");
                case (CategoryHost, "card-deck-totals"):
                    return Json("""{"totalDeckCount":0,"boardDeckCounts":{}}""");
                case ("mtgcommander.net", "banned-list"):
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("<details><summary>Black Lotus</summary></details>")
                    };
                case ("backend.commanderspellbook.com", "find-my-combos"):
                    if (comboPages > 1)
                    {
                        string offsetValue = uri.Query.TrimStart('?').Split('&')
                            .FirstOrDefault(part => part.StartsWith("offset=", StringComparison.Ordinal))?[7..] ?? "0";
                        int page = int.Parse(offsetValue, System.Globalization.CultureInfo.InvariantCulture);
                        return Json(JsonSerializer.Serialize(new
                        {
                            results = new { included = Array.Empty<object>(), almostIncluded = Array.Empty<object>() },
                            next = page + 1 < comboPages ? $"?limit=1&offset={page + 1}" : null,
                        }));
                    }

                    if (includeSwapCombo)
                        return Json("""{"results":{"included":[{"id":17,"uses":[{"card":{"name":"Moonlit Lookout"}},{"card":{"name":"Moonlit Navigator"}}],"produces":[{"feature":{"name":"Infinite damage"}}]}],"almostIncluded":[]}}""");

                    return spellbookResponse?.Invoke() ?? (spellbookStatusCode == HttpStatusCode.OK
                        ? Json("""{"results":{"included":[],"almostIncluded":[]}}""")
                        : new HttpResponseMessage(spellbookStatusCode));
                case ("magic.wizards.com", "rules"):
                    if (rulesLandingPage is not null)
                    {
                        await rulesLandingPage.WaitAsync(cancellationToken);
                    }

                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("""<a href="https://media.wizards.com/2026/downloads/MagicCompRules%2020260227.txt">Rules</a>""")
                    };
                case ("media.wizards.com", "MagicCompRules%2020260227.txt"):
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(RulesText)
                    };
                case ("api.scryfall.com", "collection"):
                    using (var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken)))
                    {
                        var identifiers = body.RootElement.GetProperty("identifiers").EnumerateArray()
                            .Select(identifier => identifier.GetProperty("name").GetString()!).ToArray();
                        var missing = identifiers.Where(name => collectionMisses?.Contains(name) == true).ToArray();
                        var data = identifiers.Where(name => collectionMisses?.Contains(name) != true).Select(CardData).ToArray();
                        return Json(JsonSerializer.Serialize(new
                        {
                            @object = "list",
                            data,
                            not_found = missing.Select(name => new { name }).ToArray()
                        }));
                    }
                case ("api.scryfall.com", "search"):
                    string query = WebUtility.UrlDecode(uri.Query.TrimStart('?').Split('&').First(part =>
                        part.StartsWith("q=", StringComparison.Ordinal))[2..]);
                    string name = query[2..^1];
                    return cards.Values.Any(card => string.Equals(card.Name, name, StringComparison.OrdinalIgnoreCase))
                        ? Json(JsonSerializer.Serialize(new { @object = "list", data = new[] { CardData(name) } }))
                        : new HttpResponseMessage(HttpStatusCode.NotFound);
                case ("api.scryfall.com", "named"):
                    var value = uri.Query.TrimStart('?').Split('&').First(part => part.StartsWith("exact=", StringComparison.Ordinal));
                    return Json(JsonSerializer.Serialize(CardData(WebUtility.UrlDecode(value[6..]))));
                default:
                    throw new InvalidOperationException($"Unexpected fixture request: {request.Method} {uri}");
            }
        }

        private object CardData(string name)
        {
            var card = cards.Single(pair => string.Equals(pair.Value.Name, name, StringComparison.OrdinalIgnoreCase));
            string? landType = DeckToolLandType(card.Key, card.Value.Name);
            bool isLand = landType is not null;
            var keyword = card.Value.Name.Split(' ').Last() switch
            {
                "Drake" => "Flying",
                "Sentinel" => "Vigilance",
                "Skirmisher" => "Flash",
                _ => null,
            };
            return new
            {
                @object = "card",
                id = card.Key,
                oracle_id = card.Key,
                name = card.Value.Name,
                mana_cost = isLand ? "" : "{2}{U}",
                cmc = isLand ? 0 : 3,
                type_line = landType
                    ?? (card.Key == AgentCommandTests.Commander ? "Legendary Creature — Human Wizard" : "Creature — Human Wizard"),
                oracle_text = name switch
                {
                    "Forest" => "{T}: Add {G}.",
                    "Moonlit Lookout" when includeSwapCombo => "Flying, annihilator 2",
                    "Moonlit Navigator" when includeSwapCombo => "Flying\nChoose a color.",
                    _ => isLand ? "{T}: Add {U}." : keyword ?? "",
                },
                color_identity = new[] { name == "Forest" ? "G" : "U" },
                produced_mana = isLand ? new[] { "U" } : Array.Empty<string>(),
                keywords = keyword is null ? Array.Empty<string>() : new[] { keyword },
                power = isLand ? null : "2",
                toughness = isLand ? null : "2",
                layout = "normal",
                legalities = missingCommanderLegality?.Contains(name) == true
                    ? new Dictionary<string, string>()
                    : new Dictionary<string, string> { ["commander"] = banned?.Contains(name) == true ? "banned" : "legal" }
            };
        }

        private static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK)
        {
            Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json")
        };
    }

    private sealed class NoNetworkHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Sealed host wiring must resolve without HTTP requests.");
    }

    private sealed class DeckToolFakes(BracketToolFake? bracket = null, DiscoverData? discovery = null) : ICutLabAnalysisService, IManabaseRunService, IDeckAnalysisPacketService,
        IDeckComparisonService, IDeckSyncService, ICategorySuggestionService
    {
        internal const string Sentinel = "forbidden-provider-text-93043";

        internal int CutLabCalls { get; private set; }
        internal int LoadedDeckCalls { get; private set; }
        internal IManabaseRunRequest? LoadedDeckRequest { get; private set; }
        internal DeckSourceLoadResult? LoadedDeck { get; private set; }
        internal IReadOnlyList<DeckEntry> CutLabEntries { get; private set; } = [];
        internal CutLabAnalysisOptions? CutLabOptions { get; private set; }
        internal CutLabAnalysisFacts? CutLabFacts { get; init; }
        internal DeckAnalysisRequest? AnalysisRequest { get; private set; }
        private static readonly DeckScoreRationale AnalysisRationale = new(Sentinel);
        internal DeckMultiAxisScore? AnalysisScore { get; init; } = new(
            4, 3, 2, 1, AnalysisRationale, AnalysisRationale, AnalysisRationale, AnalysisRationale, 3, Sentinel, true);
        internal AnalysisScoreInputCoverage? AnalysisScoreCoverage { get; init; } =
            new(AnalysisComboDataCoverage.Complete, 2, 2);
        internal DeckComparisonRequest? ComparisonRequest { get; private set; }

        private static DeckEntry Island => new()
        {
            Name = "Island",
            NormalizedName = "island",
            Quantity = 1,
            Board = "mainboard"
        };

        internal static IReadOnlyList<string> DroppedFields(string tool) => tool switch
        {
            "cutlab" => ["CutLabData", "DeckName", "SerializedStateJson", "ErrorMessage", "CardTextByCardName", "Warnings"],
            "manabase" => ["ImportWarning", "InputSummary", "PromptSwapPrompt", "NotAppliedOverrides"],
            "bracket" => ["PromptArtifact", "ImportWarning", "Tiers"],
            "analysis" => ["DecklistText", "ReferenceText", "InputSummary", "ImportWarning", "AnalysisPromptText",
                "SuggestedChatTitle", "DeckProfileSchemaJson", "SetUpgradePromptText", "RequestContextText", "TimingSummary",
                "SetUpgradeCardText"],
            "compare" => ["DeckAListText", "DeckBListText", "DeckAComboText", "DeckBComboText", "ComparisonContextText",
                "FollowUpPromptText", "InputSummary", "ComparisonPromptText", "ComparisonSchemaJson", "TimingSummary",
                "RequestContextText"],
            "diff" => ["DeltaText", "FullImportText", "ReportText", "InstructionsText", "CategoryLabels"],
            "category-suggest" => ["MergedCategoriesText", "NoSuggestionsMessage"],
            _ => throw new ArgumentOutOfRangeException(nameof(tool))
        };

        internal async Task<AgentToolEnvelope> ExecuteAsync(AgentToolInvocation invocation,
            Func<IServiceProvider, CancellationToken, Task<AgentToolOutcome>> invoke, CancellationToken cancellationToken)
        {
            if (invocation.Tool == "discover" && discovery is not null)
            {
                Assert.Equal(AgentKnowledgeSource.Local, invocation.KnowledgeSource);
                return new AgentToolEnvelope
                {
                    Ok = true,
                    Tool = invocation.Tool,
                    KnowledgeSource = "local",
                    Data = discovery
                };
            }

            var services = new ServiceCollection();
            invocation.ConfigureServices?.Invoke(services);
            services.AddSingleton<ICutLabAnalysisService>(this);
            services.AddSingleton<IManabaseRunService>(this);
            if (bracket is not null)
            {
                services.AddSingleton<IBracketClassificationService>(bracket);
            }

            services.AddSingleton<IDeckAnalysisPacketService>(this);
            services.AddSingleton<IDeckComparisonService>(this);
            services.AddSingleton<IDeckSyncService>(this);
            services.AddSingleton<ICategorySuggestionService>(this);
            using var provider = services.BuildServiceProvider();
            var outcome = await invoke(provider, cancellationToken);

            // Legacy presentation fields such as DeltaText do not exist on the underlying service result.
            // Model their presence at the tool boundary as packet metadata, in addition to poisoning raw fields.
            var legacyOutput = DroppedFields(invocation.Tool).ToDictionary(field => field, _ => Sentinel);
            return new AgentToolEnvelope
            {
                Ok = outcome.ErrorMessage is null,
                Tool = invocation.Tool,
                KnowledgeSource = "local",
                Data = outcome.Data,
                Packet = JsonSerializer.Serialize(legacyOutput),
                Warnings = [Sentinel]
            };
        }

        public Task<CutLabAnalysisResult> AnalyzeAsync(IReadOnlyList<DeckEntry> entries, CutLabAnalysisOptions options,
            CancellationToken cancellationToken = default)
        {
            CutLabCalls++;
            CutLabEntries = entries.ToArray();
            CutLabOptions = options;
            return Task.FromResult(new CutLabAnalysisResult
            {
                Facts = CutLabFacts ?? new CutLabAnalysisFacts
                {
                    HasResult = true,
                    ComboDataAvailable = true,
                    CardCount = 101,
                    Warnings = [Sentinel]
                }
            });
        }

        public bool IsFocusedTierEnabled() => false;

        public bool IsBaselineFlagEnabled() => false;

        public void NormalizeKnobs(IManabaseRunRequest request, bool focusedTierEnabled) =>
            throw new NotSupportedException();

        public bool IsValidBracket(int bracket) => bracket is >= 2 and <= 5;

        // Why: agent Manabase observations carry stored entries, so the source path must never run.
        public Task<ManabaseRunResult> RunAsync(IManabaseRunRequest request, ManabaseStageTracker? stageTracker,
            CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Manabase observation must use RunLoadedDeckAsync.");

        public Task<ManabaseRunResult> RunLoadedDeckAsync(IManabaseRunRequest request, DeckSourceLoadResult loadedDeck,
            ManabaseStageTracker? stageTracker, CancellationToken cancellationToken = default)
        {
            Assert.True(Guid.TryParse(request.DeckSource, out _));
            LoadedDeckCalls++;
            LoadedDeckRequest = request;
            LoadedDeck = loadedDeck;
            var analysis = new ManabaseAnalysisResult(null, Sentinel, [], Sentinel, Sentinel, [], null, null, false);
            return Task.FromResult(new ManabaseRunResult(analysis, [Sentinel], null, null, false, false, ManabaseMode.Casual));
        }

        public Task<DeckAnalysisPacketResult> BuildAsync(DeckAnalysisRequest request, CancellationToken cancellationToken = default)
        {
            AnalysisRequest = request;
            Assert.True(Guid.TryParse(request.DeckText, out _));
            Assert.NotNull(CommanderBracketCatalog.Find(request.TargetCommanderBracket));
            Assert.Contains("combo-in-deck", request.SelectedAnalysisQuestions);
            return Task.FromResult(new DeckAnalysisPacketResult(Sentinel, Sentinel, Sentinel, Sentinel, Sentinel, Sentinel,
                Sentinel, Sentinel, ImportWarning: Sentinel, ResolvedCommanderName: "Fixture Commander", DecklistText: Sentinel,
                SetUpgradeCardText: new Dictionary<string, string> { ["Island"] = Sentinel }, Score: AnalysisScore)
            {
                ScoreInputCoverage = AnalysisScoreCoverage,
            });
        }

        public Task<DeckComparisonResult> BuildAsync(DeckComparisonRequest request, CancellationToken cancellationToken = default)
        {
            ComparisonRequest = request;
            Assert.True(Guid.TryParse(request.DeckAText, out _));
            Assert.True(Guid.TryParse(request.DeckBText, out _));
            Assert.NotEqual(request.DeckAText, request.DeckBText);
            Assert.NotNull(CommanderBracketCatalog.Find(request.DeckABracket));
            Assert.NotNull(CommanderBracketCatalog.Find(request.DeckBBracket));
            return Task.FromResult(new DeckComparisonResult(Sentinel, Sentinel, Sentinel, Sentinel, Sentinel, Sentinel,
                Sentinel, Sentinel, Sentinel, null, Sentinel, "Fixture Commander", "Fixture Commander", Sentinel,
                new DeckComparisonStatTable(Sentinel, Sentinel, [new DeckComparisonStatRow("Lands", "35", "36", "+1")])));
        }

        public Task<string?> TryComputeCacheKeyAsync(DeckAnalysisRequest request, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<string?> TryComputeCacheKeyAsync(DeckComparisonRequest request, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<DeckSyncResult> CompareDecksAsync(DeckDiffRequest request, CancellationToken cancellationToken)
        {
            Assert.True(Guid.TryParse(request.MoxfieldText, out _));
            Assert.True(Guid.TryParse(request.ArchidektText, out _));
            Assert.NotEqual(request.MoxfieldText, request.ArchidektText);

            // The diff formatter would render this target category into its output text.
            var categorized = Island with { Category = "Ramp" };
            return Task.FromResult(new DeckSyncResult(new DeckDiff([categorized], [], [], []),
                new LoadedDecks([Island], [categorized])));
        }

        public Task<CategorySuggestionResult> SuggestAsync(CategorySuggestionRequest request, CancellationToken cancellationToken = default)
        {
            Assert.Equal("Fixture Commander", request.CardName);
            Assert.Equal(CategorySuggestionMode.CachedData, request.Mode);
            return Task.FromResult(new CategorySuggestionResult(request.CardName, [], ["Ramp"], [Sentinel],
                new Dictionary<string, int> { ["Ramp"] = 2 }, new CardDeckTotals(4, new Dictionary<string, int>()),
                [Sentinel], NothingFound: false));
        }
    }

    private static string? DeckToolLandType(Guid id, string name) => name switch
    {
        "Snow-Covered Island" => "Basic Snow Land — Island",
        "Forest" => "Basic Land — Forest",
        _ when id == Land => $"Basic Land — {name}",
        _ when name.EndsWith(" Harbor", StringComparison.Ordinal)
            || name.EndsWith(" Cove", StringComparison.Ordinal)
            || name.EndsWith(" Reef", StringComparison.Ordinal) => "Land",
        _ => null,
    };

    private sealed class FixtureFacts(bool hasCommanderFacts, IReadOnlyDictionary<Guid, string>? names,
        bool resolveReplacement, string commanderTypeLine, bool verifyCommanderIdentity, bool includeCardTypes)
        : IAgentCommanderFacts, IAgentCardFacts
    {
        private readonly IReadOnlyDictionary<Guid, string> _names = names ?? DefaultNames(resolveReplacement);

        private static IReadOnlyDictionary<Guid, string> DefaultNames(bool resolveReplacement)
        {
            var cards = new Dictionary<Guid, string>
            {
                [AgentCommandTests.Commander] = "Fixture Commander",
                [Land] = "Island",
                [Cut] = "Fixture Cut"
            };
            if (resolveReplacement)
            {
                cards.Add(FullDeckReplacement, "Fixture Replacement");
            }

            return cards;
        }

        /// <inheritdoc />
        public AgentCommanderFacts? GetFacts(Guid cardId) => cardId == AgentCommandTests.Commander && hasCommanderFacts
            ? new AgentCommanderFacts
            {
                TypeLine = commanderTypeLine,
                OracleText = commanderTypeLine == "Legendary Planeswalker — Human" ? "This card can be your commander." : "",
                Keywords = [],
                FaceTexts = []
            }
            : null;

        /// <inheritdoc />
        public Task<IReadOnlyList<AgentCardFacts>?> ResolveAsync(IReadOnlyList<Guid> ids, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<AgentCardFacts>?>(ids
                .Where(id => _names.ContainsKey(id) && (verifyCommanderIdentity || id != AgentCommandTests.Commander))
                .Select(id => new AgentCardFacts
                {
                    CardId = id,
                    Name = _names[id],
                    TypeLine = includeCardTypes ? DeckToolLandType(id, _names[id]) ?? "Creature"
                        : id == Land ? "Basic Land — Island" : null,
                    ColorIdentity = ["U"],
                    Legalities = new Dictionary<string, string> { ["commander"] = "legal" }
                }).ToArray());

        /// <inheritdoc />
        public Task<AgentCardRulings?> GetRulingsAsync(Guid canonicalId, CancellationToken cancellationToken) =>
            Task.FromResult<AgentCardRulings?>(null);
    }

    private sealed class Probe : IAgentRunRootProbe
    {
        public AgentRunRootVolume GetVolume(string fullPath) => AgentRunRootVolume.LocalFixedNtfs;
    }

    private sealed class FixedClock : TimeProvider
    {
        internal DateTimeOffset Now { get; set; } = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
