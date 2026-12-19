using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DeckFlow.CLI.Agent;
using DeckFlow.CLI.AgentTools;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Commander;
using DeckFlow.Core.Modular;
using DeckFlow.Web.Services.Modular;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DeckFlow.Core.Tests.Agent;

/// <summary>Exercises the sealed cap with in-memory catalog and card facts.</summary>
public sealed class AgentGameChangerTests
{
    private const string Digest = "5f4287bfd0e78d5743130c2098ccdfd4b3e334bf1490c798c9c2cabbd5fc297a";
    private const string ChangedDigest = "0c74ea6672f2d3d705e2cd4f151d4a9c03f92ea359dc742412915aca85cf3f9f";
    private const string Tergrid = "Tergrid, God of Fright";
    private static readonly DateOnly EffectiveDate = new(2026, 12, 14);
    private static readonly Guid Commander = new("00000000-0000-0000-0000-000000000001");
    private static readonly Guid First = new("00000000-0000-0000-0000-000000000002");
    private static readonly Guid Second = new("00000000-0000-0000-0000-000000000003");
    private static readonly Guid Land = new("00000000-0000-0000-0000-000000000004");
    private static readonly Guid Similar = new("00000000-0000-0000-0000-000000000005");

    [Fact]
    public async Task Validate_ZeroCap_RejectsKnownGameChanger()
    {
        var source = new RulesetSource();
        var deck = Deck(Card(First));
        var result = await Validate(source, Seal(source, deck, new AgentConstraints { GameChangerCap = 0 }), deck);

        Assert.Equal(AgentDeckValidationStatus.Fail, result.Status);
        Assert.Contains(result.Failures, issue => issue.Reason == AgentDeckValidationReason.GameChangerCap);
        var cap = Cap(result);
        Assert.Equal(AgentGameChangerCapStatus.Fail, cap.Status);
        Assert.Equal(1L, cap.GameChangerQuantity);
    }

    /// <summary>A real alias from the embedded ruleset counts against the cap.</summary>
    [Fact]
    public async Task Validate_EmbeddedGameChangerAlias_CountsAgainstCap()
    {
        var source = new RulesetSource();
        var deck = Deck(Card(First));
        var spec = Seal(source, deck, new AgentConstraints { GameChangerCap = 0 });
        var names = Names();
        names[First] = "Tergrid, God of Fright // Tergrid's Lantern";

        var result = await Validate(source, spec, deck, names);

        var cap = Cap(result);
        Assert.Equal(AgentGameChangerCapStatus.Fail, cap.Status);
        Assert.Equal(1L, cap.GameChangerQuantity);
        Assert.Equal(First, Assert.Single(cap.Offenders).CardId);
    }

    /// <summary>A Game Changer front face counts even when the back face is different.</summary>
    [Fact]
    public async Task Validate_GameChangerFrontFaceWithDifferentBack_CountsAgainstCap()
    {
        var source = new RulesetSource();
        var deck = Deck(Card(First));
        var spec = Seal(source, deck, new AgentConstraints { GameChangerCap = 0 });
        var names = Names();
        names[First] = $"{Tergrid} // Some Other Back";

        var result = await Validate(source, spec, deck, names);

        var cap = Cap(result);
        Assert.Equal(AgentGameChangerCapStatus.Fail, cap.Status);
        Assert.Equal(1L, cap.GameChangerQuantity);
        Assert.Equal(First, Assert.Single(cap.Offenders).CardId);
    }

    /// <summary>A distinct single-face alias from a loaded ruleset counts against the cap.</summary>
    [Fact]
    public async Task Validate_DistinctSingleFaceGameChangerAlias_CountsAgainstCap()
    {
        var source = new RulesetSource { Current = ChangedRulesetJson() };
        var deck = Deck(Card(First));
        var spec = Seal(source, deck, new AgentConstraints { GameChangerCap = 0 });
        var names = Names();
        names[First] = "Fixture Third";

        var result = await Validate(source, spec, deck, names);

        var cap = Cap(result);
        Assert.Equal(AgentGameChangerCapStatus.Fail, cap.Status);
        Assert.Equal(1L, cap.GameChangerQuantity);
        Assert.Equal(First, Assert.Single(cap.Offenders).CardId);
    }

