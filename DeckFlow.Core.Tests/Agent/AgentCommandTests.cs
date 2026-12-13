using System.CommandLine;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using DeckFlow.CLI.Agent;
using DeckFlow.CLI.AgentTools;
using DeckFlow.CLI.AgentTools.Dto;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Modular;
using DeckFlow.Web.Services.Modular;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DeckFlow.Core.Tests.Agent;

public sealed class AgentCommandTests
{
    private static readonly Guid Commander = Guid.Parse("00000000-0000-0000-0000-000000000001");
    private static readonly Guid Land = Guid.Parse("00000000-0000-0000-0000-000000000002");
    private static readonly Guid Cut = Guid.Parse("00000000-0000-0000-0000-000000000003");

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
        var result = await run.InvokeAsync("", "observe", run.RunId, run.InitialId.ToString("D"), "analysis");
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
            var result = await run.InvokeAsync(Change(current), command);
            AssertError(result, command[0], error, AgentCommandExitCodes.Exhausted);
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
    public async Task Finish_ValidButStrategicallyIncomplete_ReportsBoth()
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
        AssertOk(await run.InvokeAsync("", "apply", run.RunId, previewId), "apply");

        var data = AssertOk(await run.InvokeAsync("", "finish", run.RunId), "finish").GetProperty("data");
        Assert.True(data.GetProperty("ruleValid").GetBoolean());
        Assert.False(data.GetProperty("strategicallyComplete").GetBoolean());
        Assert.Equal(candidate, data.GetProperty("selectedRevisionId").GetGuid());
        var unmet = Assert.Single(data.GetProperty("unmetRequirements").EnumerateArray());
        Assert.Equal("Castability", Text(unmet, "kind"));
        Assert.False(unmet.GetProperty("meetsBounds").GetBoolean());
        Assert.False(string.IsNullOrWhiteSpace(Text(unmet, "reason")));
        Assert.Equal(0, run.ProviderCalls);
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
        var commander = spec["canonicalCards"]![Commander.ToString("D")]!.AsObject();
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
        using var run = new Fixture(complete: true);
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
    [InlineData("unreadable")]
    public async Task Command_RollbackWithoutUserAuthorization_ExemptionDenied(string kind)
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
            "malformed" => run.WriteFile("rollback.json", "{}"),
            "unreadable" => Path.Combine(run.Root, "missing-rollback.json"),
            _ => null
        };
        var args = new List<string> { "rollback", run.RunId, current, target };
        if (path is not null)
        {
            args.AddRange(["--authorization", path]);
        }

        var denied = await run.InvokeAsync("", args.ToArray());
        Assert.Equal(AgentCommandExitCodes.Rejected, denied.Code);
        Assert.False(denied.Json.GetProperty("ok").GetBoolean());
        Assert.Equal(before.CurrentRevisionId, run.State.CurrentRevisionId);
        Assert.Equal(before.GetChargedCost().Proposals + 1, run.State.GetChargedCost().Proposals);
        var charged = run.State.GetChargedCost();
        var valid = run.Authorization(before.RunId, run.InitialId);
        AssertOk(await run.InvokeAsync("", "rollback", run.RunId, current, target, "--authorization", valid), "rollback");
        Assert.Equal(charged, run.State.GetChargedCost());
        Assert.Equal(run.InitialId, run.State.CurrentRevisionId);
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

    private sealed class Fixture : IDisposable
    {
        private readonly FixtureFacts _facts;

        internal Fixture(int proposals = 10, bool complete = false, IReadOnlyList<AgentGoal>? goals = null,
            bool hasCommanderFacts = true)
        {
            _facts = new FixtureFacts(hasCommanderFacts);
            Spec = new AgentCommandRunSpec
            {
                SchemaVersion = 1,
                Mode = complete ? AgentMode.Tune : AgentMode.Trim,
                PoolMode = complete ? AgentPoolMode.AllLegal : AgentPoolMode.OriginalOnly,
                ApproveAllLegal = complete,
                InitialDeckHash = new string('a', 64),
                Commanders =
                [
                    new AgentCommanderSlot
                    {
                        CardId = Commander,
                        Slot = 1
                    }
                ],
                InitialDeck = [Card(Commander, zone: AgentZone.CommandZone), Card(Land, complete ? 98 : 99), Card(Cut)],
                KnowledgeSource = AgentProvider.Local,
                Goals = goals ?? [],
                CanonicalCards = new Dictionary<Guid, AgentCommandRunSpec.CardIdentity>
                {
                    [Commander] = new()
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
            SpecPath = WriteFile("spec.json", JsonSerializer.Serialize(Spec, AgentCommandJson.Output));
            BudgetPath = WriteFile("budget.json",
                $$"""{"observations":10,"proposals":{{proposals}},"acceptedRevisions":6,"durationMinutes":20}""" + "\n");
        }

        internal string Root { get; } = Directory.CreateTempSubdirectory("deckflow-agent-command-").FullName;
        internal FixedClock Clock { get; } = new();
        internal AgentCommandRunSpec Spec { get; }
        internal string SpecPath { get; }
        internal string BudgetPath { get; }
        internal string RunId { get; private set; } = "";
        internal Guid InitialId { get; private set; }
        internal int ProviderCalls { get; private set; }
        internal AgentRunStore Store => new(Root, new Probe(), Clock);
        internal AgentRunState State => Require(Store.Open(RunId));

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

        internal async Task<string> PreviewCutAsync() =>
            Text(AssertOk(await InvokeAsync(Change(InitialId, removes: [Card(Cut)]), "preview", RunId), "preview"), "previewId");

        internal async Task<CommandResult> InvokeAsync(string input, params string[] args)
        {
            using var stdin = new StringReader(input);
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            var root = new RootCommand
            {
                AgentCommands.Build(name => name == "MTG_DATA_DIR" ? Root : null, stdout, stderr, stdin,
                    Clock, new Probe(), Observe, BuildCardResolutionServices)
            };
            var code = await AgentToolCommandLine.InvokeAsync(root, ["agent", .. args]);
            Assert.Equal("", stderr.ToString());
            var output = Assert.Single(stdout.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
            using var json = JsonDocument.Parse(output);
            return new CommandResult(code, json.RootElement.Clone());
        }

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

        public void Dispose() => Directory.Delete(Root, recursive: true);

        private AgentObservationSession Observe(AgentRunStore store, string runId, string root) =>
            new(store, runId, root, null, Clock, _ => null,
                (_, _, _, _) =>
                {
                    ProviderCalls++;
                    return Task.FromResult(new AgentToolEnvelope
                    {
                        Ok = true,
                        Tool = "commander-categories",
                        KnowledgeSource = "local",
                        Data = new CommanderCategoriesData("Fixture Commander", [], [], 0,
                            new CardDeckTotalsData(0, new Dictionary<string, int>()))
                    });
                });

        private ServiceProvider BuildCardResolutionServices() => new ServiceCollection()
            .AddSingleton<IAgentCommanderFacts>(_facts)
            .AddSingleton<IAgentCardFacts>(_facts)
            .AddSingleton<IModularCardLegalityResolver>(_facts)
            .BuildServiceProvider();
    }

    private sealed class FixtureFacts(bool hasCommanderFacts)
        : IAgentCommanderFacts, IAgentCardFacts, IModularCardLegalityResolver, IModularCardLegalityCatalog
    {
        private static readonly IReadOnlyDictionary<Guid, string> Names = new Dictionary<Guid, string>
        {
            [Commander] = "Fixture Commander",
            [Land] = "Island",
            [Cut] = "Fixture Cut"
        };

        /// <inheritdoc />
        public AgentCommanderFacts? GetFacts(Guid cardId) => cardId == Commander && hasCommanderFacts
            ? new AgentCommanderFacts
            {
                TypeLine = "Legendary Creature — Human",
                OracleText = "",
                Keywords = [],
                FaceTexts = []
            }
            : null;

        /// <inheritdoc />
        public Task<IReadOnlyList<AgentCardFacts>?> ResolveAsync(IReadOnlyList<Guid> ids, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<AgentCardFacts>?>(ids.Where(Names.ContainsKey).Select(id => new AgentCardFacts
            {
                CardId = id,
                Name = Names[id]
            }).ToArray());

        /// <inheritdoc />
        public Task<AgentCardRulings?> GetRulingsAsync(Guid canonicalId, CancellationToken cancellationToken) =>
            Task.FromResult<AgentCardRulings?>(null);

        /// <inheritdoc />
        public Task<IModularCardLegalityCatalog> ResolveAsync(IReadOnlyList<string> names, CancellationToken cancellationToken) =>
            Task.FromResult<IModularCardLegalityCatalog>(this);

        /// <inheritdoc />
        public ModularCardLegalityFacts? GetFacts(string normalizedCardName)
        {
            if (!Names.Values.Any(name => AgentCommandCardCatalog.Normalize(name) == normalizedCardName))
            {
                return null;
            }

            return new ModularCardLegalityFacts
            {
                ColorIdentity = ["U"],
                IsBanned = false,
                IsSingletonExempt = normalizedCardName == AgentCommandCardCatalog.Normalize("Island")
            };
        }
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
