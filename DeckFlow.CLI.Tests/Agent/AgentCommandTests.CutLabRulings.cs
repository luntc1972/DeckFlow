using System.CommandLine;
using System.Text.Json;
using DeckFlow.CLI.Agent;
using DeckFlow.CLI.AgentTools;
using DeckFlow.CLI.AgentTools.Rulings;
using DeckFlow.Core.Agent;
using DeckFlow.Core.CutLab;
using DeckFlow.Core.Knowledge;

namespace DeckFlow.Core.Tests.Agent;

public sealed partial class AgentCommandTests
{
    private const string CutLabRulingsFolderVariable = "DECKFLOW_RULINGS_DIR";
    private const string CutLabRulingsCard = "Moonlit Harbor";
    private const string CutLabRulingsCommander = "Aven Sky Marshal";
    private const string CutLabRulingsNoFolder = "Saved card rulings were not used: no rulings folder is set.";

    [Fact]
    public async Task ObserveCutLab_UnnamedRun_UsesLegacyFingerprintAndNoRulings()
    {
        var tools = new DeckToolFakes();
        using var run = CutLabRulingsRun(tools, deckName: null);
        await run.InitAsync();

        var evidence = await ObserveCutLabRulingsAsync(run);
        var result = evidence.GetProperty("result");
        Assert.Null(Assert.IsType<CutLabAnalysisOptions>(tools.CutLabOptions).PriorState);
        Assert.Equal(JsonValueKind.Null, result.GetProperty("rulings").ValueKind);
        var settings = run.State.RunSpec.ToolSettings;
        var legacy = AgentLocalFingerprint.Hash(new
        {
            ProviderPolicyVersion = 2,
            FeatureFlags = settings.FeatureFlags.OrderBy(flag => flag.Key, StringComparer.Ordinal).ToArray(),
            CutLabCategoryMode = CategoryLookupOptions.CutLabMeaningful,
            CutLabStructuralMode = (int?)CutLabRoleAssigner.ResolveMode(null),
        });
        Assert.Equal(legacy, Text(evidence.GetProperty("fingerprint"), "localVersion"));
    }

    [Fact]
    public async Task ObserveCutLab_NamedRunWithoutSavedRulings_ReportsCompleteAndReusesEvidence()
    {
        var tools = new DeckToolFakes();
        using var run = CutLabRulingsRun(tools);
        await run.InitAsync();
        ConfigureCutLabRulingsFolder(run);

        var first = await ObserveCutLabRulingsAsync(run);
        Assert.Null(Assert.IsType<CutLabAnalysisOptions>(tools.CutLabOptions).PriorState);
        Assert.Equal("Available", Text(first, "status"));
        Assert.Equal("Complete", Text(first, "completeness"));
        AssertEmptyCutLabRulings(CutLabRulings(first), used: true, problem: null);
        AssertCutLabRulingsReuse(first, await ObserveCutLabRulingsAsync(run));
        Assert.Equal(1, run.ProviderCalls);
        Assert.Equal(1, tools.CutLabCalls);
    }

    [Fact]
    public async Task ObserveCutLab_SavedRulingTakesEffect_UsesSavedOverrideAndCatalogSpelling()
    {
        var tools = new DeckToolFakes { CutLabFacts = CutLabRulingsFacts() };
        using var run = CutLabRulingsRun(tools);
        await run.InitAsync();
        var folder = ConfigureCutLabRulingsFolder(run);
        const string savedName = "moonlit harbor";
        SaveCutLabRuling(run, folder, savedName, remove: [CutLabRoleKeys.Draw]);

        var report = CutLabRulings(await ObserveCutLabRulingsAsync(run));
        var prior = Assert.IsType<CutLabState>(tools.CutLabOptions?.PriorState);
        var roleOverride = Assert.Single(prior.RoleOverrides);
        Assert.Equal(savedName, roleOverride.Name);
        Assert.Equal(CutLabRoleKeys.Ramp, Assert.Single(roleOverride.Added));
        Assert.Equal(CutLabRoleKeys.Draw, Assert.Single(roleOverride.Removed));
        Assert.True(report.GetProperty("used").GetBoolean());
        Assert.Equal(1, report.GetProperty("savedCount").GetInt32());
        Assert.Equal(0, report.GetProperty("outsideCatalogCount").GetInt32());
        Assert.Empty(report.GetProperty("notApplied").EnumerateArray());
        var row = Assert.Single(report.GetProperty("applied").EnumerateArray());
        Assert.Equal(CutLabRulingsCard, Text(row, "cardName"));
        Assert.Equal(CutLabRoleKeys.Ramp, Assert.Single(CutLabRulingRoles(row, "add")));
        Assert.Equal(CutLabRoleKeys.Draw, Assert.Single(CutLabRulingRoles(row, "remove")));
        Assert.Equal(new[] { CutLabRoleKeys.Ramp, CutLabRoleKeys.Residual }, CutLabRulingRoles(row, "reportedRoles"));
    }