    /// <summary>Validation passes when the canonical names match the list and the cap is met.</summary>
    [Fact]
    public async Task Validate_MaxCap_CountsCanonicalCards()
    {
        var source = new RulesetSource();
        var deck = Deck(Card(First, 2), Card(Second), Card(Similar));
        var spec = Seal(source, deck, new AgentConstraints { GameChangerCap = 3 });
        IReadOnlyList<AgentCardQuantity> duplicateRows = [Card(First), Card(First), .. deck.Skip(1)];
        var result = await Validate(source, spec, duplicateRows);

        var cap = Cap(result);
        Assert.Equal(AgentGameChangerCapStatus.Pass, cap.Status);
        Assert.Equal(3L, cap.GameChangerQuantity);
        Assert.Empty(cap.Offenders);
        Assert.Contains(result.Failures, issue => issue.Reason == AgentDeckValidationReason.DuplicateCard);
    }

    /// <summary>Validation is unknown when the list is absent or the effective date changes.</summary>
    [Fact]
    public async Task Validate_UnavailableOrStaleCatalog_Unknown()
    {
        var source = new RulesetSource();
        var deck = Deck();
        var spec = Seal(source, deck, new AgentConstraints { GameChangerCap = 0 });
        source.Current = null;
        var unavailable = await Validate(source, spec, deck);

        source.Current = RulesetJson(EffectiveDate.AddDays(1));
        var stale = await Validate(source, spec, deck);

        Assert.Equal(AgentGameChangerCapStatus.Unknown, Cap(unavailable).Status);
        Assert.Equal(AgentDeckValidationStatus.BlockedUnknown, unavailable.Status);
        Assert.Equal(AgentGameChangerCapStatus.Unknown, Cap(stale).Status);
        Assert.Equal("The Game Changer catalog effective date differs from the seal.", Cap(stale).Diagnostic);
        Assert.Equal(AgentDeckValidationStatus.BlockedUnknown, stale.Status);
    }

    [Fact]
    public async Task Validate_ProhibitedOverlap_NoDoubleCount()
    {
        var source = new RulesetSource();
        var deck = Deck(Card(First));
        var spec = Seal(source, deck, new AgentConstraints { GameChangerCap = 0, ProhibitedCards = [First] });
        var result = await Validate(source, spec, deck);

        Assert.Contains(result.Failures, issue => issue.Reason == AgentDeckValidationReason.ProhibitedCard);
        var cap = Cap(result);
        Assert.Equal(1L, cap.GameChangerQuantity);
        Assert.Equal(1L, Assert.Single(cap.Offenders).Quantity);
    }

    [Fact]
    public async Task Validate_LockedGameChangersExceedCap_Blocks()
    {
        var source = new RulesetSource();
        var deck = Deck(Card(First), Card(Second));
        var spec = Seal(source, deck, new AgentConstraints
        {
            GameChangerCap = 1,
            LockedCards = [Card(First)],
            RequiredPackages = [Package("required", Card(Second))]
        });

        var result = await Validate(source, spec, deck);

        Assert.Equal(AgentDeckValidationStatus.Fail, result.Status);
        Assert.Equal(2L, Cap(result).RequiredGameChangerQuantity);
        Assert.Contains(result.Failures, issue => issue.Reason == AgentDeckValidationReason.RequiredGameChangersExceedCap);
    }

    [Fact]
    public async Task Validate_LockAndPackagesOverlap_MergedByCanonicalIdAndZone()
    {
        var source = new RulesetSource();
        var deck = Deck(Card(First, 2));
        var main = Card(First, 2);
        var command = Card(First, zone: AgentZone.CommandZone);
        var spec = Seal(source, deck, new AgentConstraints
        {
            GameChangerCap = 3,
            LockedCards = [main],
            RequiredPackages = [Package("main", main), Package("both zones", main, command)]
        });

        var result = await Validate(source, spec, deck);

        Assert.Equal(3L, Cap(result).RequiredGameChangerQuantity);
        Assert.DoesNotContain(result.Failures, issue => issue.Reason == AgentDeckValidationReason.RequiredGameChangersExceedCap);
    }

