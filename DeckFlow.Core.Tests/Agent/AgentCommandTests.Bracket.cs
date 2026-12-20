using System.Text.Json;
using DeckFlow.CLI.Agent;
using DeckFlow.CLI.AgentTools;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Commander;
using DeckFlow.Core.Loading;
using DeckFlow.Core.Models;
using DeckFlow.Web.Services.Bracket;
using Xunit;

namespace DeckFlow.Core.Tests.Agent;

public sealed partial class AgentCommandTests
{
    /// <summary>Bracket is accepted through the CLI and uses the stored revision and sealed or default tier.</summary>
    [Theory]
    [InlineData(4, 4)]
    [InlineData(null, 3)]
    public async Task Observe_BracketWithMatchingSeal_ReturnsAssessmentAndSendsTier(int? bracket, int expectedTier)
    {
        var classifier = new BracketToolFake { IsProvisional = true, Floor = 2, ComboEvidence = CommanderComboEvidence.Unavailable };
        using var run = new Fixture(deckTools: new DeckToolFakes(classifier), configureSpec: spec =>
            spec with { ToolSettings = spec.ToolSettings with { Bracket = bracket } });
        await run.InitAsync();

        var result = (await BracketEvidenceAsync(run)).GetProperty("result");

        // Why: the stored entries go to the typed route; the revision id is never handed to the raw source route.
        Assert.Equal(1, classifier.Calls);
        Assert.Equal(1, classifier.LoadedCalls);
        Assert.Equal(0, classifier.RawCalls);
        Assert.Null(classifier.DeckSource);
        var loaded = Assert.IsType<DeckSourceLoadResult>(classifier.LoadedDeck);
        Assert.Null(loaded.FallbackNotice);
        Assert.Null(loaded.DetectedCompanionName);
        Assert.Equal(
            [("Fixture Commander", 1, "commander"), ("Fixture Cut", 1, "mainboard"), ("Island", 99, "mainboard")],
            classifier.LoadedEntries.Select(entry => (entry.Name, entry.Quantity, entry.Board)).Order().ToArray());
        Assert.Equal(expectedTier, classifier.TargetTier);
        Assert.Equal("Claude", classifier.Platform);
        Assert.Null(classifier.DeckName);
        Assert.False(classifier.DeclaredExtraTurnPlan);
        Assert.Equal(AgentToolOptions.Ruleset.RulesetId, Text(result, "rulesetId"));
        Assert.Equal(AgentToolOptions.Ruleset.EffectiveDate, result.GetProperty("effectiveDate").Deserialize<DateOnly>());
        Assert.Equal(2, result.GetProperty("floor").GetInt32());
        Assert.True(result.GetProperty("isProvisional").GetBoolean());
        Assert.False(result.GetProperty("comboDataAvailable").GetBoolean());
        Assert.Equal(expectedTier, result.GetProperty("targetTier").GetInt32());
        var floorReason = Assert.Single(result.GetProperty("floorReasons").EnumerateArray());
        var targetReason = Assert.Single(result.GetProperty("targetReasons").EnumerateArray());
        AssertBracketReason(floorReason, CommanderConstraintCode.GameChangerTotal, 2, 0, 0);
        AssertBracketReason(targetReason, CommanderConstraintCode.GameChangerCategoryCap, 2, 1, 0);
        Assert.Equal("Island", Assert.Single(floorReason.GetProperty("affectedCards").EnumerateArray()).GetString());
        Assert.Equal("Island", Assert.Single(targetReason.GetProperty("affectedCards").EnumerateArray()).GetString());
        var ban = Assert.Single(result.GetProperty("banFindings").EnumerateArray());
        Assert.Equal("Island", Text(ban, "cardName"));
        Assert.Equal(nameof(CommanderBanSource.Official), Text(ban, "source"));
        Assert.Equal(nameof(CommanderCardPlacement.MainDeck), Text(ban, "placement"));
        Assert.Equal("Island", Assert.Single(result.GetProperty("reviewExtraTurnCards").EnumerateArray()).GetString());
    }

