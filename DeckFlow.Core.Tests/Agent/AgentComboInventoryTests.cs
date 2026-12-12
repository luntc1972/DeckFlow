using System.Net;
using System.Text;
using System.Text.Json;
using DeckFlow.CLI.Agent;
using DeckFlow.CLI.AgentTools;
using DeckFlow.CLI.AgentTools.Dto;
using DeckFlow.CLI.CategoryKnowledgeApi;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Models;
using DeckFlow.Web.Services;
using DeckFlow.Web.Services.Http;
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
        registrations.AddSingleton<ICommanderSpellbookService>(services => new CommanderSpellbookService(
            services.GetRequiredService<IHttpClientFactory>(),
            services.GetRequiredService<ResiliencePipelineProvider<string>>(),
            services.GetRequiredService<IMemoryCache>(),
            new FixtureCanonicalNames()));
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
        var service = new CommanderSpellbookService(
            services.GetRequiredService<IHttpClientFactory>(),
            services.GetRequiredService<ResiliencePipelineProvider<string>>(),
            services.GetRequiredService<IMemoryCache>(),
            new FixtureCanonicalNames());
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
            InventoryDetails = PathWith("almost", [first, missing], ["Infinite mana"]),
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
}