    /// <summary>Validation is unknown when a card name cannot be resolved.</summary>
    [Fact]
    public async Task Validate_UnknownCap_ReportedUnknownNotPass()
    {
        var source = new RulesetSource();
        var deck = Deck(Card(First), Card(Second));
        var spec = Seal(source, deck, new AgentConstraints { GameChangerCap = 0 });
        var names = Names();
        names.Remove(Second);

        var result = await Validate(source, spec, deck, names);
        var oldRun = await Validate(source, spec with { ToolSettings = new AgentToolSettings() }, deck);

        Assert.Equal(AgentDeckValidationStatus.BlockedUnknown, result.Status);
        var cap = Cap(result);
        Assert.Equal(AgentGameChangerCapStatus.Unknown, cap.Status);
        Assert.Null(cap.GameChangerQuantity);
        Assert.Contains(Second.ToString(), cap.Diagnostic!);
        Assert.Equal(AgentGameChangerCapStatus.Unknown, Cap(oldRun).Status);
    }

    [Fact]
    public void Init_CapSealed_AutoSealsCatalogDigestAndDate()
    {
        var source = new RulesetSource();
        var spec = Seal(source, Deck(), new AgentConstraints { GameChangerCap = 0 }, new AgentToolSettings
        {
            Bracket = 4,
            GameChangerCatalogSha256 = ChangedDigest,
            GameChangerCatalogEffectiveDate = "2020-01-01"
        });

        Assert.Equal(Digest, spec.ToolSettings.GameChangerCatalogSha256);
        Assert.Equal("2026-12-14", spec.ToolSettings.GameChangerCatalogEffectiveDate);
        Assert.Equal(4, spec.ToolSettings.Bracket);
        Assert.Equal(spec.ToolSettings.GameChangerCatalogEffectiveDate,
            JsonSerializer.Deserialize<AgentToolSettings>(JsonSerializer.Serialize(spec.ToolSettings))!.GameChangerCatalogEffectiveDate);
        Assert.Equal(1, source.Reads);
    }

    /// <summary>Cap-enabled init seals the embedded ruleset through the default run-store container.</summary>
    [Fact]
    public void Init_DefaultRunStoreContainer_SealsEmbeddedRulesetDigestAndDate()
    {
        using var services = AgentValidationComposition.AddRunStore(new ServiceCollection(), getEnvironment: _ => null)
            .BuildServiceProvider();
        var ruleset = new EmbeddedCommanderRulesetProvider().Ruleset;

        var result = Initialize(services, Deck(), new AgentConstraints { GameChangerCap = 0 });

        Assert.Null(result.Error);
        var spec = Assert.IsType<AgentRunSpec>(result.Spec);
        Assert.Equal(ruleset.RulesetId, spec.ToolSettings.CommanderRulesetId);
        var digest = Assert.IsType<string>(spec.ToolSettings.GameChangerCatalogSha256);
        Assert.Matches("^[0-9a-f]{64}$", digest);
        Assert.Equal(ruleset.EffectiveDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            spec.ToolSettings.GameChangerCatalogEffectiveDate);
    }

    /// <summary>Uncapped init seals the current ruleset and replaces any supplied ID.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("caller-supplied")]
    public void Init_NoCap_SealsCurrentRulesetId(string? suppliedId)
    {
        using var services = AgentValidationComposition.AddRunStore(new ServiceCollection(), getEnvironment: _ => null)
            .BuildServiceProvider();
        var rulesetId = services.GetRequiredService<ICommanderRulesetProvider>().Ruleset.RulesetId;

        var result = Initialize(services, Deck(), new AgentConstraints(),
            new AgentToolSettings { CommanderRulesetId = suppliedId });

        Assert.Null(result.Error);
        var settings = Assert.IsType<AgentRunSpec>(result.Spec).ToolSettings;
        Assert.Equal(rulesetId, settings.CommanderRulesetId);
        Assert.Null(settings.GameChangerCatalogSha256);
    }