    /// <summary>A missing or different ruleset seal prevents bracket classification.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("previous-ruleset")]
    public async Task Observe_BracketWithMissingOrDifferentRuleset_RejectsBeforeClassification(string? sealedId)
    {
        var classifier = new BracketToolFake();
        using var run = new Fixture(deckTools: new DeckToolFakes(classifier));
        await run.InitAsync();
        RewriteRulesetSeal(run.Root, run.RunId, sealedId);

        AssertRulesetRejection(await run.InvokeAsync("", await DeckToolArgsAsync(run, "bracket")), sealedId);
        Assert.Equal(0, classifier.Calls);
    }

    /// <summary>Bracket requires Commander Spellbook card-name permission.</summary>
    [Fact]
    public async Task Observe_BracketWithoutSpellbookPermission_RejectsBeforeClassification()
    {
        var classifier = new BracketToolFake();
        using var run = new Fixture(deckTools: new DeckToolFakes(classifier), providers:
        [
            new AgentProviderPermission { Provider = AgentProvider.Scryfall, AllowedData = [AgentProviderData.CardName] }
        ]);
        await run.InitAsync();

        AssertError(await run.InvokeAsync("", await DeckToolArgsAsync(run, "bracket")), "observe",
            nameof(AgentErrorCode.UnsupportedProvider), AgentCommandExitCodes.Rejected);
        Assert.Equal(0, classifier.Calls);
    }

    /// <summary>An unsupported sealed bracket fails before the classifier is called.</summary>
    [Fact]
    public async Task Observe_BracketWithUnsupportedTier_RejectsBeforeClassification()
    {
        var classifier = new BracketToolFake();
        using var run = new Fixture(deckTools: new DeckToolFakes(classifier), configureSpec: spec =>
            spec with { ToolSettings = spec.ToolSettings with { Bracket = 9 } });
        await run.InitAsync();

        var response = await run.InvokeAsync("", await DeckToolArgsAsync(run, "bracket"));

        AssertError(response, "observe", nameof(AgentErrorCode.InvalidRunInput), AgentCommandExitCodes.Rejected);
        Assert.Contains("The sealed run bracket is unsupported.", Text(response.Json.GetProperty("error"), "message"));
        Assert.Equal(0, classifier.Calls);
    }

    /// <summary>The bracket service's prompt artifact is absent from serialized evidence.</summary>
    [Fact]
    public async Task Observe_BracketWithPromptArtifact_OmitsArtifact()
    {
        using var run = new Fixture(deckTools: new DeckToolFakes(new BracketToolFake()));
        await run.InitAsync();

        var evidence = await BracketEvidenceAsync(run);

        Assert.DoesNotContain(BracketToolFake.PromptMarker, evidence.GetRawText());
        Assert.False(evidence.GetProperty("result").TryGetProperty("promptArtifact", out _));
    }

    /// <summary>A ban finding outside the run catalog is omitted and counted.</summary>
    [Fact]
    public async Task Observe_BracketWithUnknownBanName_OmitsAndCountsFinding()
    {
        const string marker = "outside-catalog-ban-3814";
        using var run = new Fixture(deckTools: new DeckToolFakes(new BracketToolFake { BanName = marker }));
        await run.InitAsync();

        var evidence = await BracketEvidenceAsync(run);
        var result = evidence.GetProperty("result");

        Assert.DoesNotContain(marker, evidence.GetRawText());
        Assert.Empty(result.GetProperty("banFindings").EnumerateArray());
        Assert.Equal(1, result.GetProperty("omittedBanFindingNames").GetInt32());
    }

    /// <summary>An extra-turn card outside the run catalog is omitted and counted.</summary>
    [Fact]
    public async Task Observe_BracketWithUnknownReviewName_OmitsAndCountsCard()
    {
        const string marker = "outside-catalog-review-5261";
        using var run = new Fixture(deckTools: new DeckToolFakes(new BracketToolFake { ReviewName = marker }));
        await run.InitAsync();

        var evidence = await BracketEvidenceAsync(run);
        var result = evidence.GetProperty("result");

        Assert.DoesNotContain(marker, evidence.GetRawText());
        Assert.Empty(result.GetProperty("reviewExtraTurnCards").EnumerateArray());
        Assert.Equal(1, result.GetProperty("omittedReviewExtraTurnCardNames").GetInt32());
    }