    [Fact]
    public async Task ObserveCutLab_SavedRulingRolesChange_RefreshesEvidence()
    {
        var tools = new DeckToolFakes { CutLabFacts = CutLabRulingsFacts() };
        using var run = CutLabRulingsRun(tools);
        await run.InitAsync();
        var folder = ConfigureCutLabRulingsFolder(run);
        SaveCutLabRuling(run, folder, CutLabRulingsCard);

        var first = CutLabRulings(await ObserveCutLabRulingsAsync(run));
        var original = Assert.Single(first.GetProperty("applied").EnumerateArray());
        Assert.Empty(CutLabRulingRoles(original, "remove"));

        SaveCutLabRuling(run, folder, CutLabRulingsCard, remove: [CutLabRoleKeys.Draw]);
        var second = CutLabRulings(await ObserveCutLabRulingsAsync(run));

        Assert.Equal(2, tools.CutLabCalls);
        var row = Assert.Single(second.GetProperty("applied").EnumerateArray());
        Assert.Equal(CutLabRulingsCard, Text(row, "cardName"));
        Assert.Equal(CutLabRoleKeys.Ramp, Assert.Single(CutLabRulingRoles(row, "add")));
        Assert.Equal(CutLabRoleKeys.Draw, Assert.Single(CutLabRulingRoles(row, "remove")));
    }

    [Fact]
    public async Task ObserveCutLab_RulingSavedThroughVerb_RefreshesThenReusesEvidence()
    {
        var tools = new DeckToolFakes { CutLabFacts = CutLabRulingsFacts() };
        using var run = CutLabRulingsRun(tools);
        await run.InitAsync();
        ConfigureCutLabRulingsFolder(run);
        run.EnvironmentOverrides["DECKFLOW_AGENT_RUN_ID"] = run.RunId;

        var first = await ObserveCutLabRulingsAsync(run);
        AssertEmptyCutLabRulings(CutLabRulings(first), used: true, problem: null);
        AssertOk(await run.InvokeAsync(RulingFixture.SaveInput(), "ruling", run.RunId), "ruling");
        var second = await ObserveCutLabRulingsAsync(run);
        Assert.Equal(JsonValueKind.Null, second.GetProperty("reusedEvidenceId").ValueKind);
        Assert.Equal(CutLabRulingsCard, Text(Assert.Single(CutLabRulings(second).GetProperty("applied").EnumerateArray()), "cardName"));
        AssertCutLabRulingsReuse(second, await ObserveCutLabRulingsAsync(run));
        Assert.Equal(2, run.ProviderCalls);
        Assert.Equal(2, tools.CutLabCalls);
    }

    [Fact]
    public async Task ObserveCutLab_OtherDeckAndReasonOnlySaves_ReuseEvidence()
    {
        var tools = new DeckToolFakes { CutLabFacts = CutLabRulingsFacts() };
        using var run = CutLabRulingsRun(tools);
        await run.InitAsync();
        var folder = ConfigureCutLabRulingsFolder(run);
        SaveCutLabRuling(run, folder, CutLabRulingsCard);

        var first = await ObserveCutLabRulingsAsync(run);
        SaveCutLabRuling(run, folder, CutLabRulingsCard, deckName: "another-fixture-deck");
        AssertCutLabRulingsReuse(first, await ObserveCutLabRulingsAsync(run));
        run.Clock.Now = run.Clock.Now.AddSeconds(10);
        SaveCutLabRuling(run, folder, CutLabRulingsCard, reason: "Updated review rationale.");
        AssertCutLabRulingsReuse(first, await ObserveCutLabRulingsAsync(run));
        Assert.Equal(1, run.ProviderCalls);
        Assert.Equal(1, tools.CutLabCalls);
    }