    /// <summary>Production observation composition checks the same registered ruleset that init seals.</summary>
    [Fact]
    public async Task Observe_RegisteredRulesetMatchesInitSeal_PassesRulesetGuard()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var source = new RulesetSource { Current = RulesetJson(EffectiveDate, json => json["rulesetId"] = "commander-fixture-other") };
            var registrations = new ServiceCollection().AddSingleton<ICommanderRulesetProvider>(source);
            AgentValidationComposition.AddRunStore(registrations, root.FullName);
            registrations.AddSingleton<IAgentRunRootProbe>(new LocalRunRootProbe());
            registrations.AddSingleton<TimeProvider>(new RunClock(DateTimeOffset.UnixEpoch));
            using var services = registrations.BuildServiceProvider();
            var result = Initialize(services, Deck(), new AgentConstraints(), new AgentToolSettings { Bracket = 4 });
            Assert.Null(result.Error);
            var spec = Assert.IsType<AgentRunSpec>(result.Spec);
            var sealedId = spec.ToolSettings.CommanderRulesetId;
            Assert.Equal(source.Ruleset.RulesetId, sealedId);
            Assert.NotEqual(AgentToolOptions.Ruleset.RulesetId, sealedId);

            var initial = new AgentDeckRevision
            {
                RevisionId = Guid.NewGuid(),
                DeckHash = spec.InitialDeckHash,
                Entries = Deck(),
                IntentRevisionId = Guid.NewGuid(),
                CreatedAt = spec.Authorization.Budget.StartedAt
            };
            var runId = spec.RunId.ToString("D");
            var store = services.GetRequiredService<AgentRunStore>();
            Assert.Null(store.Create(spec, initial).Error);
            var session = AgentValidationComposition.CreateObservationSession(services, runId, root.FullName, _ => null,
                expectedRevisionId: initial.RevisionId, sealedFeatureFlags: spec.ToolSettings.FeatureFlags);

            // A source mismatch stops observation after the ruleset guard without invoking any providers.
            var observation = await session.ObserveCandidatesAsync(AgentKnowledgeSource.Prod, spec, initial, Names());

            Assert.Equal(AgentErrorCode.ObservationSourceMismatch, observation.Error);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    /// <summary>Uncapped init fails when the ruleset required for the seal is unavailable.</summary>
    [Fact]
    public void Init_NoCapAndUnavailableRuleset_RejectsSealingRun()
    {
        var result = Initialize(new RulesetSource { Current = null }, Deck(), new AgentConstraints());

        Assert.Equal(AgentErrorCode.GameChangerCapUnknown, result.Error);
        Assert.Null(result.Spec);
    }

    [Fact]
    public void Validate_UnknownCap_DetectedBeforeChargedPreview()
    {
        AssertPreviewRejectedBeforeCharge(null, "The shipped Game Changer catalog is unavailable or unreadable.");
    }

    /// <summary>Validation reports both digests when the list membership changes.</summary>
    [Fact]
    public async Task Validate_CatalogChangedMidRun_CapUnknownNamesBothDigests()
    {
        var source = new RulesetSource();
        var deck = Deck(Card(First));
        var spec = Seal(source, deck, new AgentConstraints { GameChangerCap = 1 });
        var before = await Validate(source, spec, deck);
        source.Current = ChangedRulesetJson();

        var after = await Validate(source, spec, deck);

        Assert.Equal(AgentGameChangerCapStatus.Pass, Cap(before).Status);
        Assert.Equal(AgentGameChangerCapStatus.Unknown, Cap(after).Status);
        Assert.Equal(AgentDeckValidationStatus.BlockedUnknown, after.Status);
        var issue = Assert.Single(after.Unknowns, issue => issue.Reason == AgentDeckValidationReason.GameChangerCapUnknown);
        Assert.Contains(Digest, issue.Detail);
        Assert.Contains(ChangedDigest, issue.Detail);
        Assert.Equal(3, source.Reads);
    }

    [Fact]
    public async Task Validate_NoCapSealed_CatalogNotRequired()
    {
        var source = new RulesetSource();
        var deck = Deck(Card(First));
        var spec = Seal(source, deck, new AgentConstraints(), new AgentToolSettings
        {
            GameChangerCatalogSha256 = Digest,
            GameChangerCatalogEffectiveDate = "2026-12-14"
        });
        source.Unreadable = true;

        var result = await Validate(source, spec, deck);

        Assert.Null(spec.ToolSettings.GameChangerCatalogSha256);
        Assert.Null(spec.ToolSettings.GameChangerCatalogEffectiveDate);
        Assert.Equal(1, source.Reads);
        Assert.Null(result.GameChangerCap);
        Assert.Equal(AgentDeckValidationStatus.Pass, result.Status);
    }