    /// <summary>A reason survives after its affected card name outside the catalog is omitted.</summary>
    [Theory]
    [InlineData("floorReasons", "outside-catalog-floor-9436", CommanderConstraintCode.GameChangerTotal, 0)]
    [InlineData("targetReasons", "outside-catalog-target-4578", CommanderConstraintCode.GameChangerCategoryCap, 1)]
    public async Task Observe_BracketWithUnknownReasonName_KeepsReasonAndCountsName(
        string reasonProperty, string marker, CommanderConstraintCode code, int limit)
    {
        var bracket = reasonProperty == "floorReasons"
            ? new BracketToolFake { FloorName = marker }
            : new BracketToolFake { TargetName = marker };
        using var run = new Fixture(deckTools: new DeckToolFakes(bracket));
        await run.InitAsync();

        var evidence = await BracketEvidenceAsync(run);
        var reason = Assert.Single(evidence.GetProperty("result").GetProperty(reasonProperty).EnumerateArray());

        Assert.DoesNotContain(marker, evidence.GetRawText());
        Assert.Empty(reason.GetProperty("affectedCards").EnumerateArray());
        AssertBracketReason(reason, code, 2, limit, 1);
    }

    /// <summary>Missing combo data yields partial evidence without reuse even when the floor is not provisional.</summary>
    [Fact]
    public async Task Observe_BracketWithoutComboDataAndNonProvisionalFloor_ReturnsPartialWithoutReuse()
    {
        var classifier = new BracketToolFake { ComboEvidence = CommanderComboEvidence.Unavailable };
        using var run = new Fixture(deckTools: new DeckToolFakes(classifier));
        await run.InitAsync();

        var first = await BracketEvidenceAsync(run);
        var second = await BracketEvidenceAsync(run);

        Assert.Equal(2, classifier.Calls);
        Assert.Empty(run.State.ObservationCache);
        Assert.False(first.GetProperty("result").GetProperty("isProvisional").GetBoolean());
        Assert.False(first.GetProperty("result").GetProperty("comboDataAvailable").GetBoolean());
        Assert.Equal(nameof(AgentEvidenceStatus.Partial), Text(first, "status"));
        Assert.Equal(nameof(AgentEvidenceCompleteness.Partial), Text(first, "completeness"));
        Assert.Equal(nameof(AgentEvidenceCompleteness.Partial), Text(second, "completeness"));
        Assert.Contains(first.GetProperty("warnings").EnumerateArray(),
            warning => warning.GetString() == "Commander Spellbook combo data was unavailable.");
    }

    /// <summary>Missing combo data also yields partial evidence when the floor is provisional.</summary>
    [Fact]
    public async Task Observe_BracketWithoutComboDataAndProvisionalFloor_ReturnsPartial()
    {
        var classifier = new BracketToolFake { IsProvisional = true, Floor = 2, ComboEvidence = CommanderComboEvidence.Unavailable };
        using var run = new Fixture(deckTools: new DeckToolFakes(classifier));
        await run.InitAsync();

        var evidence = await BracketEvidenceAsync(run);

        Assert.True(evidence.GetProperty("result").GetProperty("isProvisional").GetBoolean());
        Assert.Equal(nameof(AgentEvidenceCompleteness.Partial), Text(evidence, "completeness"));
    }

    /// <summary>Complete bracket evidence is reused within the observation cache window.</summary>
    [Fact]
    public async Task Observe_BracketWithComboData_ReturnsCompleteAndReusesEvidence()
    {
        var classifier = new BracketToolFake();
        using var run = new Fixture(deckTools: new DeckToolFakes(classifier));
        await run.InitAsync();

        var first = await BracketEvidenceAsync(run);
        var second = await BracketEvidenceAsync(run);

        Assert.Equal(nameof(AgentEvidenceCompleteness.Complete), Text(first, "completeness"));
        Assert.Equal(nameof(AgentEvidenceCompleteness.Complete), Text(second, "completeness"));
        Assert.True(second.GetProperty("result").GetProperty("comboDataAvailable").GetBoolean());
        Assert.Equal(1, classifier.Calls);
    }