    [Fact]
    public async Task ObserveCutLab_RulingsNotApplied_ReportsEachReasonAndRoleDifferenceInSavedOrder()
    {
        const string notInPool = "Moonlit Cove";
        const string noRoles = "Moonlit Reef";
        var facts = CutLabRulingsFacts() with
        {
            State = new CutLabState
            {
                Commander = CutLabRulingsCommander,
                Pool =
                [
                    new CutLabPoolCard { Name = CutLabRulingsCommander, IsCommander = true },
                    new CutLabPoolCard { Name = noRoles },
                    new CutLabPoolCard { Name = CutLabRulingsCard },
                ],
            },
            RoleAssignmentsByCardName = new Dictionary<string, IReadOnlyList<string>>
            {
                [CutLabRulingsCard] = [CutLabRoleKeys.Draw, CutLabRoleKeys.Residual],
            },
        };
        using var run = CutLabRulingsRun(new DeckToolFakes { CutLabFacts = facts });
        await run.InitAsync();
        var folder = ConfigureCutLabRulingsFolder(run);
        SaveCutLabRuling(run, folder, CutLabRulingsCommander);
        SaveCutLabRuling(run, folder, notInPool);
        SaveCutLabRuling(run, folder, noRoles);
        SaveCutLabRuling(run, folder, CutLabRulingsCard, remove: [CutLabRoleKeys.Draw]);

        var report = CutLabRulings(await ObserveCutLabRulingsAsync(run));
        Assert.Equal(4, report.GetProperty("savedCount").GetInt32());
        Assert.Empty(report.GetProperty("applied").EnumerateArray());
        Assert.Equal(0, report.GetProperty("outsideCatalogCount").GetInt32());
        Assert.Collection(report.GetProperty("notApplied").EnumerateArray(),
            row => AssertCutLabRulingReason(row, CutLabRulingsCommander, "commander", "Cut Lab does not change commander roles."),
            row => AssertCutLabRulingReason(row, notInPool, "not-in-deck", "The card is missing from the analyzed pool."),
            row => AssertCutLabRulingReason(row, noRoles, "no-roles", "Cut Lab reported no roles for the card."),
            row =>
            {
                AssertCutLabRulingReason(row, CutLabRulingsCard, "changed-by-cut-lab",
                    "Cut Lab's reported roles do not reflect every requested change.");
                Assert.Equal(new[] { CutLabRoleKeys.Draw, CutLabRoleKeys.Residual }, CutLabRulingRoles(row, "reportedRoles"));
                Assert.Equal(CutLabRoleKeys.Ramp, Assert.Single(CutLabRulingRoles(row, "missingAdds")));
                Assert.Equal(CutLabRoleKeys.Draw, Assert.Single(CutLabRulingRoles(row, "remainingRemoves")));
            });
    }