    /// <summary>Validation fails and reports all counted cards when the cap is exceeded.</summary>
    [Fact]
    public async Task Validate_OverCapOffenders_AllCountedIdsOrderIndependent()
    {
        var source = new RulesetSource();
        var deck = Deck(Card(Second), Card(First, 2));
        var spec = Seal(source, deck, new AgentConstraints { GameChangerCap = 2 });

        var forward = Cap(await Validate(source, spec, deck));
        var reverse = Cap(await Validate(source, spec, deck.Reverse().ToArray()));

        Assert.Equal(AgentGameChangerCapStatus.Fail, forward.Status);
        Assert.Equal(3L, forward.GameChangerQuantity);
        Assert.Collection(forward.Offenders,
            offender => Assert.Equal((First, 2L), (offender.CardId, offender.Quantity)),
            offender => Assert.Equal((Second, 1L), (offender.CardId, offender.Quantity)));
        Assert.Equal(forward.Offenders.ToArray(), reverse.Offenders.ToArray());
    }

    [Fact]
    public async Task Validate_CatalogLoad_NotChargedAsObservation()
    {
        var source = new RulesetSource();
        var deck = Deck();
        // Catalog loading works with zero observation allowance and may not resolve the run store.
        var spec = Seal(source, deck, new AgentConstraints { GameChangerCap = 0 });

        var result = await Validate(source, spec, deck);

        Assert.Equal(AgentDeckValidationStatus.Pass, result.Status);
        Assert.Equal(0, spec.Authorization.Budget.Limits.Observations);
        Assert.Equal(AgentProvider.Local, spec.Authorization.KnowledgeSource);
        Assert.Equal(2, source.Reads);
    }

    private static AgentGameChangerCapResult Cap(AgentDeckValidationResult result) =>
        Assert.IsType<AgentGameChangerCapResult>(result.GameChangerCap);

    private static AgentRunSpec Seal(
        RulesetSource source, IReadOnlyList<AgentCardQuantity> deck, AgentConstraints constraints, AgentToolSettings? toolSettings = null)
    {
        var result = Initialize(source, deck, constraints, toolSettings);
        Assert.Null(result.Error);
        return Assert.IsType<AgentRunSpec>(result.Spec);
    }

    private static AgentRunInitResult Initialize(
        RulesetSource source, IReadOnlyList<AgentCardQuantity> deck, AgentConstraints constraints, AgentToolSettings? toolSettings = null)
    {
        using var services = Services(source);
        return Initialize(services, deck, constraints, toolSettings);
    }

    private static AgentRunInitResult Initialize(
        IServiceProvider services, IReadOnlyList<AgentCardQuantity> deck, AgentConstraints constraints,
        AgentToolSettings? toolSettings = null)
    {
        return AgentValidationComposition.Initialize(services, new AgentRunInitRequest
        {
            Initiator = AgentAuthority.User,
            Mode = AgentMode.Trim,
            Commanders = [new AgentCommanderSlot { CardId = AgentGameChangerTests.Commander, Slot = 1 }],
            InitialDeck = deck,
            InitialDeckHash = Digest,
            Constraints = constraints,
            BudgetFilePath = "fixture-budget.json",
            ToolSettings = toolSettings ?? new AgentToolSettings()
        }, new BudgetFiles(), DateTimeOffset.UnixEpoch);
    }

    private static async Task<AgentDeckValidationResult> Validate(
        RulesetSource source, AgentRunSpec spec, IReadOnlyList<AgentCardQuantity> deck, Dictionary<Guid, string>? names = null)
    {
        using var services = Services(source);
        names ??= Names();
        var validator = await AgentValidationComposition.CreateValidatorAsync(
            services, new CommanderFacts(), names.Values.ToArray());
        return validator.Validate(spec, deck, names);
    }