    private static async Task<JsonElement> BracketEvidenceAsync(Fixture run) =>
        AssertOk(await run.InvokeAsync("", await DeckToolArgsAsync(run, "bracket")), "observe").GetProperty("data");

    private static void AssertBracketReason(JsonElement reason, CommanderConstraintCode code, int count, int limit, int omitted)
    {
        Assert.Equal(code.ToString(), Text(reason, "code"));
        Assert.Equal(count, reason.GetProperty("count").GetInt32());
        Assert.Equal(limit, reason.GetProperty("limit").GetInt32());
        Assert.Equal(nameof(CommanderGameChangerCategory.Disruption), Text(reason, "category"));
        Assert.Equal(omitted, reason.GetProperty("omittedNames").GetInt32());
    }

    private sealed class BracketToolFake : IBracketClassificationService
    {
        internal const string PromptMarker = "outside-evidence-bracket-prompt-8452";

        internal string BanName { get; init; } = "island";
        internal string ReviewName { get; init; } = "island";
        internal string FloorName { get; init; } = "island";
        internal string TargetName { get; init; } = "island";
        internal int Floor { get; init; } = 4;
        internal bool IsProvisional { get; init; }
        internal CommanderComboEvidence ComboEvidence { get; init; } = CommanderComboEvidence.CheckedNone;
        internal int Calls { get; private set; }
        internal int RawCalls { get; private set; }
        internal int LoadedCalls { get; private set; }
        internal string? DeckSource { get; private set; }
        internal DeckSourceLoadResult? LoadedDeck { get; private set; }
        internal IReadOnlyList<DeckEntry> LoadedEntries { get; private set; } = [];
        internal int? TargetTier { get; private set; }
        internal string? Platform { get; private set; }
        internal string? DeckName { get; private set; }
        internal bool DeclaredExtraTurnPlan { get; private set; }

        public Task<BracketClassificationResult> ClassifyAsync(string deckSource, int? targetBracketNumber, string platform,
            string? deckName, bool declaredExtraTurnPlan, CancellationToken cancellationToken = default)
        {
            Calls++;
            RawCalls++;
            DeckSource = deckSource;
            return Record(targetBracketNumber, platform, deckName, declaredExtraTurnPlan);
        }

        public Task<BracketClassificationResult> ClassifyLoadedDeckAsync(DeckSourceLoadResult loadedDeck, int? targetBracketNumber,
            string platform, string? deckName, bool declaredExtraTurnPlan, CancellationToken cancellationToken = default)
        {
            Calls++;
            LoadedCalls++;
            LoadedDeck = loadedDeck;
            // Why: copy in received order so the test sees the exact sequence, not a later mutation of the payload.
            LoadedEntries = loadedDeck.Entries.ToArray();
            return Record(targetBracketNumber, platform, deckName, declaredExtraTurnPlan);
        }

        private Task<BracketClassificationResult> Record(int? targetBracketNumber, string platform, string? deckName,
            bool declaredExtraTurnPlan)
        {
            TargetTier = targetBracketNumber;
            Platform = platform;
            DeckName = deckName;
            DeclaredExtraTurnPlan = declaredExtraTurnPlan;
            var ruleset = AgentToolOptions.Ruleset;
            var assessment = new CommanderAssessment(ruleset.RulesetId, ruleset.EffectiveDate, Floor, IsProvisional,
                [new CommanderConstraintReason(CommanderConstraintCode.GameChangerTotal, [FloorName], 2, 0, CommanderGameChangerCategory.Disruption)],
                targetBracketNumber,
                [new CommanderConstraintReason(CommanderConstraintCode.GameChangerCategoryCap, [TargetName], 2, 1, CommanderGameChangerCategory.Disruption)],
                [new CommanderBanFinding(BanName, CommanderBanSource.Official, CommanderCardPlacement.MainDeck)],
                [ReviewName], null, CommanderDeckFacts.Create(["Island"], ruleset, ComboEvidence));
            return Task.FromResult(new BracketClassificationResult(assessment, ruleset.Tiers, PromptMarker, targetBracketNumber, null));
        }
    }
}