    [Fact]
    public async Task ObserveCutLab_SavedCardOutsideCatalog_CountsItWithoutNamingIt()
    {
        const string outsideCard = "Outside Catalog Test Card";
        using var run = CutLabRulingsRun(new DeckToolFakes());
        await run.InitAsync();
        SaveCutLabRuling(run, ConfigureCutLabRulingsFolder(run), outsideCard);

        var reply = AssertOk(await run.InvokeAsync("", await DeckToolArgsAsync(run, "cutlab")), "observe");
        var report = CutLabRulings(reply.GetProperty("data"));
        Assert.Equal(1, report.GetProperty("savedCount").GetInt32());
        Assert.Equal(1, report.GetProperty("outsideCatalogCount").GetInt32());
        Assert.Empty(report.GetProperty("applied").EnumerateArray());
        Assert.Empty(report.GetProperty("notApplied").EnumerateArray());
        Assert.DoesNotContain(outsideCard, reply.GetRawText(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ObserveCutLab_MissingFolderThenConfigured_ReportsProblemThenRefreshesAndReuses()
    {
        var tools = new DeckToolFakes { CutLabFacts = CutLabRulingsFacts() };
        using var run = CutLabRulingsRun(tools);
        await run.InitAsync();

        await AssertUnavailableCutLabRulingsAsync(run, CutLabRulingsNoFolder);
        Assert.Equal(1, run.ProviderCalls);
        ConfigureCutLabRulingsFolder(run);
        var recovered = await ObserveCutLabRulingsAsync(run);
        Assert.Equal(JsonValueKind.Null, recovered.GetProperty("reusedEvidenceId").ValueKind);
        AssertEmptyCutLabRulings(CutLabRulings(recovered), used: true, problem: null);
        Assert.DoesNotContain(recovered.GetProperty("warnings").EnumerateArray(),
            warning => warning.GetString()!.Contains("rulings", StringComparison.OrdinalIgnoreCase));
        AssertCutLabRulingsReuse(recovered, await ObserveCutLabRulingsAsync(run));
        Assert.Equal(2, run.ProviderCalls);
        Assert.Equal(2, tools.CutLabCalls);
    }

    [Fact]
    public async Task ObserveCutLab_RulingsProblemChanges_RefreshesEvidence()
    {
        var tools = new DeckToolFakes { CutLabFacts = CutLabRulingsFacts() };
        using var run = CutLabRulingsRun(tools);
        await run.InitAsync();

        await AssertUnavailableCutLabRulingsAsync(run, CutLabRulingsNoFolder);

        run.EnvironmentOverrides[CutLabRulingsFolderVariable] = Path.Combine(run.Root, $"missing-{Guid.NewGuid():N}");
        await AssertUnavailableCutLabRulingsAsync(run, "Saved card rulings were not used: the rulings folder cannot be used.");

        Assert.Equal(2, tools.CutLabCalls);
    }

    [Fact]
    public async Task ObserveCutLab_RulingsFolderInGitCheckout_ReportsProblemWithoutChangingEvidence()
    {
        using var run = CutLabRulingsRun(new DeckToolFakes { CutLabFacts = CutLabRulingsFacts() });
        await run.InitAsync();
        var checkout = Directory.CreateDirectory(Path.Combine(run.Root, "checkout")).FullName;
        Directory.CreateDirectory(Path.Combine(checkout, ".git"));
        run.EnvironmentOverrides[CutLabRulingsFolderVariable] =
            Directory.CreateDirectory(Path.Combine(checkout, "rulings")).FullName;

        await AssertUnavailableCutLabRulingsAsync(run, "Saved card rulings were not used: the rulings folder cannot be used.");
    }

    [Fact]
    public async Task ObserveCutLab_InvalidRulingsFile_ReportsProblemWithoutExposingPathOrFileText()
    {
        const string fileText = "invalid-private-rulings-file-content";
        using var run = CutLabRulingsRun(new DeckToolFakes { CutLabFacts = CutLabRulingsFacts() });
        await run.InitAsync();
        var folder = ConfigureCutLabRulingsFolder(run);
        await File.WriteAllTextAsync(Path.Combine(folder, "cutlab-rulings.json"), fileText);

        var reply = await AssertUnavailableCutLabRulingsAsync(run,
            "Saved card rulings were not used: the rulings file could not be read.");
        Assert.DoesNotContain(Path.GetFileName(folder), reply.GetRawText(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(fileText, reply.GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ObserveCutLab_RulingsAndComboDataUnavailable_MatchesUnnamedEvidenceAndHealth()
    {
        var facts = CutLabRulingsFacts() with { ComboDataAvailable = false };
        using var unnamed = CutLabRulingsRun(new DeckToolFakes { CutLabFacts = facts }, deckName: null);
        using var named = CutLabRulingsRun(new DeckToolFakes { CutLabFacts = facts });
        await unnamed.InitAsync();
        await named.InitAsync();

        var baseline = await ObserveCutLabRulingsAsync(unnamed);
        var evidence = await ObserveCutLabRulingsAsync(named);
        Assert.Equal("Partial", Text(evidence, "status"));
        Assert.Equal("Commander Spellbook combo data was unavailable.", Text(evidence, "diagnostic"));
        AssertCutLabRulingsEvidenceMatches(baseline, evidence);
        var baselineHealth = Assert.Single(unnamed.State.ObservationHealth, item => item.Tool == "cutlab");
        var namedHealth = Assert.Single(named.State.ObservationHealth, item => item.Tool == "cutlab");
        Assert.Equal(JsonSerializer.Serialize(baselineHealth), JsonSerializer.Serialize(namedHealth));
        AssertEmptyCutLabRulings(CutLabRulings(evidence), used: false, CutLabRulingsNoFolder);
    }

    [Fact]
    public async Task ObserveCutLab_NamedDeckWithRulings_ResultOmitsPrivateRulingMetadata()
    {
        const string anotherDeck = "private-other-fixture-deck";
        using var run = CutLabRulingsRun(new DeckToolFakes { CutLabFacts = CutLabRulingsFacts() });
        await run.InitAsync();
        var folder = ConfigureCutLabRulingsFolder(run);
        SaveCutLabRuling(run, folder, CutLabRulingsCard);
        SaveCutLabRuling(run, folder, CutLabRulingsCard, deckName: anotherDeck);

        var evidence = await ObserveCutLabRulingsAsync(run);
        Assert.Single(CutLabRulings(evidence).GetProperty("applied").EnumerateArray());
        var result = evidence.GetProperty("result").GetRawText();
        foreach (var forbidden in new[]
        {
            "\"deckName\"", "\"warnings\"", "\"errorMessage\"", "\"rulingsFolder\"", "\"nameChecked\"",
            Path.GetFileName(folder), RulingFixture.DeckName, anotherDeck, RulingFixture.Reason,
        })
        {
            Assert.DoesNotContain(forbidden, result, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task ObserveCutLab_PoolSizeRefused_DoesNotReadRulingsOrCharge()
    {
        var tools = new DeckToolFakes();
        using var run = new Fixture(complete: true, deckTools: tools,
            configureSpec: spec => spec with { DeckName = RulingFixture.DeckName });
        await run.InitAsync();
        var environmentReads = new List<string>();
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var root = new RootCommand { run.CreateCommandGroup(ReadEnvironment, stdout, stderr) };

        var code = await AgentToolCommandLine.InvokeAsync(root, ["agent", .. await DeckToolArgsAsync(run, "cutlab")]);
        using var json = JsonDocument.Parse(stdout.ToString());
        AssertError(new CommandResult(code, json.RootElement), "observe",
            nameof(AgentErrorCode.ObservationUnsupported), AgentCommandExitCodes.Rejected);
        Assert.DoesNotContain(CutLabRulingsFolderVariable, environmentReads);
        Assert.Equal(0, run.State.GetChargedCost().Observations);
        Assert.Empty(run.State.Reservations);
        Assert.Equal(0, run.ProviderCalls);
        Assert.Equal(0, tools.CutLabCalls);

        string? ReadEnvironment(string name)
        {
            environmentReads.Add(name);
            return name == "MTG_DATA_DIR" ? run.Root : null;
        }
    }

    [Fact]
    public async Task ObserveCutLab_CancellationDuringRulingsRead_StopsBeforeChargeAndAnalysis()
    {
        var tools = new DeckToolFakes();
        using var run = CutLabRulingsRun(tools);
        await run.InitAsync();
        using var cancellation = new CancellationTokenSource();
        var reads = 0;
        var session = run.CreateCommandSession(ReadEnvironment);
        var state = run.State;
        var request = new AgentCommands.Request { RunId = run.RunId, State = state };

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            session.ObserveAsync(request, "cutlab", state.CurrentRevisionId, null, cancellation.Token));
        Assert.Equal(1, reads);
        Assert.Equal(0, run.State.GetChargedCost().Observations);
        Assert.Empty(run.State.Reservations);
        Assert.Equal(0, run.ProviderCalls);
        Assert.Equal(0, tools.CutLabCalls);

        string? ReadEnvironment(string name)
        {
            if (name == CutLabRulingsFolderVariable)
            {
                reads++;
                cancellation.Cancel();
            }

            return name == "MTG_DATA_DIR" ? run.Root : null;
        }
    }

    [Fact]
    public async Task ObserveCutLab_UnnamedRunAlreadyCancelled_ChargesAndRecordsHealth()
    {
        var tools = new DeckToolFakes();
        using var run = CutLabRulingsRun(tools, deckName: null);
        await run.InitAsync();
        var session = run.CreateCommandSession(name => name == "MTG_DATA_DIR" ? run.Root : null);
        var state = run.State;
        var request = new AgentCommands.Request { RunId = run.RunId, State = state };

        var exception = await Assert.ThrowsAsync<AgentCommandException>(() =>
            session.ObserveAsync(request, "cutlab", state.CurrentRevisionId, null, new CancellationToken(canceled: true)));

        Assert.Equal(AgentErrorCode.ObservationCancelled, exception.Code);
        Assert.Equal(1, run.State.GetChargedCost().Observations);
        Assert.Single(run.State.ObservationHealth);
    }

    private static Fixture CutLabRulingsRun(DeckToolFakes tools, string? deckName = RulingFixture.DeckName) =>
        new(deckTools: tools, fullDeck: FullDeckCards(oversized: true),
            configureSpec: spec => spec with { DeckName = deckName });

    private static CutLabAnalysisFacts CutLabRulingsFacts() => new()
    {
        HasResult = true,
        ComboDataAvailable = true,
        CardCount = 101,
        State = new CutLabState
        {
            Commander = CutLabRulingsCommander,
            Pool = [new CutLabPoolCard { Name = CutLabRulingsCard }],
        },
        RoleAssignmentsByCardName = new Dictionary<string, IReadOnlyList<string>>
        {
            [CutLabRulingsCard] = [CutLabRoleKeys.Ramp, CutLabRoleKeys.Residual],
        },
    };

    private static string ConfigureCutLabRulingsFolder(Fixture run)
    {
        var folder = Directory.CreateDirectory(Path.Combine(run.Root, $"rulings-{Guid.NewGuid():N}")).FullName;
        run.EnvironmentOverrides[CutLabRulingsFolderVariable] = folder;
        return folder;
    }

    private static void SaveCutLabRuling(Fixture run, string folder, string cardName,
        string deckName = RulingFixture.DeckName, string reason = RulingFixture.Reason, string[]? remove = null) =>
        new RulingsStore(folder, run.Clock).Save(new RulingException
        {
            Name = cardName,
            Add = [CutLabRoleKeys.Ramp],
            Remove = remove ?? [],
            Reason = reason,
        }, saveToWaitingList: false, deckName, nameChecked: true, savedBy: RulingSavedBy.Owner);

    private static async Task<JsonElement> ObserveCutLabRulingsAsync(Fixture run) =>
        AssertOk(await run.InvokeAsync("", await DeckToolArgsAsync(run, "cutlab")), "observe").GetProperty("data");

    private static JsonElement CutLabRulings(JsonElement evidence) =>
        evidence.GetProperty("result").GetProperty("rulings");

    private static string[] CutLabRulingRoles(JsonElement row, string member) =>
        row.GetProperty(member).EnumerateArray().Select(role => role.GetString()!).ToArray();

    private static void AssertCutLabRulingsReuse(JsonElement original, JsonElement repeated) =>
        Assert.Equal(original.GetProperty("evidenceId").GetGuid(), repeated.GetProperty("reusedEvidenceId").GetGuid());

    private static void AssertCutLabRulingReason(JsonElement row, string name, string reason, string explanation)
    {
        Assert.Equal(name, Text(row, "cardName"));
        Assert.Equal(reason, Text(row, "reason"));
        Assert.Equal(explanation, Text(row, "explanation"));
    }

    private static void AssertEmptyCutLabRulings(JsonElement report, bool used, string? problem)
    {
        Assert.Equal(used, report.GetProperty("used").GetBoolean());
        Assert.Equal(problem, report.GetProperty("problem").GetString());
        Assert.Equal(0, report.GetProperty("savedCount").GetInt32());
        Assert.Equal(0, report.GetProperty("outsideCatalogCount").GetInt32());
        Assert.Empty(report.GetProperty("applied").EnumerateArray());
        Assert.Empty(report.GetProperty("notApplied").EnumerateArray());
    }

    private static void AssertCutLabRulingsEvidenceMatches(JsonElement baseline, JsonElement evidence)
    {
        foreach (var member in new[] { "status", "diagnostic", "warnings" })
        {
            Assert.Equal(baseline.GetProperty(member).GetRawText(), evidence.GetProperty(member).GetRawText());
        }
    }

    private static async Task<JsonElement> AssertUnavailableCutLabRulingsAsync(Fixture run, string problem)
    {
        using var unnamed = CutLabRulingsRun(new DeckToolFakes { CutLabFacts = CutLabRulingsFacts() }, deckName: null);
        await unnamed.InitAsync();
        var baseline = await ObserveCutLabRulingsAsync(unnamed);
        var reply = AssertOk(await run.InvokeAsync("", await DeckToolArgsAsync(run, "cutlab")), "observe");
        var evidence = reply.GetProperty("data");
        AssertCutLabRulingsEvidenceMatches(baseline, evidence);
        var roles = evidence.GetProperty("result").GetProperty("cardRoles");
        Assert.Equal(baseline.GetProperty("result").GetProperty("cardRoles").GetRawText(), roles.GetRawText());
        Assert.Equal(CutLabRulingsCard, Text(Assert.Single(roles.EnumerateArray()), "cardName"));
        Assert.Empty(run.State.ObservationHealth);
        AssertEmptyCutLabRulings(CutLabRulings(evidence), used: false, problem);
        return reply;
    }
}