    private static ServiceProvider Services(RulesetSource source) => new ServiceCollection()
        .AddSingleton<ICommanderRulesetProvider>(source)
        .AddSingleton<AgentRunStore>(_ => throw new InvalidOperationException("Catalog reads must not resolve the run store."))
        .AddSingleton<IModularCardLegalityResolver>(new LegalityFacts())
        .BuildServiceProvider();

    private static Dictionary<Guid, string> Names() => new()
    {
        [AgentGameChangerTests.Commander] = "Fixture Commander",
        [First] = Tergrid,
        [Second] = "Rhystic Study",
        [Land] = "Island",
        [Similar] = "Tergrid, God of Night // Another Reverse"
    };

    private static AgentCardQuantity Card(Guid id, int quantity = 1, AgentZone zone = AgentZone.MainDeck) =>
        new() { CardId = id, Quantity = quantity, Zone = zone };

    private static IReadOnlyList<AgentCardQuantity> Deck(params AgentCardQuantity[] cards) =>
        [.. cards, Card(AgentGameChangerTests.Commander, zone: AgentZone.CommandZone), Card(Land, 99 - cards.Sum(card => card.Quantity))];

    private static AgentRequiredPackage Package(string id, params AgentCardQuantity[] cards) =>
        new() { Id = id, Cards = cards };

    private static string RulesetJson(DateOnly effectiveDate, Action<JsonObject>? configure = null)
    {
        using var stream = typeof(CommanderRuleset).Assembly.GetManifestResourceStream("DeckFlow.Core.Commander.Ruleset.json")!;
        var json = JsonNode.Parse(stream)!.AsObject();
        json["effectiveDate"] = effectiveDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        configure?.Invoke(json);
        return json.ToJsonString();
    }

    private static string ChangedRulesetJson() => RulesetJson(EffectiveDate, json =>
    {
        var entry = json["gameChangers"]!.AsArray().Single(card => card!["name"]!.GetValue<string>() == Tergrid);
        entry!["aliases"]!.AsArray().Add("Fixture Third");
    });

    private sealed class RulesetSource : ICommanderRulesetProvider
    {
        public string? Current { get; set; } = RulesetJson(EffectiveDate);
        public bool Unreadable { get; set; }
        public int Reads { get; private set; }

        public CommanderRuleset Ruleset
        {
            get
            {
                Reads++;
                if (Unreadable)
                {
                    throw new JsonException("Unreadable fixture catalog.");
                }

                var json = Current ?? throw new FileNotFoundException("Missing fixture catalog.");
                using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
                return CommanderRuleset.Load(stream);
            }
        }
    }

    private sealed class BudgetFiles : IAgentUserBudgetFiles
    {
        public AgentUserBudgetFile Read(string path) => new()
        {
            ContentHash = Digest,
            Limits = new AgentBudget { Proposals = 1, Duration = TimeSpan.FromMinutes(1) }
        };
    }

    private sealed class CommanderFacts : IAgentCommanderFacts
    {
        public AgentCommanderFacts? GetFacts(Guid cardId) => cardId == AgentGameChangerTests.Commander
            ? new AgentCommanderFacts
            {
                TypeLine = "Legendary Creature — Human",
                OracleText = string.Empty,
                Keywords = [],
                FaceTexts = []
            }
            : null;
    }

    private sealed class LegalityFacts : IModularCardLegalityResolver, IModularCardLegalityCatalog
    {
        public Task<IModularCardLegalityCatalog> ResolveAsync(IReadOnlyList<string> cardNames, CancellationToken cancellationToken) =>
            Task.FromResult<IModularCardLegalityCatalog>(this);

        public ModularCardLegalityFacts GetFacts(string normalizedCardName) => new()
        {
            ColorIdentity = ["U"],
            IsBanned = false,
            IsSingletonExempt = true
        };
    }

    [Fact]
    public void Init_UnavailableCatalog_RejectsSealingCap()
    {
        var source = new RulesetSource { Current = null };
        var constraints = new AgentConstraints { GameChangerCap = 0 };

        var missing = Initialize(source, Deck(), constraints);
        source.Unreadable = true;
        var unreadable = Initialize(source, Deck(), constraints);

        Assert.Equal(AgentErrorCode.GameChangerCapUnknown, missing.Error);
        Assert.Null(missing.Spec);
        Assert.Equal(AgentErrorCode.GameChangerCapUnknown, unreadable.Error);
        Assert.Null(unreadable.Spec);
        Assert.Equal(2, source.Reads);
    }

