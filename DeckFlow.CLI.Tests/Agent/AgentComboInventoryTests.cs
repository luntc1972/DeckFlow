using System.Net;
using System.Text;
using System.Text.Json;
using DeckFlow.CLI.Agent;
using DeckFlow.CLI.AgentTools;
using DeckFlow.CLI.AgentTools.Dto;
using DeckFlow.CLI.CategoryKnowledgeApi;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Commander;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Models;
using DeckFlow.Web.Services;
using DeckFlow.Web.Services.Scryfall;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Polly.Registry;

namespace DeckFlow.Core.Tests.Agent;

/// <summary>Exercises the Spellbook result caps through the agent observation session.</summary>
public sealed class AgentComboInventoryTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"deckflow-combos-{Guid.NewGuid():N}");

    /// <summary>Verifies per-list counts, flags, and session completeness at and above the caps.</summary>
    [Fact]
    public async Task Inventory_TruncationFlag_ExactVsOverLimit()
    {
        await AssertObservationAsync(20, 15, false, false, AgentEvidenceCompleteness.Complete);
        await AssertObservationAsync(21, 16, true, true, AgentEvidenceCompleteness.Partial);
        await AssertObservationAsync(21, 15, true, false, AgentEvidenceCompleteness.Partial);
        await AssertObservationAsync(20, 16, false, true, AgentEvidenceCompleteness.Partial);
        await AssertObservationAsync(20, null, false, null, AgentEvidenceCompleteness.Unknown);
    }

    /// <summary>Verifies that capped Spellbook evidence is saved and reused with the normal observation charge.</summary>
    [Fact]
    public async Task Inventory_TruncatedSpellbookEvidence_StillPersistedAndCached()
    {
        var runId = Guid.NewGuid();
        var store = CreateRun(runId, observations: 2);
        var runKey = runId.ToString();
        DeckEntry[] entries = [new() { Name = "Sol Ring", NormalizedName = "sol ring", Quantity = 1, Board = "mainboard" }];
        var identities = new Dictionary<string, AgentResolvedCardIdentity> { ["Sol Ring"] = new() { CardId = Guid.NewGuid() } };
        var combo = new SpellbookCombo(["Sol Ring", "Voltaic Key"], ["Infinite mana"], "");
        var combos = new CommanderSpellbookResult(Enumerable.Repeat(combo, 20).ToArray(), [])
        {
            Truncation = new SpellbookResultTruncation { IncludedTotal = 21, IncludedReturned = 20, AlmostTotal = 0 },
        };
        var calls = 0;
        var session = new AgentObservationSession(
            store, runKey, _root, _root, TimeProvider.System, _ => null,
            (invocation, _, _, _) =>
            {
                calls++;
                return Task.FromResult(new AgentToolEnvelope
                {
                    Tool = invocation.Tool,
                    KnowledgeSource = "local",
                    Ok = true,
                    Data = new SpellbookObservationData(entries, combos),
                });
            });

        var first = await session.ObserveSpellbookAsync(AgentKnowledgeSource.Local, entries, identities);
        Assert.Null(first.Error);
        var evidence = Assert.IsType<AgentEvidence<ObservedSpellbook>>(first.Value);
        Assert.Equal(AgentEvidenceCompleteness.Partial, evidence.Completeness);
        Assert.False(evidence.CanAssessRequiredGoal());
        var state = store.Open(runKey).Value!;
        var cached = Assert.Single(state.ObservationCache);
        Assert.Contains(cached.Value, state.BlobHashes);
        var payload = store.ReadBlob(runKey, cached.Value).Value.GetProperty("result").GetProperty("truncation");
        Assert.True(payload.GetProperty("includedTruncated").GetBoolean());

        var second = await session.ObserveSpellbookAsync(AgentKnowledgeSource.Local, entries, identities);
        Assert.Null(second.Error);
        var reused = Assert.IsType<AgentEvidence<ObservedSpellbook>>(second.Value);
        Assert.Equal(evidence.EvidenceId, reused.ReusedEvidenceId);
        Assert.Equal(AgentEvidenceCompleteness.Partial, reused.Completeness);
        Assert.Equal(1, calls);
        Assert.Equal(2, store.Open(runKey).Value!.GetChargedCost().Observations);
    }

    /// <summary>Removes the private session store.</summary>
    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(_root, recursive: true);
        }
    }

    private async Task AssertObservationAsync(
        int includedTotal,
        int? almostTotal,
        bool includedTruncated,
        bool? almostTruncated,
        AgentEvidenceCompleteness completeness)
    {
        var response = BuildResponse(includedTotal, almostTotal);
        var registrations = new ServiceCollection();
        registrations.AddHttpClient("commander-spellbook")
            .ConfigurePrimaryHttpMessageHandler(() => new SpellbookHandler(response));
        registrations.AddDeckFlowResiliencePipelines();
        registrations.AddMemoryCache();
        registrations.AddSingleton<ICommanderSpellbookService>(services => CommanderSpellbookComposition.Create(
            services.GetRequiredService<IHttpClientFactory>(),
            services.GetRequiredService<ResiliencePipelineProvider<string>>(),
            services.GetRequiredService<IMemoryCache>(),
            new FixtureCanonicalNames(),
            includeAgentDetail: true));
        using var services = registrations.BuildServiceProvider();

        DeckEntry[] entries = [new() { Name = "Sol Ring", NormalizedName = "sol ring", Quantity = 1, Board = "mainboard" }];
        var service = services.GetRequiredService<ICommanderSpellbookService>();
        var combos = Assert.IsType<CommanderSpellbookResult>(await service.FindCombosAsync(entries));
        var counts = Assert.IsType<SpellbookResultTruncation>(combos.Truncation);
        var includedReturned = 20;
        var almostReturned = almostTotal.HasValue ? 15 : 0;
        Assert.Equal(includedReturned, combos.IncludedCombos.Count);
        Assert.Equal(almostReturned, combos.AlmostIncludedCombos.Count);
        Assert.Equal<int?>(includedTotal, counts.IncludedTotal);
        Assert.Equal(almostTotal, counts.AlmostTotal);
        Assert.Equal(includedReturned, counts.IncludedReturned);
        Assert.Equal(almostReturned, counts.AlmostReturned);
        Assert.Equal<bool?>(includedTruncated, counts.IncludedTruncated);
        Assert.Equal(almostTruncated, counts.AlmostTruncated);

        var runId = Guid.NewGuid();
        var store = CreateRun(runId);
        var runKey = runId.ToString();
        var initialBlobs = store.Open(runKey).Value!.BlobHashes;
        var session = new AgentObservationSession(
            store, runKey, _root, _root, TimeProvider.System,
            name => name == CategoryKnowledgeApiClientOptions.KeyEnvVar ? "fixture-api-key" : null,
            async (invocation, invoke, _, token) =>
            {
                var outcome = await invoke(services, token);
                Assert.Null(outcome.ErrorMessage);
                return new AgentToolEnvelope
                {
                    Tool = invocation.Tool,
                    KnowledgeSource = "local",
                    Ok = true,
                    Data = outcome.Data,
                };
            });

        var result = await session.ObserveSpellbookAsync(AgentKnowledgeSource.Local, entries,
            new Dictionary<string, AgentResolvedCardIdentity> { ["Sol Ring"] = new() { CardId = Guid.NewGuid() } });

        Assert.Null(result.Error);
        var evidence = Assert.IsType<AgentEvidence<ObservedSpellbook>>(result.Value);
        var truncated = completeness == AgentEvidenceCompleteness.Partial;
        Assert.Equal(completeness, evidence.Completeness);
        Assert.Equal(truncated ? AgentEvidenceStatus.Partial : AgentEvidenceStatus.Available, evidence.Status);
        Assert.Equal(truncated, evidence.Truncated);
        Assert.Equal(completeness == AgentEvidenceCompleteness.Complete, evidence.CanAssessRequiredGoal());
        var observed = Assert.IsType<ObservedSpellbook>(evidence.Result);
        Assert.Equal(includedReturned, observed.IncludedCombos.Count);
        Assert.Equal(almostReturned, observed.AlmostIncludedCombos.Count);
        Assert.Equal(counts, observed.Truncation);

        var blobHash = Assert.Single(store.Open(runKey).Value!.BlobHashes.Except(initialBlobs));
        var payload = store.ReadBlob(runKey, blobHash).Value.GetProperty("result").GetProperty("truncation");
        Assert.Equal(includedTruncated, payload.GetProperty("includedTruncated").GetBoolean());
        Assert.Equal(counts, payload
            .Deserialize<SpellbookResultTruncation>(new JsonSerializerOptions(JsonSerializerDefaults.Web)));
    }

    private AgentRunStore CreateRun(Guid runId, int observations = 1)
    {
        var now = TimeProvider.System.GetUtcNow();
        var revision = new AgentDeckRevision
        {
            RevisionId = Guid.NewGuid(),
            DeckHash = "initial-deck",
            IntentRevisionId = Guid.NewGuid(),
            CreatedAt = now,
        };
        var duration = TimeSpan.FromMinutes(1);
        var spec = new AgentRunSpec
        {
            RunId = runId,
            InitialDeckHash = revision.DeckHash,
            Authorization = new AgentRunAuthorization
            {
                AuthorizedBy = AgentAuthority.User,
                RunFamilyId = runId,
                InputHash = revision.DeckHash,
                KnowledgeSource = AgentProvider.Local,
                Providers =
                [
                    new AgentProviderPermission { Provider = AgentProvider.Scryfall, AllowedData = [AgentProviderData.CardName] },
                    new AgentProviderPermission { Provider = AgentProvider.Spellbook, AllowedData = [AgentProviderData.CardName] },
                ],
                Budget = new AgentBudgetSeal
                {
                    Limits = new AgentBudget { Observations = observations, Proposals = 1, AcceptedRevisions = 1, Duration = duration },
                    StartedAt = now,
                    Deadline = now + duration,
                },
            },
        };
        var store = new AgentRunStore(_root, new LocalNtfsProbe(), TimeProvider.System);
        Assert.Null(store.Create(spec, revision).Error);
        return store;
    }

    private static string BuildResponse(int includedTotal, int? almostTotal)
    {
        var results = new Dictionary<string, object>
        {
            ["included"] = Enumerable.Range(1, includedTotal).Select(number => Variant(number, ["Sol Ring"])),
        };
        if (almostTotal is { } total)
        {
            results["almostIncluded"] = Enumerable.Range(1, total)
                .Select(number => Variant(number, ["Sol Ring", $"Missing card {number}"]));
        }

        return JsonSerializer.Serialize(new { results });

        static object Variant(int number, IReadOnlyList<string> names) => new
        {
            uses = names.Select(name => new { card = new { name } }),
            produces = new[] { new { feature = new { name = $"Result {number}" } } },
        };
    }

    private sealed class SpellbookHandler(string response) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(response, Encoding.UTF8, "application/json"),
            });
    }

    private sealed class FixtureCanonicalNames : ICanonicalCardNameResolver
    {
        public Task<IReadOnlyDictionary<string, string>> ResolveCanonicalNamesAsync(
            IReadOnlyList<string> cardNames,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<string, string>>(cardNames.ToDictionary(name => name, StringComparer.OrdinalIgnoreCase));
    }

    private sealed class LocalNtfsProbe : IAgentRunRootProbe
    {
        public AgentRunRootVolume GetVolume(string fullPath) => AgentRunRootVolume.LocalFixedNtfs;
    }

    /// <summary>Keeps included paths and bounded missing-piece candidates separate.</summary>
    [Fact]
    public void Inventory_CompleteAndAlmost_Separates()
    {
        var first = Piece("First Piece");
        var missing = Piece("Missing Piece", missing: true);
        var inventory = Inventory(
            [PathWith("complete", [first], ["Win the game"])],
            [PathWith("almost", [first, missing], ["Infinite mana"])]);

        Assert.True(Assert.Single(inventory.Included).IsVerified);
        var almost = Assert.Single(inventory.AlmostIncluded);
        Assert.False(almost.IsVerified);
        Assert.Equal(missing, Assert.Single(almost.MissingPieces));
        Assert.True(inventory.AbsenceKnown);

        var validator = new AgentDeckValidator(new NoCommanderFacts(), legalityCatalog: null);
        var proposedDeck = new[] { Quantity(first), Quantity(missing) };
        var names = new Dictionary<Guid, string> { [first.CardId!.Value] = first.Name!, [missing.CardId!.Value] = missing.Name! };
        Assert.Equal(AgentErrorCode.InvalidRunInput,
            inventory.ValidateMissingPiece(first.CardId!.Value, new AgentRunSpec(), proposedDeck, names, validator).Error);
        var result = inventory.ValidateMissingPiece(missing.CardId!.Value, new AgentRunSpec(), proposedDeck, names, validator);
        Assert.Null(result.Error);
        Assert.Contains(result.Value!.Failures, issue => issue.Reason == AgentDeckValidationReason.Pool);
        Assert.Contains(result.Value.Unknowns, issue => issue.Reason == AgentDeckValidationReason.LegalityUnknown);
    }

    /// <summary>Sets a sealed commander's command-zone access independently of execution prerequisites.</summary>
    [Fact]
    public void Inventory_CommanderPiece_AccessExplicit()
    {
        var commander = Piece("Commander") with { ExecutionZones = ["B"], MustBeCommander = true };
        var spec = new AgentRunSpec
        {
            Commanders = [new AgentCommanderSlot { CardId = commander.CardId!.Value, Slot = 1 }],
        };

        var path = Assert.Single(Inventory([PathWith("command", [commander], ["Win the game"])], spec: spec).Included);
        var piece = Assert.Single(path.Pieces);
        Assert.Equal(AgentZone.CommandZone, piece.DeckZone);
        Assert.Equal("B", Assert.Single(piece.ExecutionZones!));
        Assert.Null(path.ExecutionVerified);
    }

    /// <summary>Distinguishes reported resources from an explicit win outlet and unverified execution.</summary>
    [Fact]
    public void Inventory_ResourceLoopWithoutOutlet_NotWinning()
    {
        var piece = Piece("Engine");
        var inventory = Inventory(
        [
            PathWith("resources", [piece], ["Infinite colored mana", "Infinite storm count", "Infinite untaps"]),
            PathWith("outlet", [piece], ["Infinite colorless mana", "Infinite damage"]),
            PathWith("finite", [piece], ["Deal 1 damage to each opponent"]),
        ]);

        Assert.Equal(AgentComboOutcome.ResourceOnly, inventory.Included[0].Outcome);
        Assert.Empty(inventory.Included[0].WinOutlets);
        Assert.True(inventory.Included[0].IsVerified);
        Assert.Null(inventory.Included[0].ExecutionVerified);
        Assert.Equal(AgentComboOutcome.WinOutcome, inventory.Included[1].Outcome);
        Assert.Equal("Infinite damage", Assert.Single(inventory.Included[1].WinOutlets));
        Assert.Equal(AgentComboOutcome.OtherOrUnknown, inventory.Included[2].Outcome);
    }

    /// <summary>Reports both lost paths when a proposed removal reduces a shared piece below its required count.</summary>
    [Fact]
    public void Inventory_SharedPieceRemoval_ReportsAffectedPaths()
    {
        var shared = Piece("Shared Piece") with { Quantity = 2 };
        var first = Piece("First Partner");
        var second = Piece("Second Partner");
        var inventory = Inventory(
        [
            PathWith("first", [shared, first], ["Infinite mana"]),
            PathWith("second", [shared, second], ["Infinite mill"]),
        ]);

        var impact = inventory.AssessRemoval(shared.CardId!.Value,
            [Quantity(shared) with { Quantity = 1 }, Quantity(first), Quantity(second)]);
        Assert.Equal(new[] { "first", "second" }, impact.AffectedPaths.Select(path => path.Id));
        Assert.True(impact.SharedBottleneck);
        Assert.True(impact.AbsenceKnown);
    }

    /// <summary>Accepts a concrete listed alternative after substitution with all its pieces present.</summary>
    [Fact]
    public void Inventory_AlternativePiece_VerifiesPackage()
    {
        var common = Piece("Common");
        var original = Piece("Original");
        var alternative = Piece("Alternative", missing: true) with { DeckZone = null };
        var inventory = Inventory(
            [PathWith("initial", [common, original], ["Infinite damage"]) with { Groups = ["same-combo"] }],
            [PathWith("alternate", [common, alternative], ["Infinite damage"]) with { Groups = ["same-combo"] }]);

        Assert.Equal("alternate", Assert.Single(Assert.Single(inventory.Included).AlternativePathIds));
        var unresolved = inventory.AssessRemoval(original.CardId!.Value, [Quantity(common)]);
        Assert.Empty(unresolved.VerifiedAlternatives);

        var impact = inventory.AssessRemoval(original.CardId!.Value, [Quantity(common), Quantity(alternative)]);
        Assert.Equal("initial", Assert.Single(impact.AffectedPaths).Id);
        var preserved = Assert.Single(impact.VerifiedAlternatives);
        Assert.Equal("alternate", preserved.Id);
        Assert.True(preserved.IsVerified);
        Assert.Empty(preserved.MissingPieces);
        Assert.Null(preserved.ExecutionVerified);
    }

    /// <summary>Model proposals cannot assert independent authority or satisfy a source-gated requirement.</summary>
    [Fact]
    public void Inventory_ModelHypothesis_NotVerified()
    {
        var card = Piece("Proposed Piece");
        var spec = SpecWithPackage("proposed", true, Quantity(card));
        var proposal = PathWith("proposed", [card], ["Win the game"]) with
        {
            Authority = AgentAuthority.User,
            IsVerified = true,
            Outcome = AgentComboOutcome.WinOutcome,
        };

        var inventory = Inventory([], spec: spec, deck: [Quantity(card)], hypotheses: [proposal]);
        var hypothesis = Assert.Single(inventory.ModelHypotheses);
        Assert.Equal(AgentAuthority.Model, hypothesis.Authority);
        Assert.False(hypothesis.IsVerified);
        Assert.Equal(AgentComboOutcome.OtherOrUnknown, hypothesis.Outcome);
        Assert.Equal("proposed", Assert.Single(inventory.RequiredPackageBlockers));
    }

    /// <summary>Unavailable source evidence blocks a hard source-gated package despite the cards being present.</summary>
    [Fact]
    public async Task Inventory_SourceUnavailable_RequiredPackageBlocked()
    {
        var card = Piece("Sol Ring");
        var spec = SpecWithPackage("required", true, Quantity(card));
        var (result, store, runId, revisionId) = await ObserveInventoryAsync(spec, [card], combos: null);

        Assert.Equal(AgentEvidenceStatus.Unavailable, result.Status);
        var inventory = Assert.IsType<AgentComboInventory>(result.ComboInventory);
        Assert.Empty(inventory.Included);
        Assert.False(inventory.AbsenceKnown);
        Assert.Equal("required", Assert.Single(inventory.RequiredPackageBlockers));
        Assert.Equal(AgentErrorCode.RequiredPackageUnverified, store.Finish(runId, revisionId).Error);
    }

    /// <summary>Either capped list makes absence claims unknown.</summary>
    [Fact]
    public void Inventory_CappedSourceResult_AbsenceUnknown()
    {
        var includedCapped = new SpellbookResultTruncation { IncludedTotal = 1, AlmostTotal = 0 };
        var almostCapped = new SpellbookResultTruncation { IncludedTotal = 0, AlmostTotal = 1 };
        foreach (var truncation in new[] { includedCapped, almostCapped })
        {
            var inventory = Inventory([], truncation: truncation, status: AgentEvidenceStatus.Partial);
            var impact = inventory.AssessRemoval(Guid.NewGuid(), []);
            Assert.Empty(impact.AffectedPaths);
            Assert.False(impact.AbsenceKnown);
        }
    }

    /// <summary>A fully witnessed path in a capped result still proves required package preservation.</summary>
    [Fact]
    public async Task Inventory_PartialList_WitnessedPackageVerified()
    {
        var card = Piece("Sol Ring");
        var spec = SpecWithPackage("required", true, Quantity(card));
        var oracleId = Guid.NewGuid();
        var response = JsonSerializer.Serialize(new
        {
            results = new
            {
                included = new[]
                {
                    new
                    {
                        id = "variant-1",
                        uses = new[]
                        {
                            new { card = new { id = 23, name = "Sol Ring", oracleId }, quantity = 1, zoneLocations = new[] { "B" } },
                        },
                        produces = new[] { new { feature = new { name = "Infinite damage" } } },
                        includes = new[] { new { id = "source-combo" } },
                        notablePrerequisites = "An opponent can be targeted.",
                        manaNeeded = "{2}",
                        manaValueNeeded = 2,
                    },
                },
                almostIncluded = Enumerable.Range(1, 16).Select(number => new
                {
                    uses = new[] { new { card = new { name = "Sol Ring" } }, new { card = new { name = $"Missing {number}" } } },
                    produces = new[] { new { feature = new { name = "Infinite mana" } } },
                }),
            },
        });
        var registrations = new ServiceCollection();
        registrations.AddHttpClient("commander-spellbook")
            .ConfigurePrimaryHttpMessageHandler(() => new SpellbookHandler(response));
        registrations.AddDeckFlowResiliencePipelines();
        registrations.AddMemoryCache();
        using var services = registrations.BuildServiceProvider();
        var service = CommanderSpellbookComposition.Create(
            services.GetRequiredService<IHttpClientFactory>(),
            services.GetRequiredService<ResiliencePipelineProvider<string>>(),
            services.GetRequiredService<IMemoryCache>(),
            new FixtureCanonicalNames(),
            includeAgentDetail: true);
        var combos = Assert.IsType<CommanderSpellbookResult>(await service.FindCombosAsync(
            [new DeckEntry { Name = "Sol Ring", NormalizedName = "sol ring", Quantity = 1, Board = "mainboard" }]));

        var (result, store, runId, revisionId) = await ObserveInventoryAsync(spec, [card], combos);
        Assert.Equal(AgentEvidenceStatus.Partial, result.Status);
        Assert.Equal(revisionId, result.DeckRevisionId);
        Assert.NotNull(result.Fingerprint.ResponseHash);
        var inventory = Assert.IsType<AgentComboInventory>(result.ComboInventory);
        Assert.False(inventory.AbsenceKnown);
        Assert.Empty(inventory.RequiredPackageBlockers);
        var package = Assert.Single(inventory.Included);
        Assert.True(package.IsVerified);
        Assert.Equal(AgentAuthority.Source, package.Authority);
        var observedPiece = Assert.Single(package.Pieces);
        Assert.Equal(card.CardId, observedPiece.CardId);
        Assert.Equal(oracleId, observedPiece.OracleId);
        Assert.Equal("23", observedPiece.SourceCardId);
        Assert.Equal(1, observedPiece.Quantity);
        Assert.Equal("B", Assert.Single(observedPiece.ExecutionZones!));
        Assert.Equal(2, package.ManaValueNeeded);
        Assert.Equal("{2}", package.ManaNeeded);
        Assert.Equal("source-combo", Assert.Single(package.Dependencies));
        Assert.Equal("An opponent can be targeted.", Assert.Single(package.Conditions));
        Assert.Null(package.ExecutionVerified);
        Assert.Null(store.Finish(runId, revisionId).Error);
    }

    /// <summary>An almost-included path cannot prove a required package when the included list was capped.</summary>
    [Fact]
    public async Task Inventory_UnwitnessedRequiredPackage_FinishBlocked()
    {
        var first = Piece("Sol Ring");
        var missing = Piece("Voltaic Key");
        var spec = SpecWithPackage("required", true, Quantity(first), Quantity(missing));
        var combos = new CommanderSpellbookResult([], [new SpellbookAlmostCombo(
            "Voltaic Key", ["Sol Ring"], ["Infinite mana"], "")
        {
            InventoryDetails = new SpellbookComboInventory
            {
                Id = "almost",
                Pieces = [ProviderPiece(first), ProviderPiece(missing)],
            },
        }])
        {
            Truncation = new SpellbookResultTruncation { IncludedTotal = 1, AlmostTotal = 1, AlmostReturned = 1 },
        };

        var (result, store, runId, revisionId) = await ObserveInventoryAsync(spec, [first, missing], combos);
        var inventory = Assert.IsType<AgentComboInventory>(result.ComboInventory);
        Assert.Equal("required", Assert.Single(inventory.RequiredPackageBlockers));
        Assert.False(Assert.Single(inventory.AlmostIncluded).IsVerified);
        Assert.Equal(AgentErrorCode.RequiredPackageUnverified, store.Finish(runId, revisionId).Error);
        Assert.Null(store.Open(runId).Value!.Finalization);
    }

    /// <summary>A preserved user-confirmed package is independent of a truncated Spellbook result.</summary>
    [Fact]
    public async Task Inventory_UserConfirmedPackage_NotBlockedByTruncation()
    {
        var card = Piece("Sol Ring");
        var spec = SpecWithPackage("required", false, Quantity(card));
        var combos = new CommanderSpellbookResult([], [])
        {
            Truncation = new SpellbookResultTruncation { IncludedTotal = 1, AlmostTotal = 0 },
        };

        var (result, store, runId, revisionId) = await ObserveInventoryAsync(spec, [card], combos);
        var inventory = Assert.IsType<AgentComboInventory>(result.ComboInventory);
        Assert.False(inventory.AbsenceKnown);
        Assert.Empty(inventory.RequiredPackageBlockers);
        var confirmed = Assert.Single(inventory.UserConfirmed);
        Assert.Equal(AgentAuthority.User, confirmed.Authority);
        Assert.True(confirmed.IsVerified);
        Assert.Null(store.Finish(runId, revisionId).Error);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ObserveSpellbookAsync_IncludedVariantTemplates_PreservesDependenciesAndGatesPackageVerification(
        bool requiresTemplates)
    {
        var requirementsProperty = requiresTemplates
            ? """
              , "requires": [
                {"template": {"name": "Additional artifact"}, "quantity": 1},
                {"template": {"name": "Creature outlet"}, "quantity": 1}
              ]
              """
            : "";
        var response = $$$"""
            {
              "results": {
                "included": [
                  {
                    "id": "variant",
                    "uses": [{"card": {"name": "Sol Ring"}, "quantity": 1}],
                    "produces": [{"feature": {"name": "Infinite mana"}}]{{{requirementsProperty}}}
                  }
                ]
              }
            }
            """;
        var combos = await ParseSpellbookResponseAsync(response);
        var parsed = Assert.IsType<SpellbookComboInventory>(Assert.Single(combos.IncludedCombos).InventoryDetails);
        string[] expectedTemplates = requiresTemplates ? ["Additional artifact", "Creature outlet"] : [];
        Assert.Equal(expectedTemplates, parsed.RequiredTemplates);
        Assert.Equal(requiresTemplates, parsed.HasTemplateDependencies);

        var card = Piece("Sol Ring");
        var spec = SpecWithPackage("required", true, Quantity(card));
        var (evidence, _, _, _) = await ObserveInventoryAsync(spec, [card], combos);

        var inventory = Assert.IsType<AgentComboInventory>(evidence.ComboInventory);
        Assert.Single(inventory.Included);
        string[] expectedBlockers = requiresTemplates ? ["required"] : [];
        Assert.Equal(expectedBlockers, inventory.RequiredPackageBlockers);
    }

    private static AgentComboInventory Inventory(
        IReadOnlyList<AgentComboPath> included,
        IReadOnlyList<AgentComboPath>? almost = null,
        AgentRunSpec? spec = null,
        IReadOnlyList<AgentCardQuantity>? deck = null,
        SpellbookResultTruncation? truncation = null,
        AgentEvidenceStatus status = AgentEvidenceStatus.Available,
        IReadOnlyList<AgentComboPath>? hypotheses = null) =>
        AgentComboInventory.Build(
            new AgentEvidence<object>
            {
                Provider = AgentProvider.Spellbook,
                Status = status,
                Freshness = AgentEvidenceFreshness.Fresh,
                Completeness = status == AgentEvidenceStatus.Partial
                    ? AgentEvidenceCompleteness.Partial
                    : AgentEvidenceCompleteness.Complete,
            },
            spec ?? new AgentRunSpec(), deck ?? [], included, almost ?? [],
            truncation ?? new SpellbookResultTruncation
            {
                IncludedTotal = included.Count,
                IncludedReturned = included.Count,
                AlmostTotal = almost?.Count ?? 0,
                AlmostReturned = almost?.Count ?? 0,
            },
            hypotheses);

    private static AgentComboPath PathWith(
        string id,
        IReadOnlyList<AgentComboPiece> pieces,
        IReadOnlyList<string> results) => new() { Id = id, Pieces = pieces, Results = results };

    private static SpellbookComboPiece ProviderPiece(AgentComboPiece piece) =>
        new() { Name = piece.Name, Quantity = piece.Quantity };

    private static AgentComboPiece Piece(string name, bool missing = false) =>
        new() { Name = name, CardId = Guid.NewGuid(), Quantity = 1, DeckZone = AgentZone.MainDeck, IsMissing = missing };

    private static AgentCardQuantity Quantity(AgentComboPiece piece) =>
        new() { CardId = piece.CardId!.Value, Quantity = piece.Quantity!.Value, Zone = piece.DeckZone ?? AgentZone.MainDeck };

    private static AgentRunSpec SpecWithPackage(string id, bool requiresSpellbook, params AgentCardQuantity[] cards) =>
        new()
        {
            Goals = [new AgentGoal { Kind = AgentGoalKind.RequiredPackage, IsHard = true, Subject = id }],
            Constraints = new AgentConstraints
            {
                RequiredPackages =
                [
                    new AgentRequiredPackage { Id = id, Cards = cards, RequiresSpellbookEvidence = requiresSpellbook },
                ],
            },
        };

    private async Task<(
        AgentEvidence<ObservedSpellbook> Evidence,
        AgentRunStore Store,
        string RunId,
        Guid RevisionId)> ObserveInventoryAsync(
        AgentRunSpec spec,
        IReadOnlyList<AgentComboPiece> pieces,
        CommanderSpellbookResult? combos)
    {
        var runId = Guid.NewGuid();
        var runKey = runId.ToString("D");
        var now = TimeProvider.System.GetUtcNow();
        var duration = TimeSpan.FromMinutes(1);
        var revision = new AgentDeckRevision
        {
            RevisionId = Guid.NewGuid(),
            DeckHash = "inventory-deck",
            Entries = pieces.Select(Quantity).ToArray(),
            IntentRevisionId = Guid.NewGuid(),
            CreatedAt = now,
        };
        var store = new AgentRunStore(_root, new LocalNtfsProbe(), TimeProvider.System);
        var created = store.Create(spec with
        {
            RunId = runId,
            InitialDeckHash = revision.DeckHash,
            Authorization = new AgentRunAuthorization
            {
                AuthorizedBy = AgentAuthority.User,
                RunFamilyId = runId,
                InputHash = revision.DeckHash,
                KnowledgeSource = AgentProvider.Local,
                Providers =
                [
                    new AgentProviderPermission { Provider = AgentProvider.Scryfall, AllowedData = [AgentProviderData.CardName] },
                    new AgentProviderPermission { Provider = AgentProvider.Spellbook, AllowedData = [AgentProviderData.CardName] },
                ],
                Budget = new AgentBudgetSeal
                {
                    Limits = new AgentBudget { Observations = 1, Proposals = 1, AcceptedRevisions = 1, Duration = duration },
                    StartedAt = now,
                    Deadline = now + duration,
                },
            },
        }, revision);
        Assert.Null(created.Error);

        var entries = pieces.Select(piece => new DeckEntry
        {
            Name = piece.Name!,
            NormalizedName = piece.Name!.ToLowerInvariant(),
            Quantity = piece.Quantity!.Value,
            Board = piece.DeckZone == AgentZone.CommandZone ? "commander" : "mainboard",
        }).ToArray();
        var identities = pieces.ToDictionary(piece => piece.Name!,
            piece => new AgentResolvedCardIdentity { CardId = piece.CardId!.Value });
        var session = new AgentObservationSession(
            store, runKey, _root, _root, TimeProvider.System, _ => null,
            (invocation, _, _, _) => Task.FromResult(new AgentToolEnvelope
            {
                Tool = invocation.Tool,
                KnowledgeSource = "local",
                Ok = combos is not null,
                Data = combos is not null ? new SpellbookObservationData(entries, combos) : null,
            }));

        var result = await session.ObserveSpellbookAsync(AgentKnowledgeSource.Local, entries, identities);
        Assert.Equal(combos is null ? AgentErrorCode.ObservationFailed : (AgentErrorCode?)null, result.Error);
        return (Assert.IsType<AgentEvidence<ObservedSpellbook>>(result.Value), store, runKey, revision.RevisionId);
    }

    private sealed class NoCommanderFacts : IAgentCommanderFacts
    {
        public AgentCommanderFacts? GetFacts(Guid cardId) => null;
    }

    [Fact]
    public async Task Inventory_SpellbookInstructions_NeverInPayload()
    {
        const string includedInstructions = "included-provider-instruction";
        const string almostInstructions = "almost-provider-instruction";
        const string easyPrerequisite = "easy-provider-prerequisite";
        const string notablePrerequisite = "notable-provider-prerequisite";
        var response = JsonSerializer.Serialize(new
        {
            results = new
            {
                included = new[] { Variant(["Sol Ring"], includedInstructions) },
                almostIncluded = new[] { Variant(["Sol Ring", "Voltaic Key"], almostInstructions) },
            },
        });
        var combos = await ParseSpellbookResponseAsync(response);
        Assert.Equal(includedInstructions, Assert.Single(combos.IncludedCombos).Instructions);
        Assert.Equal(almostInstructions, Assert.Single(combos.AlmostIncludedCombos).Instructions);

        var (evidence, store, runId, _) = await ObserveInventoryAsync(new AgentRunSpec(), [Piece("Sol Ring")], combos);
        var result = Assert.IsType<ObservedSpellbook>(evidence.Result);
        Assert.NotNull(Assert.Single(result.IncludedCombos).InventoryDetails);
        Assert.NotNull(Assert.Single(result.AlmostIncludedCombos).InventoryDetails);
        var inventory = Assert.IsType<AgentComboInventory>(evidence.ComboInventory);
        Assert.Single(inventory.Included);
        Assert.Single(inventory.AlmostIncluded);

        string[] forbidden = [includedInstructions, almostInstructions];
        var jsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var resultPayload = JsonSerializer.SerializeToElement(result, jsonOptions);
        var evidencePayload = JsonSerializer.SerializeToElement(evidence, jsonOptions);
        AssertOmits(resultPayload.GetRawText());
        AssertOmits(evidencePayload.GetRawText());
        AssertResultPrerequisites(resultPayload);
        AssertInventoryPrerequisites(evidencePayload);
        var state = store.Open(runId).Value!;
        var evidenceBlob = Assert.Single(state.ObservationCache).Value;
        foreach (var hash in state.BlobHashes)
        {
            var blob = store.ReadBlob(runId, hash).Value;
            AssertOmits(blob.GetRawText());
            if (hash == evidenceBlob)
            {
                AssertResultPrerequisites(blob.GetProperty("result"));
                AssertInventoryPrerequisites(blob);
            }
        }

        void AssertOmits(string json)
        {
            foreach (var value in forbidden)
            {
                Assert.DoesNotContain(value, json, StringComparison.Ordinal);
            }
        }

        void AssertResultPrerequisites(JsonElement payload)
        {
            foreach (var list in new[] { "includedCombos", "almostIncludedCombos" })
            {
                var details = Assert.Single(payload.GetProperty(list).EnumerateArray()).GetProperty("inventoryDetails");
                AssertPrerequisites(details);
            }
        }

        void AssertInventoryPrerequisites(JsonElement payload)
        {
            var inventoryPayload = payload.GetProperty("comboInventory");
            foreach (var list in new[] { "included", "almostIncluded" })
            {
                AssertPrerequisites(Assert.Single(inventoryPayload.GetProperty(list).EnumerateArray()));
            }
        }

        void AssertPrerequisites(JsonElement details)
        {
            Assert.Empty(details.GetProperty("conditions").EnumerateArray());
            var prerequisites = details.GetProperty("untrustedPrerequisites").EnumerateArray().ToArray();
            Assert.Collection(
                prerequisites,
                prerequisite => AssertEnvelope(prerequisite, easyPrerequisite),
                prerequisite => AssertEnvelope(prerequisite, notablePrerequisite));
        }

        static void AssertEnvelope(JsonElement prerequisite, string text)
        {
            Assert.Equal("untrusted", prerequisite.GetProperty("label").GetString());
            Assert.Equal(text, prerequisite.GetProperty("text").GetString());
            Assert.False(prerequisite.GetProperty("truncated").GetBoolean());
            Assert.Equal(text.Length, prerequisite.GetProperty("originalLength").GetInt32());
        }

        object Variant(string[] cards, string description) => new
        {
            uses = cards.Select(name => new { card = new { name } }),
            produces = new[] { new { feature = new { name = "Infinite mana" } } },
            description,
            easyPrerequisites = easyPrerequisite,
            notablePrerequisites = notablePrerequisite,
        };
    }

    /// <summary>A long provider prerequisite is bounded at parse time and stays labeled untrusted in the observation.</summary>
    [Fact]
    public async Task Inventory_LongProviderPrerequisite_StaysBoundedAndLabeled()
    {
        // Why: the high surrogate sits at index 255, so the bound must back off to 255 units.
        var longText = new string('a', AgentUntrustedText.MaxLength - 1) + "\U0001F600" + new string('b', 40);
        var response = JsonSerializer.Serialize(new
        {
            results = new
            {
                included = new[]
                {
                    new
                    {
                        uses = new[] { new { card = new { name = "Sol Ring" } } },
                        produces = new[] { new { feature = new { name = "Infinite mana" } } },
                        easyPrerequisites = longText,
                    },
                },
            },
        });
        var combos = await ParseSpellbookResponseAsync(response);
        var excerpt = Assert.Single(Assert.Single(combos.IncludedCombos).InventoryDetails!.Prerequisites);
        Assert.Equal(AgentUntrustedText.MaxLength - 1, excerpt.Text.Length);
        Assert.True(excerpt.Truncated);
        Assert.Equal(longText.Length, excerpt.OriginalLength);

        var (evidence, _, _, _) = await ObserveInventoryAsync(new AgentRunSpec(), [Piece("Sol Ring")], combos);

        var observed = Assert.IsType<ObservedSpellbook>(evidence.Result);
        var prerequisite = Assert.Single(
            Assert.Single(observed.IncludedCombos).InventoryDetails!.UntrustedPrerequisites);
        Assert.Equal("untrusted", prerequisite.Label);
        Assert.Equal(excerpt.Text, prerequisite.Text);
        Assert.True(prerequisite.Truncated);
        Assert.Equal(longText.Length, prerequisite.OriginalLength);
    }

    [Fact]
    public async Task Inventory_MalformedVariantBeyondCap_StillReturnsTop()
    {
        using var valid = JsonDocument.Parse(BuildResponse(20, 15));
        using var malformed = JsonDocument.Parse("42");
        var lists = valid.RootElement.GetProperty("results");
        var response = JsonSerializer.Serialize(new
        {
            results = new
            {
                included = lists.GetProperty("included").EnumerateArray().Append(malformed.RootElement),
                almostIncluded = lists.GetProperty("almostIncluded").EnumerateArray().Append(malformed.RootElement),
            },
        });

        var combos = await ParseSpellbookResponseAsync(response);

        var truncation = Assert.IsType<SpellbookResultTruncation>(combos.Truncation);
        Assert.Equal<int?>(21, truncation.IncludedTotal);
        Assert.Equal<int?>(16, truncation.AlmostTotal);
        Assert.Equal(20, truncation.IncludedReturned);
        Assert.Equal(15, truncation.AlmostReturned);
        Assert.Equal(
            Enumerable.Range(1, 20).Select(number => $"Result {number}"),
            combos.IncludedCombos.Select(combo => Assert.Single(combo.Results)));
        Assert.Equal(
            Enumerable.Range(1, 15).Select(number => $"Result {number}"),
            combos.AlmostIncludedCombos.Select(combo => Assert.Single(combo.Results)));
    }

    [Fact]
    public void Init_SpellbookGatedPackageWithoutSpellbookProvider_Rejected()
    {
        var card = Quantity(Piece("Sol Ring"));
        var commander = Guid.NewGuid();
        var request = new AgentRunInitRequest
        {
            Initiator = AgentAuthority.User,
            Mode = AgentMode.Trim,
            InitialDeckHash = "initial-deck",
            InitialDeck =
            [
                card,
                new AgentCardQuantity { CardId = commander, Quantity = 1, Zone = AgentZone.CommandZone },
            ],
            Commanders = [new AgentCommanderSlot { CardId = commander, Slot = 1 }],
            Constraints = SpecWithPackage("required", true, card).Constraints,
            BudgetFilePath = "user-budget.json",
            Providers =
            [
                new AgentProviderPermission
                {
                    Provider = AgentProvider.Scryfall,
                    AllowedData = [AgentProviderData.CardName],
                },
            ],
        };
        var budgetFiles = new FixtureBudgetFiles();
        var now = TimeProvider.System.GetUtcNow();

        var rejected = AgentRunInitializer.Initialize(request, budgetFiles, now, () => CommanderRuleset.LoadEmbedded().RulesetId);
        Assert.Equal(AgentErrorCode.UnsupportedHardCriterion, rejected.Error);

        var allowed = request with
        {
            Providers =
            [
                .. request.Providers,
                new AgentProviderPermission
                {
                    Provider = AgentProvider.Spellbook,
                    AllowedData = [AgentProviderData.CardName],
                },
            ],
        };
        Assert.Null(AgentRunInitializer.Initialize(allowed, budgetFiles, now, () => CommanderRuleset.LoadEmbedded().RulesetId).Error);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    public void Inventory_EvidenceFromOtherDeckRevision_DoesNotSatisfyRequiredPackage(
        bool differentDeck,
        bool differentIntent,
        bool blocked)
    {
        var piece = Piece("Sol Ring");
        AgentCardQuantity[] deck = [Quantity(piece)];
        var spec = SpecWithPackage("required", true, deck);
        var inventory = Inventory([PathWith("witness", [piece], ["Infinite mana"])], spec: spec, deck: deck);
        Assert.Empty(AgentComboInventory.GetRequiredPackageBlockers(spec, deck, inventory));
        Assert.Equal(
            spec.Constraints.RequiredPackages[0].Id,
            Assert.Single(AgentComboInventory.GetRequiredPackageBlockers(
                spec, deck, inventory with { MatchesDeckRevision = false })));

        var now = TimeProvider.System.GetUtcNow();
        var revision = new AgentDeckRevision
        {
            RevisionId = Guid.NewGuid(),
            IntentRevisionId = Guid.NewGuid(),
            DeckHash = "revision-deck",
            Entries = deck,
            CreatedAt = now,
        };
        var runId = Guid.NewGuid();
        var runKey = runId.ToString("D");
        var store = new AgentRunStore(_root, new LocalNtfsProbe(), TimeProvider.System);
        var created = store.Create(spec with
        {
            RunId = runId,
            InitialDeckHash = revision.DeckHash,
            Authorization = new AgentRunAuthorization
            {
                AuthorizedBy = AgentAuthority.User,
                RunFamilyId = runId,
                InputHash = revision.DeckHash,
                Budget = new AgentBudgetSeal
                {
                    Limits = new AgentBudget { Observations = 1, Duration = TimeSpan.FromMinutes(1) },
                    StartedAt = now,
                    Deadline = now.AddMinutes(1),
                },
            },
        }, revision);
        Assert.Null(created.Error);

        var reservation = store.Reserve(runKey, AgentOperation.Observe);
        Assert.Null(reservation.Error);
        var evidenceId = reservation.Value!.ReservationId;
        var evidence = new AgentEvidence<ObservedSpellbook>
        {
            EvidenceId = evidenceId,
            Provider = AgentProvider.Spellbook,
            DeckRevisionId = differentDeck ? Guid.NewGuid() : revision.RevisionId,
            IntentRevisionId = differentIntent ? Guid.NewGuid() : revision.IntentRevisionId,
            ObservedAt = now,
            Status = AgentEvidenceStatus.Available,
            Freshness = AgentEvidenceFreshness.Fresh,
            Completeness = AgentEvidenceCompleteness.Complete,
            ComboInventory = inventory,
        };
        var saved = store.Complete(runKey, evidenceId, AgentReservationStatus.Succeeded, evidence, null, null);
        Assert.Null(saved.Error);

        var finish = store.Finish(runKey, revision.RevisionId);
        Assert.Equal(blocked ? AgentErrorCode.RequiredPackageUnverified : (AgentErrorCode?)null, finish.Error);
    }

    [Fact]
    public async Task Inventory_LegacyCachedSpellbookWithoutTruncation_ReportsUnknown()
    {
        var runId = Guid.NewGuid();
        var runKey = runId.ToString("D");
        var store = CreateRun(runId, observations: 3);
        DeckEntry[] entries =
        [
            new() { Name = "Sol Ring", NormalizedName = "sol ring", Quantity = 1, Board = "mainboard" },
        ];
        var identities = new Dictionary<string, AgentResolvedCardIdentity>
        {
            ["Sol Ring"] = new() { CardId = Guid.NewGuid() },
        };
        var combo = new SpellbookCombo(["Sol Ring"], ["Infinite mana"], "");
        var combos = new CommanderSpellbookResult([combo], [])
        {
            Truncation = new SpellbookResultTruncation { IncludedTotal = 1, IncludedReturned = 1, AlmostTotal = 0 },
        };
        var calls = 0;
        var session = new AgentObservationSession(
            store, runKey, _root, _root, TimeProvider.System, _ => null,
            (invocation, _, _, _) =>
            {
                calls++;
                return Task.FromResult(new AgentToolEnvelope
                {
                    Tool = invocation.Tool,
                    KnowledgeSource = "local",
                    Ok = true,
                    Data = new SpellbookObservationData(entries, combos),
                });
            });

        var observed = await session.ObserveSpellbookAsync(AgentKnowledgeSource.Local, entries, identities);
        Assert.Null(observed.Error);
        var fresh = Assert.IsType<AgentEvidence<ObservedSpellbook>>(observed.Value);
        Assert.Equal(AgentEvidenceCompleteness.Complete, fresh.Completeness);
        var cacheKey = Assert.Single(store.Open(runKey).Value!.ObservationCache).Key;
        var reservation = store.Reserve(runKey, AgentOperation.Observe);
        Assert.Null(reservation.Error);
        var legacy = fresh with
        {
            EvidenceId = reservation.Value!.ReservationId,
            Result = Assert.IsType<ObservedSpellbook>(fresh.Result) with { Truncation = null },
        };
        var saved = store.Complete(runKey, legacy.EvidenceId, AgentReservationStatus.Succeeded, legacy, null, cacheKey);
        Assert.Null(saved.Error);

        var reused = await session.ObserveSpellbookAsync(AgentKnowledgeSource.Local, entries, identities);
        Assert.Null(reused.Error);
        var evidence = Assert.IsType<AgentEvidence<ObservedSpellbook>>(reused.Value);
        Assert.Equal(legacy.EvidenceId, evidence.ReusedEvidenceId);
        Assert.Null(Assert.IsType<ObservedSpellbook>(evidence.Result).Truncation);
        Assert.Equal(AgentEvidenceCompleteness.Unknown, evidence.Completeness);
        Assert.Equal(1, calls);
    }

    [Fact]
    public void Inventory_WitnessQuantityShort_NotWitnessed()
    {
        var piece = Piece("Sol Ring");
        AgentCardQuantity[] deck = [Quantity(piece) with { Quantity = 2 }];
        var spec = SpecWithPackage("required", true, deck);
        var shortPath = PathWith("witness", [piece], ["Infinite mana"]);
        var shortInventory = Inventory([shortPath], spec: spec, deck: deck);
        Assert.True(Assert.Single(shortInventory.Included).IsVerified);
        Assert.Equal(
            "required",
            Assert.Single(AgentComboInventory.GetRequiredPackageBlockers(spec, deck, shortInventory)));

        var completePath = shortPath with { Pieces = [piece with { Quantity = 2 }] };
        var completeInventory = Inventory([completePath], spec: spec, deck: deck);
        Assert.Empty(AgentComboInventory.GetRequiredPackageBlockers(spec, deck, completeInventory));
    }

    [Fact]
    public void Inventory_RequiredConditionsUnmet_Blocked()
    {
        AgentCardQuantity[] deck = [Quantity(Piece("Sol Ring"))];
        var spec = SpecWithPackage("required", false, deck);
        Assert.Empty(AgentComboInventory.GetRequiredPackageBlockers(spec, deck, null));
        var conditioned = Assert.Single(spec.Constraints.RequiredPackages) with
        {
            RequiredConditions = ["An opponent controls an artifact."],
        };
        var conditionedSpec = spec with
        {
            Constraints = spec.Constraints with { RequiredPackages = [conditioned] },
        };

        Assert.Equal(
            "required",
            Assert.Single(AgentComboInventory.GetRequiredPackageBlockers(conditionedSpec, deck, null)));
    }

    [Fact]
    public void Revise_InferredIntentWithSourceAuthority_Rejected()
    {
        var deck = new AgentDeckRevision { RevisionId = Guid.NewGuid(), DeckHash = "intent-deck" };
        var model = new AgentIntentModel(new AgentRunSpec());
        var intent = new AgentCardIntent { CardId = Guid.NewGuid(), Authority = AgentAuthority.Model };
        var revision = new AgentIntentRevision
        {
            RevisionId = Guid.NewGuid(),
            DeckRevisionId = deck.RevisionId,
            EvidenceIds = [Guid.NewGuid()],
            Reason = "Refine the inferred combo role.",
            InferredIntents = [intent],
        };
        Assert.Null(model.Revise(deck, revision).Error);

        var result = model.Revise(deck, revision with
        {
            InferredIntents = [intent with { Authority = AgentAuthority.Source }],
        });

        Assert.Equal(AgentErrorCode.InvalidRunInput, result.Error);
        Assert.Null(result.Value);
        Assert.Empty(model.Revisions);
    }

    private static async Task<CommanderSpellbookResult> ParseSpellbookResponseAsync(string response)
    {
        var registrations = new ServiceCollection();
        registrations.AddHttpClient("commander-spellbook")
            .ConfigurePrimaryHttpMessageHandler(() => new SpellbookHandler(response));
        registrations.AddDeckFlowResiliencePipelines();
        registrations.AddMemoryCache();
        using var services = registrations.BuildServiceProvider();
        var service = CommanderSpellbookComposition.Create(
            services.GetRequiredService<IHttpClientFactory>(),
            services.GetRequiredService<ResiliencePipelineProvider<string>>(),
            services.GetRequiredService<IMemoryCache>(),
            new FixtureCanonicalNames(),
            includeAgentDetail: true);
        DeckEntry[] entries =
        [
            new() { Name = "Sol Ring", NormalizedName = "sol ring", Quantity = 1, Board = "mainboard" },
        ];

        return Assert.IsType<CommanderSpellbookResult>(await service.FindCombosAsync(entries));
    }

    private sealed class FixtureBudgetFiles : IAgentUserBudgetFiles
    {
        public AgentUserBudgetFile Read(string path) => new()
        {
            ContentHash = "user-budget-hash",
            Limits = new AgentBudget { Duration = TimeSpan.FromMinutes(1) },
        };
    }

    [Fact]
    public void Init_SpellbookGatedPackageWithoutScryfallProvider_Rejected()
    {
        var result = InitializeSpellbookGatedPackage(
            new AgentProviderPermission
            {
                Provider = AgentProvider.Spellbook,
                AllowedData = [AgentProviderData.CardName],
            });

        Assert.Equal(AgentErrorCode.UnsupportedHardCriterion, result.Error);
    }

    [Theory]
    [InlineData(AgentProvider.Spellbook)]
    [InlineData(AgentProvider.Scryfall)]
    public void Init_SpellbookGatedPackageWithoutCardNameData_Rejected(AgentProvider providerWithoutCardName)
    {
        var result = InitializeSpellbookGatedPackage(
            new AgentProviderPermission
            {
                Provider = AgentProvider.Spellbook,
                AllowedData = [providerWithoutCardName == AgentProvider.Spellbook
                    ? AgentProviderData.CardId
                    : AgentProviderData.CardName],
            },
            new AgentProviderPermission
            {
                Provider = AgentProvider.Scryfall,
                AllowedData = [providerWithoutCardName == AgentProvider.Scryfall
                    ? AgentProviderData.CardId
                    : AgentProviderData.CardName],
            });

        Assert.Equal(AgentErrorCode.UnsupportedHardCriterion, result.Error);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(15)]
    public async Task Inventory_IneligibleAlmostVariant_NotTruncated(int eligibleTotal)
    {
        using var valid = JsonDocument.Parse(BuildResponse(0, eligibleTotal));
        using var ineligible = JsonDocument.Parse("""
            {
                "uses": [{ "card": { "name": "Sol Ring" } }],
                "produces": [{ "feature": { "name": "Ineligible result" } }]
            }
            """);
        var lists = valid.RootElement.GetProperty("results");
        var response = JsonSerializer.Serialize(new
        {
            results = new
            {
                included = lists.GetProperty("included"),
                almostIncluded = lists.GetProperty("almostIncluded").EnumerateArray().Append(ineligible.RootElement),
            },
        });

        var combos = await ParseSpellbookResponseAsync(response);

        var truncation = Assert.IsType<SpellbookResultTruncation>(combos.Truncation);
        Assert.Equal<int?>(eligibleTotal, truncation.AlmostTotal);
        Assert.Equal(eligibleTotal, truncation.AlmostReturned);
        Assert.Equal<bool?>(false, truncation.AlmostTruncated);
        Assert.Equal(
            Enumerable.Range(1, eligibleTotal).Select(number => $"Result {number}"),
            combos.AlmostIncludedCombos.Select(combo => Assert.Single(combo.Results)));
    }

    [Fact]
    public void Inventory_CompleteStatusButTruncatedIncluded_AbsenceUnknown()
    {
        var evidence = new AgentEvidence<object>
        {
            Provider = AgentProvider.Spellbook,
            Status = AgentEvidenceStatus.Available,
            Freshness = AgentEvidenceFreshness.Fresh,
            Completeness = AgentEvidenceCompleteness.Complete,
        };
        var inventory = AgentComboInventory.Build(evidence, new AgentRunSpec(), [], [], [],
            new SpellbookResultTruncation { IncludedTotal = 1, AlmostTotal = 0 });

        Assert.False(inventory.AbsenceKnown);
    }

    [Fact]
    public void Inventory_CompleteStatusButTruncatedAlmost_AbsenceUnknown()
    {
        var evidence = new AgentEvidence<object>
        {
            Provider = AgentProvider.Spellbook,
            Status = AgentEvidenceStatus.Available,
            Freshness = AgentEvidenceFreshness.Fresh,
            Completeness = AgentEvidenceCompleteness.Complete,
        };
        var inventory = AgentComboInventory.Build(evidence, new AgentRunSpec(), [], [], [],
            new SpellbookResultTruncation { IncludedTotal = 0, AlmostTotal = 1 });

        Assert.False(inventory.AbsenceKnown);
    }

    private static AgentRunInitResult InitializeSpellbookGatedPackage(params AgentProviderPermission[] providers)
    {
        var card = Quantity(Piece("Sol Ring"));
        var commander = Guid.NewGuid();
        var request = new AgentRunInitRequest
        {
            Initiator = AgentAuthority.User,
            Mode = AgentMode.Trim,
            InitialDeckHash = "initial-deck",
            InitialDeck =
            [
                card,
                new AgentCardQuantity { CardId = commander, Quantity = 1, Zone = AgentZone.CommandZone },
            ],
            Commanders = [new AgentCommanderSlot { CardId = commander, Slot = 1 }],
            Constraints = SpecWithPackage("required", true, card).Constraints,
            BudgetFilePath = "user-budget.json",
            Providers = providers,
        };

        return AgentRunInitializer.Initialize(request, new FixtureBudgetFiles(), TimeProvider.System.GetUtcNow(), () => CommanderRuleset.LoadEmbedded().RulesetId);
    }
}