    [Fact]
    public void ReservePreview_CatalogDigestChanged_RejectsWithoutCharging()
    {
        AssertPreviewRejectedBeforeCharge(ChangedRulesetJson(), Digest, ChangedDigest);
    }

    private static void AssertPreviewRejectedBeforeCharge(
        string? currentCatalog, params string[] expectedDiagnosticParts)
    {
        var source = new RulesetSource();
        var deck = Deck(Card(First));
        var spec = Seal(source, deck, new AgentConstraints { GameChangerCap = 1 });
        var initial = new AgentDeckRevision
        {
            RevisionId = Guid.NewGuid(),
            DeckHash = spec.InitialDeckHash,
            Entries = deck,
            IntentRevisionId = Guid.NewGuid(),
            CreatedAt = spec.Authorization.Budget.StartedAt
        };
        var runId = spec.RunId.ToString("D");
        var root = Directory.CreateTempSubdirectory();

        try
        {
            var registrations = new ServiceCollection().AddSingleton<ICommanderRulesetProvider>(source);
            AgentValidationComposition.AddRunStore(registrations, root.FullName);
            registrations.AddSingleton<IAgentRunRootProbe>(new LocalRunRootProbe());
            registrations.AddSingleton<TimeProvider>(new RunClock(spec.Authorization.Budget.StartedAt));

            using var services = registrations.BuildServiceProvider();
            var store = services.GetRequiredService<AgentRunStore>();
            Assert.Null(store.Create(spec, initial).Error);
            var before = Assert.IsType<AgentRunState>(store.Open(runId).Value);

            source.Current = currentCatalog;
            var rejected = store.ReservePreview(runId, initial.RevisionId, Names());

            Assert.Equal(AgentErrorCode.GameChangerCapUnknown, rejected.Error);
            Assert.Null(rejected.Value);
            var diagnostic = Assert.IsType<string>(rejected.Diagnostic);
            foreach (var part in expectedDiagnosticParts)
            {
                Assert.Contains(part, diagnostic);
            }

            var after = Assert.IsType<AgentRunState>(store.Open(runId).Value);
            Assert.Equal(before.GetChargedCost(), after.GetChargedCost());
            Assert.Empty(after.Reservations);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    private sealed class LocalRunRootProbe : IAgentRunRootProbe
    {
        public AgentRunRootVolume GetVolume(string fullPath) => AgentRunRootVolume.LocalFixedNtfs;
    }

    private sealed class RunClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    [Fact]
    public async Task Validate_GameChangerCommander_CountsTowardCap()
    {
        var names = Names();
        names[AgentGameChangerTests.Commander] = Tergrid;
        var source = new RulesetSource();
        var deck = Deck();
        var spec = Seal(source, deck, new AgentConstraints { GameChangerCap = 0 });

        var result = await Validate(source, spec, deck, names);

        var cap = Cap(result);
        Assert.Equal(AgentGameChangerCapStatus.Fail, cap.Status);
        Assert.Equal(1L, cap.GameChangerQuantity);
        var offender = Assert.Single(cap.Offenders);
        Assert.Equal(AgentGameChangerTests.Commander, offender.CardId);
        Assert.Equal(1L, offender.Quantity);
    }

    /// <summary>Initialization rejects an unusable date, a missing list, or a blank name.</summary>
    [Fact]
    public void Init_UnusableGameChangerList_RejectsSealingCap()
    {
        string[] malformed =
        [
            RulesetJson(default),
            RulesetJson(EffectiveDate, json => json["gameChangers"] = null),
            RulesetJson(EffectiveDate, json => json["gameChangers"]![0]!["name"] = " ")
        ];
        var deck = Deck();
        var constraints = new AgentConstraints { GameChangerCap = 0 };

        Assert.All(malformed, catalog =>
        {
            var result = Initialize(new RulesetSource { Current = catalog }, deck, constraints);

            Assert.Equal(AgentErrorCode.GameChangerCapUnknown, result.Error);
            Assert.Null(result.Spec);
        });
    }
}
