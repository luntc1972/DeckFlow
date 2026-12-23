using System.CommandLine;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DeckFlow.CLI.Agent;
using DeckFlow.CLI.AgentTools;
using DeckFlow.CLI.AgentTools.Dto;
using DeckFlow.CLI.CategoryKnowledgeApi;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Commander;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Models;
using DeckFlow.Core.Tests.AgentTools;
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
        registrations.UseIsolatedSpellbookPipeline();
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

    internal sealed class SpellbookHandler(string response, Func<HttpRequestMessage, CancellationToken, Task>? onRequest = null)
        : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (onRequest is not null)
            {
                await onRequest(request, cancellationToken);
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(response, Encoding.UTF8, "application/json"),
            };
        }
    }

    internal sealed class FixtureCanonicalNames(
        IReadOnlyDictionary<string, string>? aliases = null, Exception? error = null) : ICanonicalCardNameResolver
    {
        public Task<IReadOnlyDictionary<string, string>> ResolveCanonicalNamesAsync(
            IReadOnlyList<string> cardNames,
            CancellationToken cancellationToken = default) =>
            error is not null
                ? Task.FromException<IReadOnlyDictionary<string, string>>(error)
                : Task.FromResult<IReadOnlyDictionary<string, string>>(cardNames.ToDictionary(name => name,
                    name => aliases?.GetValueOrDefault(name) ?? name, StringComparer.OrdinalIgnoreCase));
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
        registrations.UseIsolatedSpellbookPipeline();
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

    /// <summary>Verifies that a required package can be witnessed by an included row past the display cap.</summary>
    [Fact]
    public async Task Inventory_RequiredPackageWitnessOnRowTwentyOne_NotBlocked()
    {
        const string packageId = "required";
        var first = Piece("Sol Ring");
        var second = Piece("Voltaic Key");
        var spec = SpecWithPackage(packageId, true, Quantity(first), Quantity(second)) with { Mode = AgentMode.Tune };
        var response = JsonSerializer.Serialize(new
        {
            next = (string?)null,
            results = new
            {
                included = Enumerable.Range(1, 21).Select(number => new
                {
                    uses = (number == 21 ? new[] { "Sol Ring", "Voltaic Key" } : ["Sol Ring"])
                        .Select(name => new { card = new { name }, quantity = 1, mustBeCommander = false }),
                    requires = Array.Empty<object>(),
                    produces = new[] { new { feature = new { name = $"Result {number}" } } },
                }),
            },
        });
        var combos = await ParseSpellbookResponseAsync(response);
        Assert.Equal<int?>(21, combos.Truncation?.IncludedTotal);
        Assert.Equal(20, combos.IncludedCombos.Count);

        var fixture = CreateInventoryObservation(spec, [first, second],
            (invocation, invoke, token) => ExecuteSpellbookFixtureAsync(invocation, invoke, response, token));
        var result = await fixture.Session.ObserveSpellbookAsync(AgentKnowledgeSource.Local, fixture.Entries, fixture.Identities);
        Assert.Null(result.Error);
        var (store, runId) = (fixture.Store, fixture.RunId);
        var cache = Assert.Single(store.Open(runId).Value!.ObservationCache);
        var evidence = store.ReadBlob(runId, cache.Value).Value
            .Deserialize<AgentEvidence<ObservedSpellbook>>(AgentCommandJson.Stored);
        var inventory = Assert.IsType<AgentComboInventory>(evidence?.ComboInventory);
        Assert.DoesNotContain(packageId, inventory.RequiredPackageBlockers);
    }

    /// <summary>Verifies that a witness at the display boundary does not expand the model payload.</summary>
    [Theory]
    [InlineData(21)]
    [InlineData(600)]
    public async Task ObserveSpellbook_WitnessPastDisplayCap_WitnessedWithoutAddingModelRows(int row)
    {
        var first = Piece("Sol Ring");
        var second = Piece("Voltaic Key");
        var response = ProofResponse(Enumerable.Range(1, row).Select(index =>
            index == row ? ProofRow(index, first.Name!, second.Name!) : ProofRow(index, first.Name!)));
        var fixture = CreateInventoryObservation(
            SpecWithPackage("required", true, Quantity(first), Quantity(second)) with { Mode = AgentMode.Tune },
            [first, second], (invocation, invoke, token) => ExecuteSpellbookFixtureAsync(invocation, invoke, response, token));

        var result = await fixture.Session.ObserveSpellbookAsync(AgentKnowledgeSource.Local, fixture.Entries, fixture.Identities);

        Assert.Null(result.Error);
        var evidence = Assert.IsType<AgentEvidence<ObservedSpellbook>>(result.Value);
        Assert.Equal(20, evidence.Result!.IncludedCombos.Count);
        Assert.Equal(AgentLocalFingerprint.Hash(evidence.Result), evidence.Fingerprint.ResponseHash);
        var inventory = Assert.IsType<AgentComboInventory>(evidence.ComboInventory);
        var proof = Assert.IsType<AgentSpellbookProof>(inventory.Proof);
        Assert.Equal(AgentSpellbookPackageStatus.Witnessed, Assert.Single(proof.PackageResults).Status);
        Assert.Empty(inventory.RequiredPackageBlockers);
        Assert.Null(fixture.Store.Finish(fixture.RunId, fixture.RevisionId).Error);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ObserveSpellbook_MalformedIncludedRow_UnknownAndBlocked(bool namelessPiece)
    {
        var first = Piece("Sol Ring");
        var second = Piece("Voltaic Key");
        var names = namelessPiece ? new[] { first.Name!, second.Name!, "Opt" } : [first.Name!, second.Name!];
        var row = JsonSerializer.SerializeToNode(ProofRow(1, names))!;
        var uses = row["uses"]!.AsArray();
        if (namelessPiece)
        {
            uses[2]!["card"]!.AsObject().Remove("name");
        }
        else
        {
            uses[1]!.AsObject().Remove("mustBeCommander");
        }

        var response = ProofResponse([row]);
        var fixture = CreateInventoryObservation(
            SpecWithPackage("required", true, Quantity(first), Quantity(second)) with { Mode = AgentMode.Tune },
            [first, second], (invocation, invoke, token) => ExecuteSpellbookFixtureAsync(invocation, invoke, response, token));

        var result = await fixture.Session.ObserveSpellbookAsync(AgentKnowledgeSource.Local, fixture.Entries, fixture.Identities);

        Assert.Null(result.Error);
        var inventory = Assert.IsType<AgentComboInventory>(result.Value!.ComboInventory);
        var proof = Assert.IsType<AgentSpellbookProof>(inventory.Proof);
        Assert.Equal(AgentSpellbookScan.Incomplete, proof.Scan);
        Assert.Contains(AgentSpellbookScanReason.MalformedRow, proof.ScanReasons);
        Assert.Equal(AgentSpellbookPackageStatus.Unknown, Assert.Single(proof.PackageResults).Status);
        Assert.Contains("required", inventory.RequiredPackageBlockers);
    }

    [Fact]
    public async Task ObserveSpellbook_MissingNextWithoutWitness_RecordsUnknownWithoutCaching()
    {
        var card = Piece("Sol Ring");
        var page = JsonNode.Parse(ProofResponse([]))!.AsObject();
        page.Remove("next");
        var response = page.ToJsonString();
        var fixture = CreateInventoryObservation(
            SpecWithPackage("required", true, Quantity(card)) with { Mode = AgentMode.Tune },
            [card], (invocation, invoke, token) => ExecuteSpellbookFixtureAsync(invocation, invoke, response, token));

        var result = await fixture.Session.ObserveSpellbookAsync(AgentKnowledgeSource.Local, fixture.Entries, fixture.Identities);

        Assert.Null(result.Error);
        var evidence = Assert.IsType<AgentEvidence<ObservedSpellbook>>(result.Value);
        var inventory = Assert.IsType<AgentComboInventory>(evidence.ComboInventory);
        var proof = Assert.IsType<AgentSpellbookProof>(inventory.Proof);
        Assert.Equal(AgentSpellbookPackageStatus.Unknown, Assert.Single(proof.PackageResults).Status);
        Assert.False(inventory.AbsenceKnown);
        Assert.Equal(AgentEvidenceCompleteness.Partial, evidence.Completeness);
        Assert.Equal(AgentSpellbookScan.Incomplete, proof.Scan);
        Assert.Contains(proof.ScanReasons, reason => reason.ToString() == "PaginationUnknown");
        Assert.False(string.IsNullOrWhiteSpace(evidence.Diagnostic));
        const string reason = "The provider did not say whether there were more results.";
        Assert.Contains(reason, Assert.IsType<string>(evidence.Diagnostic));
        var state = fixture.Store.Open(fixture.RunId).Value!;
        Assert.Empty(state.ObservationCache);
        var incident = Assert.Single(state.ObservationHealth);
        Assert.Equal("spellbook", incident.Tool);
        Assert.Equal(reason, incident.Reason);
    }

    [Fact]
    public async Task ObserveSpellbook_MissingNextWithWitness_KeepsWitnessAndMarksScanIncomplete()
    {
        var first = Piece("Sol Ring");
        var second = Piece("Voltaic Key");
        var page = JsonNode.Parse(ProofResponse([ProofRow(1, first.Name!, second.Name!)]))!.AsObject();
        page.Remove("next");
        var response = page.ToJsonString();
        var fixture = CreateInventoryObservation(
            SpecWithPackage("required", true, Quantity(first), Quantity(second)) with { Mode = AgentMode.Tune },
            [first, second], (invocation, invoke, token) => ExecuteSpellbookFixtureAsync(invocation, invoke, response, token));

        var result = await fixture.Session.ObserveSpellbookAsync(AgentKnowledgeSource.Local, fixture.Entries, fixture.Identities);

        Assert.Null(result.Error);
        var proof = Assert.IsType<AgentSpellbookProof>(result.Value!.ComboInventory!.Proof);
        Assert.Equal(AgentSpellbookPackageStatus.Witnessed, Assert.Single(proof.PackageResults).Status);
        Assert.Equal(AgentSpellbookScan.Incomplete, proof.Scan);
    }

    [Fact]
    public async Task ObserveSpellbook_PaginatedNonmatchingResponse_IncompleteUnknownAndRetried()
    {
        var card = Piece("Sol Ring");
        var filler = Piece("Opt");
        var page = JsonNode.Parse(ProofResponse([ProofRow(1, filler.Name!)]))!;
        page["next"] = "https://example.invalid/spellbook?page=2";
        var response = page.ToJsonString();
        var requests = 0;
        var fixture = CreateInventoryObservation(
            SpecWithPackage("required", true, Quantity(card)) with { Mode = AgentMode.Tune },
            [card, filler], (invocation, invoke, token) => ExecuteSpellbookFixtureAsync(invocation, invoke, response, token,
                onRequest: (_, _) =>
                {
                    requests++;
                    return Task.CompletedTask;
                }), observations: 2);

        var result = await fixture.Session.ObserveSpellbookAsync(AgentKnowledgeSource.Local, fixture.Entries, fixture.Identities);
        var state = fixture.Store.Open(fixture.RunId).Value!;
        var retry = await fixture.Session.ObserveSpellbookAsync(AgentKnowledgeSource.Local, fixture.Entries, fixture.Identities);

        Assert.Null(result.Error);
        Assert.Null(retry.Error);
        var proof = Assert.IsType<AgentSpellbookProof>(result.Value!.ComboInventory!.Proof);
        Assert.Equal(AgentSpellbookScan.Incomplete, proof.Scan);
        Assert.Contains(AgentSpellbookScanReason.MoreResults, proof.ScanReasons);
        Assert.Equal(AgentSpellbookPackageStatus.Unknown, Assert.Single(proof.PackageResults).Status);
        Assert.Empty(state.ObservationCache);
        Assert.Equal(2, requests);
    }

    [Fact]
    public async Task ObserveSpellbook_SharedSentNameForOnePackageEntry_IncompleteUnknownAndRetried()
    {
        var first = Piece("Sol Ring");
        var alias = Piece("Ring alias");
        var second = Piece("Voltaic Key");
        var aliases = new Dictionary<string, string> { [alias.Name!] = first.Name! };
        var response = ProofResponse([ProofRow(1, first.Name!, second.Name!)]);
        var requests = 0;
        var fixture = CreateInventoryObservation(
            SpecWithPackage("required", true, Quantity(first), Quantity(second)) with { Mode = AgentMode.Tune },
            [first, alias, second], (invocation, invoke, token) => ExecuteSpellbookFixtureAsync(invocation, invoke, response, token,
                aliases, (_, _) =>
                {
                    requests++;
                    return Task.CompletedTask;
                }), observations: 2);

        var result = await fixture.Session.ObserveSpellbookAsync(AgentKnowledgeSource.Local, fixture.Entries, fixture.Identities);
        var state = fixture.Store.Open(fixture.RunId).Value!;
        var retry = await fixture.Session.ObserveSpellbookAsync(AgentKnowledgeSource.Local, fixture.Entries, fixture.Identities);

        Assert.Null(result.Error);
        Assert.Null(retry.Error);
        var stored = Assert.Single(state.BlobHashes.Select(hash => fixture.Store.ReadBlob(fixture.RunId, hash).Value),
            blob => blob.TryGetProperty("evidenceId", out var id) && id.GetGuid() == result.Value!.EvidenceId);
        var evidence = stored.Deserialize<AgentEvidence<ObservedSpellbook>>(AgentCommandJson.Stored);
        var proof = Assert.IsType<AgentSpellbookProof>(evidence!.ComboInventory!.Proof);
        Assert.Equal(AgentSpellbookPackageStatus.Unknown, Assert.Single(proof.PackageResults).Status);
        Assert.Equal(AgentSpellbookScan.Incomplete, proof.Scan);
        Assert.Contains(AgentSpellbookScanReason.AmbiguousIdentity, proof.ScanReasons);
        Assert.Empty(state.ObservationCache);
        Assert.Equal(2, requests);
    }

    [Fact]
    public async Task ObserveSpellbook_AmbiguityFoundDuringProjection_PartialCompleteness()
    {
        var first = Piece("Sol Ring");
        var alias = Piece("Ring alias");
        var aliases = new Dictionary<string, string> { [alias.Name!] = first.Name! };
        var response = ProofResponse([ProofRow(1, first.Name!)]);
        var fixture = CreateInventoryObservation(
            SpecWithPackage("required", true, Quantity(first), Quantity(alias)) with { Mode = AgentMode.Tune },
            [first, alias], (invocation, invoke, token) => ExecuteSpellbookFixtureAsync(invocation, invoke, response, token, aliases));

        var result = await fixture.Session.ObserveSpellbookAsync(AgentKnowledgeSource.Local, fixture.Entries, fixture.Identities);

        Assert.Null(result.Error);
        var evidence = Assert.IsType<AgentEvidence<ObservedSpellbook>>(result.Value);
        var proof = Assert.IsType<AgentSpellbookProof>(evidence.ComboInventory!.Proof);
        Assert.Equal(AgentSpellbookScan.Incomplete, proof.Scan);
        Assert.Contains(AgentSpellbookScanReason.AmbiguousIdentity, proof.ScanReasons);
        Assert.Equal(AgentEvidenceCompleteness.Partial, evidence.Completeness);
    }

    [Fact]
    public async Task ObserveSpellbook_UnsupportedProofCoverage_PartialCompleteness()
    {
        var card = Piece("Sol Ring");
        var response = ProofResponse([ProofRow(1, card.Name!)]);
        var fixture = CreateInventoryObservation(
            SpecWithPackage("required", true, Quantity(card)) with { Mode = AgentMode.Tune },
            [card, Piece("Opt")], (invocation, invoke, token) => ExecuteSpellbookFixtureAsync(invocation, invoke, response, token));

        var result = await fixture.Session.ObserveSpellbookAsync(AgentKnowledgeSource.Local,
            [fixture.Entries[0], fixture.Entries[1] with { Board = "sideboard" }], fixture.Identities);

        Assert.Null(result.Error);
        var evidence = Assert.IsType<AgentEvidence<ObservedSpellbook>>(result.Value);
        var proof = Assert.IsType<AgentSpellbookProof>(evidence.ComboInventory!.Proof);
        Assert.Equal(AgentSpellbookCoverage.Unsupported, proof.Coverage);
        Assert.Equal(AgentEvidenceCompleteness.Partial, evidence.Completeness);
    }

    [Theory]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    public async Task ObserveSpellbook_ProjectionDowngrade_ReportsReasonOnBothObservations(
        bool unsupportedBoard, bool ambiguous, bool truncated)
    {
        var fixture = CreateProjectionDowngradeObservation(unsupportedBoard, ambiguous, truncated);
        var first = await fixture.Session.ObserveSpellbookAsync(AgentKnowledgeSource.Local, fixture.Entries, fixture.Identities);
        var retry = await fixture.Session.ObserveSpellbookAsync(AgentKnowledgeSource.Local, fixture.Entries, fixture.Identities);

        Assert.Null(first.Error);
        Assert.Null(retry.Error);
        var state = fixture.Store.Open(fixture.RunId).Value!;
        Assert.Equal(2, state.ObservationHealth.Count);
        var expectedDiagnostic = string.Join(" ", new[]
        {
            truncated ? "Provider evidence was truncated." : null,
            ambiguous ? "A provider row has an ambiguous card identity." : null,
            unsupportedBoard ? "The provider request did not cover the full deck." : null,
        }.OfType<string>());
        Assert.All(new[] { first.Value!, retry.Value! }, evidence =>
        {
            Assert.Equal(AgentEvidenceCompleteness.Partial, evidence.Completeness);
            Assert.False(string.IsNullOrWhiteSpace(evidence.Diagnostic));
            Assert.Equal(expectedDiagnostic, evidence.Diagnostic);
            Assert.All(evidence.Warnings, warning => Assert.False(string.IsNullOrWhiteSpace(warning)));
            Assert.Contains(expectedDiagnostic, evidence.Warnings);
            Assert.False(evidence.ComboInventory!.AbsenceKnown);
        });
        Assert.All(state.ObservationHealth, health =>
        {
            Assert.False(string.IsNullOrWhiteSpace(health.Reason));
            Assert.Equal(expectedDiagnostic, health.Reason);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ObserveSpellbook_ProjectionDowngrade_StoresAbsenceAsUnknown(bool unsupportedBoard)
    {
        var fixture = CreateProjectionDowngradeObservation(unsupportedBoard, ambiguous: !unsupportedBoard, truncated: false);
        var result = await fixture.Session.ObserveSpellbookAsync(AgentKnowledgeSource.Local, fixture.Entries, fixture.Identities);

        Assert.Null(result.Error);
        var state = fixture.Store.Open(fixture.RunId).Value!;
        var stored = Assert.Single(state.BlobHashes.Select(hash => fixture.Store.ReadBlob(fixture.RunId, hash).Value),
            blob => blob.TryGetProperty("evidenceId", out var id) && id.GetGuid() == result.Value!.EvidenceId);
        var evidence = stored.Deserialize<AgentEvidence<ObservedSpellbook>>(AgentCommandJson.Stored)!;
        Assert.Equal(AgentEvidenceCompleteness.Partial, evidence.Completeness);
        Assert.False(Assert.IsType<AgentComboInventory>(evidence.ComboInventory).AbsenceKnown);
    }

    [Fact]
    public async Task ObserveSpellbook_UnrepresentableBoard_StoresUnsupportedUnknownProofWithoutCaching()
    {
        var fixture = CreateProjectionDowngradeObservation(unsupportedBoard: true, ambiguous: false, truncated: false);
        var result = await fixture.Session.ObserveSpellbookAsync(AgentKnowledgeSource.Local, fixture.Entries, fixture.Identities);

        Assert.Null(result.Error);
        var state = fixture.Store.Open(fixture.RunId).Value!;
        var stored = Assert.Single(state.BlobHashes.Select(hash => fixture.Store.ReadBlob(fixture.RunId, hash).Value),
            blob => blob.TryGetProperty("evidenceId", out var id) && id.GetGuid() == result.Value!.EvidenceId);
        var evidence = stored.Deserialize<AgentEvidence<ObservedSpellbook>>(AgentCommandJson.Stored)!;
        var inventory = Assert.IsType<AgentComboInventory>(evidence.ComboInventory);
        Assert.False(inventory.MatchesDeckRevision);
        var proof = Assert.IsType<AgentSpellbookProof>(inventory.Proof);
        Assert.Equal(AgentSpellbookCoverage.Unsupported, proof.Coverage);
        Assert.Equal(AgentSpellbookPackageStatus.Unknown, Assert.Single(proof.PackageResults).Status);
        Assert.Empty(state.ObservationCache);
    }

    /// <summary>Continues a proof observation when the name resolver cancels independently of the caller.</summary>
    [Fact]
    public async Task ObserveSpellbook_ResolverCancellationWithoutCallerCancellation_ReportsResolverFailure()
    {
        var card = Piece("Sol Ring");
        var response = ProofResponse([]);
        var fixture = CreateInventoryObservation(
            SpecWithPackage("required", true, Quantity(card)) with { Mode = AgentMode.Tune }, [card],
            (invocation, invoke, token) => ExecuteSpellbookFixtureAsync(invocation, invoke, response, token,
                resolverError: new OperationCanceledException("Resolver timed out.")));

        var result = await fixture.Session.ObserveSpellbookAsync(AgentKnowledgeSource.Local, fixture.Entries, fixture.Identities);

        Assert.Null(result.Error);
        var evidence = Assert.IsType<AgentEvidence<ObservedSpellbook>>(result.Value);
        Assert.Equal(AgentEvidenceCompleteness.Partial, evidence.Completeness);
        var proof = Assert.IsType<AgentSpellbookProof>(evidence.ComboInventory!.Proof);
        Assert.Equal(AgentSpellbookScan.Incomplete, proof.Scan);
        Assert.Contains(AgentSpellbookScanReason.ResolverFailure, proof.ScanReasons);
        Assert.Equal("The name resolver failed to resolve a deck card name for the lookup.", evidence.Diagnostic);
        Assert.Equal(AgentSpellbookPackageStatus.Unknown, Assert.Single(proof.PackageResults).Status);
        Assert.Empty(fixture.Store.Open(fixture.RunId).Value!.ObservationCache);
    }

    /// <summary>Marks unusable results as incomplete even when the row cannot witness a package.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task ObserveSpellbook_UnusableResults_MarksScanIncomplete(bool stringResults, bool targetPastCap)
    {
        var card = Piece("Sol Ring");
        var filler = Piece("Opt");
        var row = JsonSerializer.SerializeToNode(ProofRow(21, targetPastCap ? card.Name! : filler.Name!))!.AsObject();
        if (stringResults)
        {
            row["produces"] = "unusable";
        }
        else
        {
            row.Remove("produces");
        }

        IEnumerable<object> rows = targetPastCap
            ? Enumerable.Range(1, 20).Select(index => ProofRow(index, filler.Name!)).Append(row)
            : [row];
        var response = ProofResponse(rows);
        var fixture = CreateInventoryObservation(
            SpecWithPackage("required", true, Quantity(card)) with { Mode = AgentMode.Tune }, [card, filler],
            (invocation, invoke, token) => ExecuteSpellbookFixtureAsync(invocation, invoke, response, token));

        var result = await fixture.Session.ObserveSpellbookAsync(AgentKnowledgeSource.Local, fixture.Entries, fixture.Identities);

        Assert.Null(result.Error);
        var evidence = Assert.IsType<AgentEvidence<ObservedSpellbook>>(result.Value);
        Assert.Equal(AgentEvidenceCompleteness.Partial, evidence.Completeness);
        Assert.Equal("The provider returned a malformed included row.", evidence.Diagnostic);
        var inventory = Assert.IsType<AgentComboInventory>(evidence.ComboInventory);
        Assert.False(inventory.AbsenceKnown);
        var proof = Assert.IsType<AgentSpellbookProof>(inventory.Proof);
        Assert.Equal(AgentSpellbookScan.Incomplete, proof.Scan);
        Assert.Contains(AgentSpellbookScanReason.MalformedRow, proof.ScanReasons);
        Assert.Equal(AgentSpellbookPackageStatus.Unknown, Assert.Single(proof.PackageResults).Status);
        Assert.Empty(fixture.Store.Open(fixture.RunId).Value!.ObservationCache);
    }

    [Theory]
    [InlineData("malformed row")]
    [InlineData("non-null next")]
    [InlineData("display truncation")]
    [InlineData("display truncation with malformed row")]
    [InlineData("display truncation with non-null next")]
    [InlineData("unresolved name")]
    public async Task ObserveSpellbook_PartialProviderResponse_DiagnosticIdentifiesCause(string scenario)
    {
        var card = Piece("Sol Ring");
        var row = JsonSerializer.SerializeToNode(ProofRow(1, card.Name!))!;
        if (scenario is "malformed row" or "display truncation with malformed row")
        {
            row["uses"]![0]!.AsObject().Remove("mustBeCommander");
        }

        var truncated = scenario.StartsWith("display truncation", StringComparison.Ordinal);
        var rows = truncated
            ? Enumerable.Range(2, 21).Select(index => ProofRow(index, card.Name!))
            : new object[] { row };
        if (scenario == "display truncation with malformed row")
        {
            rows = rows.Append(row);
        }

        var page = JsonNode.Parse(ProofResponse(rows))!;
        if (scenario is "non-null next" or "display truncation with non-null next")
        {
            page["next"] = "https://example.invalid/spellbook?page=2";
        }

        var aliases = scenario == "unresolved name" ? new Dictionary<string, string> { [card.Name!] = string.Empty } : null;
        var fixture = CreateInventoryObservation(
            SpecWithPackage("required", true, Quantity(card)) with { Mode = AgentMode.Tune },
            [card], (invocation, invoke, token) => ExecuteSpellbookFixtureAsync(invocation, invoke, page.ToJsonString(), token, aliases));
        var result = await fixture.Session.ObserveSpellbookAsync(AgentKnowledgeSource.Local, fixture.Entries, fixture.Identities);

        Assert.Null(result.Error);
        var evidence = Assert.IsType<AgentEvidence<ObservedSpellbook>>(result.Value);
        Assert.Equal(AgentEvidenceCompleteness.Partial, evidence.Completeness);
        Assert.False(string.IsNullOrWhiteSpace(evidence.Diagnostic));
        Assert.False(evidence.ComboInventory!.AbsenceKnown);
        Assert.Contains(evidence.Diagnostic!, evidence.Warnings);
        Assert.Equal(evidence.Diagnostic, Assert.Single(fixture.Store.Open(fixture.RunId).Value!.ObservationHealth).Reason);
        if (scenario == "display truncation")
        {
            Assert.Equal("Provider evidence was truncated.", evidence.Diagnostic);
        }
        else if (!truncated)
        {
            Assert.DoesNotContain("truncated", evidence.Diagnostic!, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Equal(truncated, evidence.Truncated);
        Assert.Equal(scenario switch
        {
            "malformed row" => "The provider returned a malformed included row.",
            "non-null next" => "The provider had more results that were not read.",
            "display truncation" => "Provider evidence was truncated.",
            "display truncation with malformed row" => "Provider evidence was truncated. The provider returned a malformed included row.",
            "display truncation with non-null next" => "Provider evidence was truncated. The provider had more results that were not read.",
            "unresolved name" => "A deck card name could not be resolved for the lookup.",
            _ => throw new ArgumentOutOfRangeException(nameof(scenario)),
        }, evidence.Diagnostic);
        if (scenario == "unresolved name")
        {
            var proof = Assert.IsType<AgentSpellbookProof>(evidence.ComboInventory!.Proof);
            Assert.Equal(AgentSpellbookPackageStatus.Witnessed, Assert.Single(proof.PackageResults).Status);
        }
        if (scenario is "non-null next" or "display truncation with non-null next")
        {
            var proof = Assert.IsType<AgentSpellbookProof>(evidence.ComboInventory!.Proof);
            Assert.Equal(AgentSpellbookScan.Incomplete, proof.Scan);
            Assert.Contains(AgentSpellbookScanReason.MoreResults, proof.ScanReasons);
            Assert.Equal(AgentSpellbookPackageStatus.Witnessed, Assert.Single(proof.PackageResults).Status);
            Assert.Empty(fixture.Store.Open(fixture.RunId).Value!.ObservationCache);
        }
    }

    [Fact]
    public async Task ObserveSpellbook_SixHundredCandidatesWithOnlyLastEligible_Witnessed()
    {
        var first = Piece("Sol Ring");
        var second = Piece("Voltaic Key");
        var rows = Enumerable.Range(1, 600).Select(index =>
        {
            var row = JsonSerializer.SerializeToNode(ProofRow(index, first.Name!, second.Name!))!;
            row["uses"]![0]!["mustBeCommander"] = index < 600;
            return row;
        });
        var response = ProofResponse(rows);
        var fixture = CreateInventoryObservation(
            SpecWithPackage("required", true, Quantity(first), Quantity(second)) with { Mode = AgentMode.Tune },
            [first, second], async (invocation, invoke, token) =>
            {
                var envelope = await ExecuteSpellbookFixtureAsync(invocation, invoke, response, token);
                var data = Assert.IsType<SpellbookObservationData>(envelope.Data);
                Assert.Equal(600, Assert.IsType<CommanderSpellbookProof>(data.Combos.Proof).Candidates.Count);
                return envelope;
            });

        var result = await fixture.Session.ObserveSpellbookAsync(AgentKnowledgeSource.Local, fixture.Entries, fixture.Identities);

        Assert.Null(result.Error);
        var proof = Assert.IsType<AgentSpellbookProof>(result.Value!.ComboInventory!.Proof);
        var package = Assert.Single(proof.PackageResults);
        Assert.Equal(AgentSpellbookPackageStatus.Witnessed, package.Status);
        Assert.Single(package.Witnesses);
    }

    [Fact]
    public async Task ObserveSpellbook_CompleteNonmatchingScanPastDisplayCap_NotListed()
    {
        var first = Piece("Sol Ring");
        var second = Piece("Voltaic Key");
        var response = ProofResponse(Enumerable.Range(1, 21).Select(index => ProofRow(index, first.Name!)));
        var fixture = CreateInventoryObservation(
            SpecWithPackage("required", true, Quantity(first), Quantity(second)) with { Mode = AgentMode.Tune },
            [first, second], (invocation, invoke, token) => ExecuteSpellbookFixtureAsync(invocation, invoke, response, token));

        var result = await fixture.Session.ObserveSpellbookAsync(AgentKnowledgeSource.Local, fixture.Entries, fixture.Identities);

        Assert.Null(result.Error);
        var evidence = Assert.IsType<AgentEvidence<ObservedSpellbook>>(result.Value);
        Assert.Equal(20, evidence.Result!.IncludedCombos.Count);
        var proof = Assert.IsType<AgentSpellbookProof>(evidence.ComboInventory!.Proof);
        Assert.Equal(AgentSpellbookCoverage.Exact, proof.Coverage);
        Assert.Equal(AgentSpellbookScan.Complete, proof.Scan);
        Assert.Equal(AgentSpellbookPackageStatus.NotListed, Assert.Single(proof.PackageResults).Status);
    }

    /// <summary>Verifies that requesting proof with no supported targets still records unsupported packages.</summary>
    [Fact]
    public async Task ObserveSpellbook_QuantityTwoPackage_UnsupportedWithEmptyTargets()
    {
        var card = Piece("Sol Ring") with { Quantity = 2 };
        var response = ProofResponse([new
        {
            uses = new[] { new { card = new { name = card.Name }, quantity = 2, mustBeCommander = false } },
            requires = Array.Empty<object>(),
            produces = new[] { new { feature = new { name = "Result" } } },
        }]);
        var fixture = CreateInventoryObservation(
            SpecWithPackage("required", true, Quantity(card)) with { Mode = AgentMode.Tune },
            [card], (invocation, invoke, token) =>
            {
                Assert.Empty(Assert.IsAssignableFrom<IReadOnlyList<IReadOnlyList<string>>>(invocation.SpellbookProofTargets));
                return ExecuteSpellbookFixtureAsync(invocation, invoke, response, token, onRequest: async (request, requestToken) =>
                {
                    using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(requestToken));
                    Assert.Equal(2, json.RootElement.GetProperty("main")[0].GetProperty("quantity").GetInt32());
                });
            });

        var result = await fixture.Session.ObserveSpellbookAsync(AgentKnowledgeSource.Local, fixture.Entries, fixture.Identities);

        Assert.Null(result.Error);
        var inventory = Assert.IsType<AgentComboInventory>(result.Value!.ComboInventory);
        Assert.Equal(2, Assert.Single(Assert.Single(inventory.Included).Pieces).Quantity);
        var package = Assert.Single(Assert.IsType<AgentSpellbookProof>(inventory.Proof).PackageResults);
        Assert.Equal(AgentSpellbookPackageStatus.Unsupported, package.Status);
        Assert.Equal(AgentSpellbookPackageReason.QuantityAboveOne, package.Reason);
        Assert.Equal("required", Assert.Single(inventory.RequiredPackageBlockers));
        Assert.Single(fixture.Store.Open(fixture.RunId).Value!.ObservationCache);
    }

    /// <summary>Verifies that a witness cannot satisfy a package when an unrelated revision entry was omitted.</summary>
    [Fact]
    public async Task ObserveSpellbook_UnrelatedEntryOmitted_UnknownBlockedAndNotCached()
    {
        var card = Piece("Sol Ring");
        var response = ProofResponse([ProofRow(1, card.Name!)]);
        var fixture = CreateInventoryObservation(
            SpecWithPackage("required", true, Quantity(card)) with { Mode = AgentMode.Tune },
            [card, Piece("Opt")], (invocation, invoke, token) => ExecuteSpellbookFixtureAsync(invocation, invoke, response, token));

        var result = await fixture.Session.ObserveSpellbookAsync(AgentKnowledgeSource.Local,
            [fixture.Entries[0], fixture.Entries[1] with { Board = "sideboard" }], fixture.Identities);

        Assert.Null(result.Error);
        var inventory = Assert.IsType<AgentComboInventory>(result.Value!.ComboInventory);
        var proof = Assert.IsType<AgentSpellbookProof>(inventory.Proof);
        Assert.NotEqual(AgentSpellbookCoverage.Exact, proof.Coverage);
        Assert.Equal(AgentSpellbookCoverageReason.UnrepresentableBoard, proof.CoverageReason);
        Assert.Equal(AgentSpellbookPackageStatus.Unknown, Assert.Single(proof.PackageResults).Status);
        Assert.Equal("required", Assert.Single(inventory.RequiredPackageBlockers));
        Assert.Empty(fixture.Store.Open(fixture.RunId).Value!.ObservationCache);
    }

    /// <summary>Verifies that a canonical provider name binds through a submitted alias.</summary>
    [Fact]
    public async Task ObserveSpellbook_CanonicalProviderName_BindsAliasAndWitnessesPackage()
    {
        var alias = Piece("Ring alias");
        var response = ProofResponse([ProofRow(1, "Sol Ring")]);
        var fixture = CreateInventoryObservation(
            SpecWithPackage("required", true, Quantity(alias)) with { Mode = AgentMode.Tune },
            [alias], (invocation, invoke, token) => ExecuteSpellbookFixtureAsync(invocation, invoke, response, token,
                new Dictionary<string, string> { [alias.Name!] = "Sol Ring" }));

        var result = await fixture.Session.ObserveSpellbookAsync(AgentKnowledgeSource.Local, fixture.Entries, fixture.Identities);

        Assert.Null(result.Error);
        var inventory = Assert.IsType<AgentComboInventory>(result.Value!.ComboInventory);
        Assert.Equal(alias.CardId, Assert.Single(Assert.Single(inventory.Included).Pieces).CardId);
        var package = Assert.Single(Assert.IsType<AgentSpellbookProof>(inventory.Proof).PackageResults);
        Assert.Equal(AgentSpellbookPackageStatus.Witnessed, package.Status);
        Assert.Equal(alias.CardId, Assert.Single(Assert.Single(package.Witnesses).Pieces).CardId);
    }

    /// <summary>Verifies that unsafe rows beyond the display cap leave the scan incomplete and reach the provider on retry.</summary>
    [Theory]
    [InlineData(AgentSpellbookScanReason.AmbiguousIdentity)]
    [InlineData(AgentSpellbookScanReason.UnboundName)]
    [InlineData(AgentSpellbookScanReason.MalformedRow)]
    public async Task ObserveSpellbook_UnusableRowPastDisplayCap_IncompleteAndRetried(AgentSpellbookScanReason reason)
    {
        var first = Piece("Sol Ring");
        var second = Piece("Ring alias");
        var filler = Piece("Opt");
        var ambiguous = reason == AgentSpellbookScanReason.AmbiguousIdentity;
        var required = ambiguous ? new[] { Quantity(first), Quantity(second) } : [Quantity(first)];
        var aliases = ambiguous ? new Dictionary<string, string> { [second.Name!] = first.Name! } : null;
        var rows = Enumerable.Range(1, 20).Select(index => ProofRow(index, filler.Name!));
        var last = reason switch
        {
            AgentSpellbookScanReason.AmbiguousIdentity => ProofRow(21, first.Name!),
            AgentSpellbookScanReason.UnboundName => ProofRow(21, "Unsubmitted card"),
            _ => new { uses = "malformed" },
        };
        var response = ProofResponse(rows.Append(last));
        var requests = 0;
        var fixture = CreateInventoryObservation(SpecWithPackage("required", true, required) with { Mode = AgentMode.Tune },
            ambiguous ? [first, second, filler] : [first, filler],
            (invocation, invoke, token) => ExecuteSpellbookFixtureAsync(invocation, invoke, response, token, aliases,
                (_, _) =>
                {
                    requests++;
                    return Task.CompletedTask;
                }), observations: 2);

        for (var attempt = 0; attempt < 2; attempt++)
        {
            var result = await fixture.Session.ObserveSpellbookAsync(AgentKnowledgeSource.Local, fixture.Entries, fixture.Identities);
            Assert.Null(result.Error);
            var inventory = Assert.IsType<AgentComboInventory>(result.Value!.ComboInventory);
            var proof = Assert.IsType<AgentSpellbookProof>(inventory.Proof);
            Assert.Equal(AgentSpellbookCoverage.Exact, proof.Coverage);
            Assert.Equal(AgentSpellbookScan.Incomplete, proof.Scan);
            Assert.Contains(reason, proof.ScanReasons);
            Assert.Empty(Assert.Single(proof.PackageResults).Witnesses);
            Assert.Equal("required", Assert.Single(inventory.RequiredPackageBlockers));
            Assert.Empty(fixture.Store.Open(fixture.RunId).Value!.ObservationCache);
        }

        Assert.Equal(2, requests);
    }

    /// <summary>Requires distinct diagnostics for a dropped piece and an unbound name.</summary>
    [Fact]
    public async Task ObserveSpellbook_DroppedPieceAndUnboundName_ReportsDistinctDiagnostics()
    {
        var droppedPiece = await ObserveDiagnosticAsync(SpellbookScanFailure.DroppedPiece);
        var unboundName = await ObserveDiagnosticAsync(SpellbookScanFailure.UnboundName);

        Assert.False(string.IsNullOrWhiteSpace(droppedPiece));
        Assert.False(string.IsNullOrWhiteSpace(unboundName));
        Assert.NotEqual(droppedPiece, unboundName);
    }

    [Fact]
    public async Task ObserveSpellbook_EachScanReason_ReportsDistinctDiagnostic()
    {
        var reasons = Enum.GetValues<AgentSpellbookScanReason>();
        var diagnostics = new List<string?>();
        foreach (var reason in reasons)
        {
            var failure = Enum.Parse<SpellbookScanFailure>(reason.ToString());
            diagnostics.Add(await ObserveDiagnosticAsync(failure));
        }

        Assert.All(diagnostics, diagnostic => Assert.False(string.IsNullOrWhiteSpace(diagnostic)));
        Assert.Equal(reasons.Length, diagnostics.Distinct().Count());
    }

    [Fact]
    public async Task ObserveSpellbook_UnboundNameAndUnresolvedName_ReportsDistinctSentences()
    {
        var unboundName = Assert.IsType<string>(await ObserveDiagnosticAsync(SpellbookScanFailure.UnboundName));
        var unresolvedName = Assert.IsType<string>(await ObserveDiagnosticAsync(SpellbookScanFailure.UnresolvedName));
        var combined = Assert.IsType<string>(await ObserveDiagnosticAsync(
            SpellbookScanFailure.UnboundName, SpellbookScanFailure.UnresolvedName));

        Assert.Contains(unboundName, combined);
        Assert.Contains(unresolvedName, combined);
        Assert.NotEqual(unboundName, unresolvedName);
    }

    [Fact]
    public async Task ObserveSpellbook_MissingIncludedBucketAndResolverFailure_ReportsBothCauses()
    {
        var diagnostic = Assert.IsType<string>(await ObserveDiagnosticAsync(
            SpellbookScanFailure.MissingBucket, SpellbookScanFailure.ResolverFailure));

        Assert.Contains("The provider's included bucket could not be read.", diagnostic);
        Assert.Contains("The name resolver failed to resolve a deck card name for the lookup.", diagnostic);
    }

    [Fact]
    public async Task ObserveSpellbook_MissingIncludedBucketAndInexactCoverage_ReportsBothCauses()
    {
        var diagnostic = Assert.IsType<string>(await ObserveDiagnosticAsync(false, SpellbookScanFailure.MissingBucket));

        Assert.Contains("The provider's included bucket could not be read.", diagnostic);
        Assert.Contains("The provider request did not cover the full deck.", diagnostic);
    }

    [Theory]
    [InlineData(AgentSpellbookScanReason.MalformedRow, AgentSpellbookScanReason.DroppedPiece)]
    [InlineData(AgentSpellbookScanReason.MoreResults, AgentSpellbookScanReason.UnboundName)]
    [InlineData(AgentSpellbookScanReason.ResolverFailure, AgentSpellbookScanReason.UnresolvedName)]
    public async Task ObserveSpellbook_PairedScanReasons_ReportsBothSentences(
        AgentSpellbookScanReason first, AgentSpellbookScanReason second)
    {
        var firstFailure = Enum.Parse<SpellbookScanFailure>(first.ToString());
        var secondFailure = Enum.Parse<SpellbookScanFailure>(second.ToString());
        var firstSentence = Assert.IsType<string>(await ObserveDiagnosticAsync(firstFailure));
        var secondSentence = Assert.IsType<string>(await ObserveDiagnosticAsync(secondFailure));
        var combined = Assert.IsType<string>(await ObserveDiagnosticAsync(firstFailure, secondFailure));

        Assert.Contains(firstSentence, combined);
        Assert.Contains(secondSentence, combined);
        Assert.NotEqual(firstSentence, secondSentence);
    }

    private Task<string?> ObserveDiagnosticAsync(params SpellbookScanFailure[] failures) =>
        ObserveDiagnosticAsync(true, failures);

    private async Task<string?> ObserveDiagnosticAsync(bool hasFullCoverage, params SpellbookScanFailure[] failures)
    {
        const string name = "Sol Ring";
        var card = Piece(name);
        var combos = new CommanderSpellbookResult([], [])
        {
            Truncation = new SpellbookResultTruncation { IncludedTotal = 0, AlmostTotal = 0 },
            Proof = new CommanderSpellbookProof
            {
                RequestHash = "request",
                Submission = [new SpellbookSubmittedCard { Name = name, Zone = "main", Quantity = 1, EntryNames = [name] }],
                HasFullCoverage = hasFullCoverage,
                ScanState = SpellbookScanState.Incomplete,
                ScanFailures = failures,
                Candidates = [],
            },
        };
        var spec = SpecWithPackage("required", true, Quantity(card)) with { Mode = AgentMode.Tune };
        var (evidence, _, _, _) = await ObserveInventoryAsync(spec, [card], combos);
        return evidence.Diagnostic;
    }

    /// <summary>Requires uncertain proof when two submitted names resolve to the same card ID.</summary>
    [Fact]
    public async Task ObserveSpellbook_DifferentNamesWithSameCardId_ReportsAmbiguousIdentityAndDoesNotCache()
    {
        var card = Piece("Sol Ring");
        var alias = Piece("Ring alias") with { CardId = card.CardId };
        var response = ProofResponse([]);
        var fixture = CreateInventoryObservation(
            SpecWithPackage("required", true, Quantity(card)) with { Mode = AgentMode.Tune },
            [card, alias], (invocation, invoke, token) => ExecuteSpellbookFixtureAsync(invocation, invoke, response, token));

        var result = await fixture.Session.ObserveSpellbookAsync(AgentKnowledgeSource.Local, fixture.Entries, fixture.Identities);

        Assert.Null(result.Error);
        var evidence = result.Value;
        Assert.NotNull(evidence);
        var proof = Assert.IsType<AgentSpellbookProof>(evidence.ComboInventory?.Proof);
        Assert.Equal(AgentSpellbookScan.Incomplete, proof.Scan);
        Assert.Contains(AgentSpellbookScanReason.AmbiguousIdentity, proof.ScanReasons);
        Assert.Equal(AgentSpellbookPackageStatus.Unknown, Assert.Single(proof.PackageResults).Status);
        var run = fixture.Store.Open(fixture.RunId).Value;
        Assert.NotNull(run);
        Assert.Empty(run.ObservationCache);
    }

    /// <summary>Checks rows beyond the included display cap even when they cannot witness a package.</summary>
    [Fact]
    public async Task ObserveSpellbook_NonTargetWithNoUsableResultPastIncludedCap_ReportsMalformedRowAndDoesNotCache()
    {
        var card = Piece("Sol Ring");
        const string fillerName = "Opt";
        var filler = Piece(fillerName);
        var rows = Enumerable.Range(1, 20).Select(index => ProofRow(index, fillerName));
        var last = Assert.IsType<JsonObject>(JsonSerializer.SerializeToNode(ProofRow(21, fillerName)));
        last["produces"] = JsonNode.Parse("""[{}]""");
        var response = ProofResponse(rows.Append(last));
        var fixture = CreateInventoryObservation(
            SpecWithPackage("required", true, Quantity(card)) with { Mode = AgentMode.Tune },
            [card, filler], (invocation, invoke, token) => ExecuteSpellbookFixtureAsync(invocation, invoke, response, token));

        var result = await fixture.Session.ObserveSpellbookAsync(AgentKnowledgeSource.Local, fixture.Entries, fixture.Identities);

        Assert.Null(result.Error);
        var evidence = result.Value;
        Assert.NotNull(evidence);
        var proof = Assert.IsType<AgentSpellbookProof>(evidence.ComboInventory?.Proof);
        Assert.Equal(AgentSpellbookScan.Incomplete, proof.Scan);
        Assert.Contains(AgentSpellbookScanReason.MalformedRow, proof.ScanReasons);
        var run = fixture.Store.Open(fixture.RunId).Value;
        Assert.NotNull(run);
        Assert.Empty(run.ObservationCache);
    }

    [Fact]
    public async Task ObserveSpellbook_ThrowingRowPastDisplayCap_IncompleteUnknownAndNotCached()
    {
        var card = Piece("Sol Ring");
        var filler = Piece("Opt");
        var rows = Enumerable.Range(1, 20).Select(index => ProofRow(index, filler.Name!));
        var response = ProofResponse(rows.Append(ProofRow(21, "Invalid surrogate")))
            .Replace("\"Invalid surrogate\"", "\"\\ud800\"", StringComparison.Ordinal);
        var fixture = CreateInventoryObservation(
            SpecWithPackage("required", true, Quantity(card)) with { Mode = AgentMode.Tune },
            [card, filler], (invocation, invoke, token) => ExecuteSpellbookFixtureAsync(invocation, invoke, response, token));

        var result = await fixture.Session.ObserveSpellbookAsync(AgentKnowledgeSource.Local, fixture.Entries, fixture.Identities);

        Assert.Null(result.Error);
        var inventory = Assert.IsType<AgentComboInventory>(result.Value!.ComboInventory);
        var proof = Assert.IsType<AgentSpellbookProof>(inventory.Proof);
        Assert.Equal(AgentSpellbookScan.Incomplete, proof.Scan);
        Assert.Contains(AgentSpellbookScanReason.MalformedRow, proof.ScanReasons);
        Assert.Equal(AgentSpellbookPackageStatus.Unknown, Assert.Single(proof.PackageResults).Status);
        Assert.Empty(fixture.Store.Open(fixture.RunId).Value!.ObservationCache);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ObserveSpellbook_MatchingRowWithoutUsableProduces_IncompleteUnknownAndNotCached(bool missing)
    {
        var card = Piece("Sol Ring");
        var row = JsonSerializer.SerializeToNode(ProofRow(1, card.Name!))!.AsObject();
        if (missing)
        {
            row.Remove("produces");
        }
        else
        {
            row["produces"] = new JsonArray();
        }

        var response = ProofResponse([row]);
        var fixture = CreateInventoryObservation(
            SpecWithPackage("required", true, Quantity(card)) with { Mode = AgentMode.Tune },
            [card], (invocation, invoke, token) => ExecuteSpellbookFixtureAsync(invocation, invoke, response, token));

        var result = await fixture.Session.ObserveSpellbookAsync(AgentKnowledgeSource.Local, fixture.Entries, fixture.Identities);

        Assert.Null(result.Error);
        var inventory = Assert.IsType<AgentComboInventory>(result.Value!.ComboInventory);
        var proof = Assert.IsType<AgentSpellbookProof>(inventory.Proof);
        Assert.Equal(AgentSpellbookScan.Incomplete, proof.Scan);
        Assert.Contains(AgentSpellbookScanReason.MalformedRow, proof.ScanReasons);
        Assert.Equal(AgentSpellbookPackageStatus.Unknown, Assert.Single(proof.PackageResults).Status);
        Assert.Empty(fixture.Store.Open(fixture.RunId).Value!.ObservationCache);
    }

    /// <summary>Supplies provider result items that carry no usable feature name.</summary>
    public static TheoryData<string> UnusableProducesItems => new()
    {
        "null",
        "7",
        "\"text\"",
        "{}",
        """{"feature":null}""",
        """{"feature":{}}""",
        """{"feature":{"name":null}}""",
        """{"feature":{"name":"  "}}""",
    };

    /// <summary>Keeps a target witness when a second result item is unusable.</summary>
    [Theory]
    [MemberData(nameof(UnusableProducesItems))]
    public Task ObserveSpellbook_TargetWithOneUsableResult_CompletesAndCaches(string item) =>
        AssertProducesScanAsync(item, target: true, usable: true);

    /// <summary>Ignores unusable items beside a usable result in a non-target row.</summary>
    [Theory]
    [MemberData(nameof(UnusableProducesItems))]
    public Task ObserveSpellbook_NonTargetWithOneUsableResult_CompletesAndCaches(string item) =>
        AssertProducesScanAsync(item, target: false, usable: true);

    /// <summary>Rejects rows that have no usable result, regardless of whether they match a target.</summary>
    [Theory]
    [MemberData(nameof(UnusableProducesItems))]
    public async Task ObserveSpellbook_OnlyResultItemIsUnusable_ReportsMalformedRow(string item)
    {
        await AssertProducesScanAsync(item, target: true, usable: false);
        await AssertProducesScanAsync(item, target: false, usable: false);
    }

    /// <summary>Checks proof status and cache eligibility for a row with the supplied result item.</summary>
    private async Task AssertProducesScanAsync(string item, bool target, bool usable)
    {
        const string cardName = "Sol Ring";
        const string fillerName = "Opt";
        var card = Piece(cardName);
        var filler = Piece(fillerName);
        var row = Assert.IsType<JsonObject>(JsonSerializer.SerializeToNode(ProofRow(1, target ? cardName : fillerName)));
        var produces = Assert.IsType<JsonArray>(row["produces"]);
        if (!usable)
        {
            produces.Clear();
        }

        produces.Add(JsonNode.Parse(item));

        var fixture = CreateInventoryObservation(
            SpecWithPackage("required", true, Quantity(card)) with { Mode = AgentMode.Tune },
            [card, filler], (invocation, invoke, token) => ExecuteSpellbookFixtureAsync(
                invocation, invoke, ProofResponse([row]), token));

        var result = await fixture.Session.ObserveSpellbookAsync(AgentKnowledgeSource.Local, fixture.Entries, fixture.Identities);

        Assert.Null(result.Error);
        var evidence = result.Value;
        Assert.NotNull(evidence);
        var inventory = Assert.IsType<AgentComboInventory>(evidence.ComboInventory);
        var proof = Assert.IsType<AgentSpellbookProof>(inventory.Proof);
        Assert.Equal(usable ? AgentSpellbookScan.Complete : AgentSpellbookScan.Incomplete, proof.Scan);
        Assert.Equal(usable
            ? target ? AgentSpellbookPackageStatus.Witnessed : AgentSpellbookPackageStatus.NotListed
            : AgentSpellbookPackageStatus.Unknown, Assert.Single(proof.PackageResults).Status);
        var run = fixture.Store.Open(fixture.RunId).Value;
        Assert.NotNull(run);
        if (usable)
        {
            Assert.DoesNotContain(AgentSpellbookScanReason.MalformedRow, proof.ScanReasons);
            Assert.Single(run.ObservationCache);
        }
        else
        {
            Assert.Contains(AgentSpellbookScanReason.MalformedRow, proof.ScanReasons);
            Assert.Empty(run.ObservationCache);
        }
    }

    [Fact]
    public async Task ObserveSpellbook_MatchingRowWithoutId_RetainsOneWitness()
    {
        var card = Piece("Sol Ring");
        var row = JsonSerializer.SerializeToNode(ProofRow(1, card.Name!))!.AsObject();
        row.Remove("id");
        var response = ProofResponse([row]);
        var fixture = CreateInventoryObservation(
            SpecWithPackage("required", true, Quantity(card)) with { Mode = AgentMode.Tune },
            [card], (invocation, invoke, token) => ExecuteSpellbookFixtureAsync(invocation, invoke, response, token));

        var result = await fixture.Session.ObserveSpellbookAsync(AgentKnowledgeSource.Local, fixture.Entries, fixture.Identities);

        Assert.Null(result.Error);
        var inventory = Assert.IsType<AgentComboInventory>(result.Value!.ComboInventory);
        var package = Assert.Single(Assert.IsType<AgentSpellbookProof>(inventory.Proof).PackageResults);
        Assert.Equal(AgentSpellbookPackageStatus.Witnessed, package.Status);
        Assert.Single(package.Witnesses);
    }

    [Fact]
    public async Task ObserveSpellbook_EmptyDeckInRunWithProofPackage_SkipsLookupAndVerdict()
    {
        var card = Piece("Sol Ring");
        var invoked = false;
        var fixture = CreateInventoryObservation(
            SpecWithPackage("required", true, Quantity(card)) with { Mode = AgentMode.Tune },
            [card], (_, _, _) =>
            {
                invoked = true;
                throw new InvalidOperationException("An empty deck must not invoke Spellbook.");
            });

        var result = await fixture.Session.ObserveSpellbookAsync(AgentKnowledgeSource.Local, [], fixture.Identities);

        Assert.False(invoked);
        Assert.Equal(AgentErrorCode.InvalidRunInput, result.Error);
        Assert.Null(result.Value);
    }

    [Fact]
    public async Task ObserveSpellbook_ThrowingRowBeforeWitness_IncompleteWitnessedAndNotCached()
    {
        var card = Piece("Sol Ring");
        var response = ProofResponse([ProofRow(1, "Invalid surrogate"), ProofRow(2, card.Name!)])
            .Replace("\"Invalid surrogate\"", "\"\\ud800\"", StringComparison.Ordinal);
        var fixture = CreateInventoryObservation(
            SpecWithPackage("required", true, Quantity(card)) with { Mode = AgentMode.Tune },
            [card], (invocation, invoke, token) => ExecuteSpellbookFixtureAsync(invocation, invoke, response, token));

        var result = await fixture.Session.ObserveSpellbookAsync(AgentKnowledgeSource.Local, fixture.Entries, fixture.Identities);

        Assert.Null(result.Error);
        var inventory = Assert.IsType<AgentComboInventory>(result.Value!.ComboInventory);
        var proof = Assert.IsType<AgentSpellbookProof>(inventory.Proof);
        Assert.Equal(AgentSpellbookScan.Incomplete, proof.Scan);
        Assert.Contains(AgentSpellbookScanReason.MalformedRow, proof.ScanReasons);
        Assert.Equal(AgentSpellbookPackageStatus.Witnessed, Assert.Single(proof.PackageResults).Status);
        Assert.Empty(fixture.Store.Open(fixture.RunId).Value!.ObservationCache);
    }

    /// <summary>Requires diagnostics for both truncation and malformed rows beyond the display cap.</summary>
    [Fact]
    public async Task ObserveSpellbook_InvalidDescriptionPastAlmostIncludedCap_ReportsBothCauses()
    {
        const string cardName = "Sol Ring";
        var card = Piece(cardName);
        var page = Assert.IsType<JsonObject>(JsonNode.Parse(ProofResponse([ProofRow(1, cardName)])));
        var almostIncluded = new JsonArray(Enumerable.Range(1, 16)
            .Select(index => JsonSerializer.SerializeToNode(ProofRow(index, cardName, "Voltaic Key")))
            .ToArray());
        var last = Assert.IsType<JsonObject>(almostIncluded[15]);
        last["description"] = 42;
        Assert.IsType<JsonObject>(page["results"])["almostIncluded"] = almostIncluded;
        var fixture = CreateInventoryObservation(
            SpecWithPackage("required", true, Quantity(card)) with { Mode = AgentMode.Tune },
            [card], (invocation, invoke, token) => ExecuteSpellbookFixtureAsync(invocation, invoke, page.ToJsonString(), token));

        var result = await fixture.Session.ObserveSpellbookAsync(AgentKnowledgeSource.Local, fixture.Entries, fixture.Identities);

        Assert.Null(result.Error);
        var evidence = result.Value;
        Assert.NotNull(evidence);
        Assert.Equal(AgentEvidenceCompleteness.Partial, evidence.Completeness);
        Assert.False(Assert.IsType<AgentComboInventory>(evidence.ComboInventory).AbsenceKnown);
        Assert.Equal("Provider evidence was truncated. The provider's almost-included bucket could not be fully read.",
            evidence.Diagnostic);
    }

    [Theory]
    [InlineData("""{"uses":[1]}""", false)]
    [InlineData("""{"uses":[{"card":{"name":"Sol Ring"}},{"card":{}}],"produces":[{"feature":{"name":"R"}}]}""", false)]
    [InlineData("""{"produces":[{"feature":{"name":"R"}}]}""", false)]
    [InlineData("""{"uses":[{"card":{"name":"Sol Ring"}}],"produces":[]}""", false)]
    [InlineData("""{"uses":[{"card":{"name":"Sol Ring"}},{"card":{}}],"produces":[{"feature":{"name":"R"}}]}""", true)]
    public async Task ObserveSpellbook_MalformedAlmostIncludedRow_PartialWitnessedAndUnblocked(string malformedRow, bool truncated)
    {
        var card = Piece("Sol Ring");
        var page = JsonNode.Parse(ProofResponse([ProofRow(1, card.Name!)]))!;
        var almostIncluded = new JsonArray(JsonNode.Parse(malformedRow));
        if (truncated)
        {
            foreach (var index in Enumerable.Range(2, 16))
            {
                almostIncluded.Add(JsonSerializer.SerializeToNode(ProofRow(index, card.Name!, "Voltaic Key")));
            }
        }

        page["results"]!["almostIncluded"] = almostIncluded;
        var response = page.ToJsonString();
        var fixture = CreateInventoryObservation(
            SpecWithPackage("required", true, Quantity(card)) with { Mode = AgentMode.Tune },
            [card], (invocation, invoke, token) => ExecuteSpellbookFixtureAsync(invocation, invoke, response, token));

        var result = await fixture.Session.ObserveSpellbookAsync(AgentKnowledgeSource.Local, fixture.Entries, fixture.Identities);

        Assert.Null(result.Error);
        Assert.Equal(AgentEvidenceCompleteness.Partial, result.Value!.Completeness);
        Assert.Equal(truncated, result.Value.Truncated);
        Assert.Equal(truncated
            ? "Provider evidence was truncated. The provider's almost-included bucket could not be fully read."
            : "The provider's almost-included bucket could not be fully read.", result.Value.Diagnostic);
        var observed = Assert.IsType<ObservedSpellbook>(result.Value.Result);
        Assert.Equal(truncated ? 15 : 0, observed.AlmostIncludedCombos.Count);
        var inventory = Assert.IsType<AgentComboInventory>(result.Value.ComboInventory);
        Assert.False(inventory.AbsenceKnown);
        var proof = Assert.IsType<AgentSpellbookProof>(inventory.Proof);
        Assert.Equal(AgentSpellbookScan.Complete, proof.Scan);
        Assert.Equal(AgentSpellbookPackageStatus.Witnessed, Assert.Single(proof.PackageResults).Status);
        Assert.Empty(inventory.RequiredPackageBlockers);
    }

    [Fact]
    public async Task ObserveSpellbook_MissingIncludedBucket_UnknownAndNotCached()
    {
        const string response = """{"next":null,"results":{"almostIncluded":[]}}""";
        await AssertMissingIncludedBucketAsync(response);
    }

    [Theory]
    [InlineData("""{"next":null,"results":{"almostIncluded":[]}}""")]
    [InlineData("""{"next":null,"results":{}}""")]
    [InlineData("[]")]
    public async Task ObserveSpellbook_MissingIncludedBucket_ReportsDiagnosticAndHealthIncident(string response)
    {
        await AssertMissingIncludedBucketAsync(response);
    }

    [Fact]
    public async Task ObserveSpellbook_MissingIncludedBucket_IncludesHealthReasonInOutcome()
    {
        var card = Piece("Sol Ring");
        const string response = """{"next":null,"results":{"almostIncluded":[]}}""";
        var fixture = CreateInventoryObservation(
            SpecWithPackage("required", true, Quantity(card)) with { Mode = AgentMode.Tune },
            [card], (invocation, invoke, token) => ExecuteSpellbookFixtureAsync(invocation, invoke, response, token));

        var result = await fixture.Session.ObserveSpellbookAsync(AgentKnowledgeSource.Local, fixture.Entries, fixture.Identities);

        Assert.Null(result.Error);
        const string reason = "The provider's included bucket could not be read.";
        var incident = Assert.Single(fixture.Store.Open(fixture.RunId).Value!.ObservationHealth);
        Assert.Equal(reason, incident.Reason);
        var outcome = Assert.IsType<AgentRunOutcome>(fixture.Store.BuildOutcome(fixture.RunId).Value);
        var observation = Assert.Single(outcome.Uncertainties,
            uncertainty => uncertainty.StartsWith("Observation 'spellbook' ", StringComparison.Ordinal));
        Assert.Contains(reason, observation);
    }

    [Fact]
    public void BuildOutcome_ObservationHealthReasonIsNull_ReportsStatusOnly()
    {
        var card = Piece("Sol Ring");
        var fixture = CreateInventoryObservation(
            SpecWithPackage("required", true, Quantity(card)) with { Mode = AgentMode.Tune },
            [card], (_, _, _) => throw new InvalidOperationException());
        var reservation = Assert.IsType<AgentReservation>(fixture.Store.Reserve(fixture.RunId, AgentOperation.Observe).Value);
        var evidence = new AgentEvidence<ObservedSpellbook>
        {
            EvidenceId = reservation.ReservationId,
            Tool = "spellbook",
            Provider = AgentProvider.Spellbook,
            DeckRevisionId = fixture.RevisionId,
            ObservedAt = reservation.CreatedAt,
            Status = AgentEvidenceStatus.NoData
        };
        var health = new AgentObservationHealth
        {
            Tool = evidence.Tool,
            Source = AgentProvider.Spellbook,
            ParameterHash = "spellbook",
            ObservedAt = evidence.ObservedAt,
            Status = evidence.Status,
            Reason = null!
        };
        Assert.Null(fixture.Store.Complete(fixture.RunId, reservation.ReservationId,
            AgentReservationStatus.Succeeded, evidence, health, cacheKey: null).Error);
        Assert.Null(Assert.Single(fixture.Store.Open(fixture.RunId).Value!.ObservationHealth).Reason);

        var outcome = Assert.IsType<AgentRunOutcome>(fixture.Store.BuildOutcome(fixture.RunId).Value);
        var observation = Assert.Single(outcome.Uncertainties,
            uncertainty => uncertainty.StartsWith("Observation 'spellbook' ", StringComparison.Ordinal));
        Assert.Equal("Observation 'spellbook' from Spellbook reported NoData.", observation);
    }

    private async Task AssertMissingIncludedBucketAsync(string response)
    {
        var card = Piece("Sol Ring");
        var fixture = CreateInventoryObservation(
            SpecWithPackage("required", true, Quantity(card)) with { Mode = AgentMode.Tune },
            [card], (invocation, invoke, token) => ExecuteSpellbookFixtureAsync(invocation, invoke, response, token));

        var result = await fixture.Session.ObserveSpellbookAsync(AgentKnowledgeSource.Local, fixture.Entries, fixture.Identities);

        Assert.Null(result.Error);
        Assert.Equal(AgentEvidenceCompleteness.Unknown, result.Value!.Completeness);
        var inventory = Assert.IsType<AgentComboInventory>(result.Value.ComboInventory);
        var proof = Assert.IsType<AgentSpellbookProof>(inventory.Proof);
        Assert.Equal(AgentSpellbookScan.Incomplete, proof.Scan);
        Assert.Contains(AgentSpellbookScanReason.MissingBucket, proof.ScanReasons);
        Assert.Equal(AgentSpellbookPackageStatus.Unknown, Assert.Single(proof.PackageResults).Status);
        Assert.Empty(fixture.Store.Open(fixture.RunId).Value!.ObservationCache);
        var diagnostic = Assert.IsType<string>(result.Value.Diagnostic);
        Assert.False(string.IsNullOrWhiteSpace(diagnostic));
        Assert.Matches(@"(?i)(?<!almost-)\bincluded\b", diagnostic);

        var incident = Assert.Single(fixture.Store.Open(fixture.RunId).Value!.ObservationHealth);
        Assert.Equal("spellbook", incident.Tool);
        var reason = Assert.IsType<string>(incident.Reason);
        Assert.False(string.IsNullOrWhiteSpace(reason));
        Assert.Equal(diagnostic, reason);
    }

    [Fact]
    public async Task ObserveSpellbook_MissingIncludedBucketAndMoreResults_ReportsBothCauses()
    {
        var card = Piece("Sol Ring");
        const string response = """{"next":"https://example.test/next","results":{"almostIncluded":[]}}""";
        var fixture = CreateInventoryObservation(
            SpecWithPackage("required", true, Quantity(card)) with { Mode = AgentMode.Tune },
            [card], (invocation, invoke, token) => ExecuteSpellbookFixtureAsync(invocation, invoke, response, token));

        var result = await fixture.Session.ObserveSpellbookAsync(AgentKnowledgeSource.Local, fixture.Entries, fixture.Identities);

        Assert.Null(result.Error);
        var inventory = Assert.IsType<AgentComboInventory>(result.Value!.ComboInventory);
        var proof = Assert.IsType<AgentSpellbookProof>(inventory.Proof);
        Assert.Contains(AgentSpellbookScanReason.MissingBucket, proof.ScanReasons);
        Assert.Contains(AgentSpellbookScanReason.MoreResults, proof.ScanReasons);
        var diagnostic = Assert.IsType<string>(result.Value.Diagnostic);
        Assert.Matches(@"(?i)(?<!almost-)\bincluded\b", diagnostic);
        Assert.Contains("more results", diagnostic, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Reports a missing package card when the provider lists the combo only as almost included.</summary>
    [Fact]
    public async Task ObserveSpellbook_PackageOnlyAlmostIncluded_ReportsCardsNotInDeck()
    {
        const string packageId = "required";
        var present = Piece("Sol Ring");
        var missing = Piece("Voltaic Key");
        var page = JsonNode.Parse(ProofResponse([]))!.AsObject();
        page["results"]!["almostIncluded"] = JsonSerializer.SerializeToNode(new[] { ProofRow(1, present.Name!, missing.Name!) });
        var response = page.ToJsonString();
        var catalog = new AgentRunCardCatalog(AgentRunCardCatalog.BlobKind, new Dictionary<Guid, AgentRunCatalogCard>
        {
            [present.CardId!.Value] = new() { Name = present.Name! },
        });
        var fixture = CreateInventoryObservation(
            SpecWithPackage(packageId, true, Quantity(present), Quantity(missing)) with { Mode = AgentMode.Tune },
            [present], (invocation, invoke, token) => ExecuteSpellbookFixtureAsync(invocation, invoke, response, token),
            blobs: [JsonSerializer.SerializeToElement(catalog, AgentCommandJson.Stored)]);
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var root = new RootCommand
        {
            AgentCommands.Build(name => name == "MTG_DATA_DIR" ? _root : null, stdout, stderr, TextReader.Null,
                TimeProvider.System, new LocalNtfsProbe(), (_, _, _) => fixture.Session,
                cardResolutionServices: null, goalEvidenceProducerFactory: null)
        };

        var code = await AgentToolCommandLine.InvokeAsync(root,
            ["agent", "observe", fixture.RunId, "spellbook", "--revision", fixture.RevisionId.ToString("D")]);

        Assert.True(code == AgentCommandExitCodes.Ok, stdout.ToString());
        Assert.Equal("", stderr.ToString());
        using var document = JsonDocument.Parse(stdout.ToString());
        var evidence = document.RootElement.GetProperty("data");
        var observed = evidence.GetProperty("result");
        Assert.Empty(observed.GetProperty("includedCombos").EnumerateArray());
        Assert.Single(observed.GetProperty("almostIncludedCombos").EnumerateArray());
        var inventory = evidence.GetProperty("comboInventory");
        var proof = inventory.GetProperty("proof");
        Assert.Equal("Exact", proof.GetProperty("coverage").GetString());
        Assert.Equal("Complete", proof.GetProperty("scan").GetString());
        var result = Assert.Single(proof.GetProperty("packageResults").EnumerateArray());
        Assert.Equal(packageId, result.GetProperty("packageId").GetString());
        Assert.Equal("Unsupported", result.GetProperty("status").GetString());
        Assert.Equal("CardsNotInDeck", result.GetProperty("reason").GetString());

        var outcome = Assert.IsType<AgentRunOutcome>(fixture.Store.BuildOutcome(fixture.RunId).Value);
        Assert.Contains(packageId, outcome.LostRequiredPackageIds);
        Assert.DoesNotContain($"Required package '{packageId}' was not listed by Spellbook.", outcome.Uncertainties);
    }

    [Fact]
    public async Task ObserveSpellbook_SharedNameWithExtraUnsharedPiece_CompleteAndNotListed()
    {
        var card = Piece("Sol Ring");
        var alias = Piece("Ring alias");
        var extra = Piece("Opt");
        var response = ProofResponse([ProofRow(1, card.Name!, extra.Name!)]);
        var fixture = CreateInventoryObservation(
            SpecWithPackage("required", true, Quantity(card), Quantity(alias)) with { Mode = AgentMode.Tune },
            [card, alias, extra], async (invocation, invoke, token) =>
            {
                var outcome = await ExecuteSpellbookFixtureAsync(invocation, invoke, response, token,
                    new Dictionary<string, string> { [alias.Name!] = card.Name! });
                var observation = Assert.IsType<SpellbookObservationData>(outcome.Data);
                Assert.Empty(Assert.IsType<CommanderSpellbookProof>(observation.Combos.Proof).Candidates);
                return outcome;
            });

        var result = await fixture.Session.ObserveSpellbookAsync(AgentKnowledgeSource.Local, fixture.Entries, fixture.Identities);

        Assert.Null(result.Error);
        var inventory = Assert.IsType<AgentComboInventory>(result.Value!.ComboInventory);
        var proof = Assert.IsType<AgentSpellbookProof>(inventory.Proof);
        Assert.Equal(AgentSpellbookScan.Complete, proof.Scan);
        Assert.Equal(AgentSpellbookPackageStatus.NotListed, Assert.Single(proof.PackageResults).Status);
    }

    /// <summary>Verifies that a projected candidate with an unbound piece cannot become a witness.</summary>
    [Fact]
    public async Task ObserveSpellbook_CandidatePieceUnbound_IncompleteAndNotCached()
    {
        var card = Piece("Sol Ring");
        var rows = Enumerable.Range(1, 21).Select(index => ProofRow(index, index == 21 ? "Sol Ring" : "Opt"));
        var response = ProofResponse(rows);
        var fixture = CreateInventoryObservation(
            SpecWithPackage("required", true, Quantity(card)) with { Mode = AgentMode.Tune },
            [card, Piece("Opt")], async (invocation, invoke, token) =>
            {
                var envelope = await ExecuteSpellbookFixtureAsync(invocation, invoke, response, token);
                var data = Assert.IsType<SpellbookObservationData>(envelope.Data);
                var proof = Assert.IsType<CommanderSpellbookProof>(data.Combos.Proof);
                var candidate = Assert.Single(proof.Candidates);
                var details = Assert.IsType<SpellbookComboInventory>(candidate.Combo.InventoryDetails);
                var changed = details with { Pieces = [Assert.Single(details.Pieces) with { Name = "Unsubmitted card" }] };
                var changedCandidate = candidate with { Combo = candidate.Combo with { InventoryDetails = changed } };
                return envelope with
                {
                    Data = data with { Combos = data.Combos with { Proof = proof with { Candidates = [changedCandidate] } } },
                };
            });

        var result = await fixture.Session.ObserveSpellbookAsync(AgentKnowledgeSource.Local, fixture.Entries, fixture.Identities);

        Assert.Null(result.Error);
        var inventory = Assert.IsType<AgentComboInventory>(result.Value!.ComboInventory);
        var proof = Assert.IsType<AgentSpellbookProof>(inventory.Proof);
        Assert.Equal(AgentSpellbookCoverage.Exact, proof.Coverage);
        Assert.Equal(AgentSpellbookScan.Incomplete, proof.Scan);
        Assert.Equal(AgentSpellbookScanReason.UnboundName, Assert.Single(proof.ScanReasons));
        Assert.Contains("A provider row could not be matched to the deck.", result.Value.Diagnostic);
        Assert.Empty(Assert.Single(proof.PackageResults).Witnesses);
        Assert.Equal("required", Assert.Single(inventory.RequiredPackageBlockers));
        Assert.Empty(fixture.Store.Open(fixture.RunId).Value!.ObservationCache);
    }

    /// <summary>Verifies that a missing display-only bucket does not block an included witness.</summary>
    [Fact]
    public async Task ObserveSpellbook_AlmostIncludedMissing_PartialAndWitnessed()
    {
        var card = Piece("Sol Ring");
        var response = ProofResponse([ProofRow(1, card.Name!)], includeAlmost: false);
        var fixture = CreateInventoryObservation(
            SpecWithPackage("required", true, Quantity(card)) with { Mode = AgentMode.Tune },
            [card], (invocation, invoke, token) => ExecuteSpellbookFixtureAsync(invocation, invoke, response, token));

        var result = await fixture.Session.ObserveSpellbookAsync(AgentKnowledgeSource.Local, fixture.Entries, fixture.Identities);

        Assert.Null(result.Error);
        Assert.Equal(AgentEvidenceCompleteness.Partial, result.Value!.Completeness);
        Assert.Equal("The provider's almost-included bucket could not be fully read.", result.Value.Diagnostic);
        var inventory = Assert.IsType<AgentComboInventory>(result.Value.ComboInventory);
        Assert.Equal(AgentSpellbookPackageStatus.Witnessed,
            Assert.Single(Assert.IsType<AgentSpellbookProof>(inventory.Proof).PackageResults).Status);
        Assert.Empty(inventory.RequiredPackageBlockers);
        Assert.Null(fixture.Store.Finish(fixture.RunId, fixture.RevisionId).Error);
    }

    /// <summary>Verifies that cancellation or expiry in transport or after the reply persists neither a proof nor a cache entry.</summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task ObserveSpellbook_InterruptedAroundTransport_FailedWithoutProofOrCache(bool duringTransport, bool expire)
    {
        var card = Piece("Sol Ring");
        var response = ProofResponse([ProofRow(1, card.Name!)]);
        using var caller = new CancellationTokenSource();
        var clock = new AgentObservationTests.ManualTimeProvider();
        var requests = 0;
        void Interrupt()
        {
            if (expire)
            {
                clock.Advance(TimeSpan.FromMinutes(1));
            }
            else
            {
                caller.Cancel();
            }
        }


        var fixture = CreateInventoryObservation(
            SpecWithPackage("required", true, Quantity(card)) with { Mode = AgentMode.Tune },
            [card], async (invocation, invoke, token) =>
            {
                var envelope = await ExecuteSpellbookFixtureAsync(invocation, invoke, response, token,
                    onRequest: (_, requestToken) =>
                    {
                        requests++;
                        if (duringTransport)
                        {
                            Interrupt();
                            requestToken.ThrowIfCancellationRequested();
                        }

                        return Task.CompletedTask;
                    });
                Interrupt();
                return envelope;
            }, timeProvider: clock);

        var result = await fixture.Session.ObserveSpellbookAsync(AgentKnowledgeSource.Local, fixture.Entries, fixture.Identities, caller.Token);

        Assert.Equal(1, requests);
        Assert.Equal(expire ? AgentErrorCode.DeadlineExpired : AgentErrorCode.ObservationCancelled, result.Error);
        Assert.Null(Assert.IsType<AgentComboInventory>(result.Value!.ComboInventory).Proof);
        var state = fixture.Store.Open(fixture.RunId).Value!;
        Assert.Empty(state.ObservationCache);
        Assert.Equal(AgentReservationStatus.Failed, Assert.Single(state.Reservations).Status);
        var stored = Assert.Single(state.BlobHashes.Select(hash => fixture.Store.ReadBlob(fixture.RunId, hash).Value),
            blob => blob.TryGetProperty("evidenceId", out var id) && id.GetGuid() == result.Value!.EvidenceId);
        Assert.Null(stored.Deserialize<AgentEvidence<ObservedSpellbook>>(AgentCommandJson.Stored)!.ComboInventory!.Proof);
    }

    /// <summary>Verifies that a reused answer retains its bound inventory and proof without another request.</summary>
    [Fact]
    public async Task ObserveSpellbook_ProofCacheHit_KeepsStoredInventoryAndProof()
    {
        var card = Piece("Ring alias");
        var response = ProofResponse([ProofRow(1, "Sol Ring")]);
        var requests = 0;
        var fixture = CreateInventoryObservation(
            SpecWithPackage("required", true, Quantity(card)) with { Mode = AgentMode.Tune },
            [card], (invocation, invoke, token) => ExecuteSpellbookFixtureAsync(invocation, invoke, response, token,
                new Dictionary<string, string> { [card.Name!] = "Sol Ring" }, (_, _) =>
                {
                    requests++;
                    return Task.CompletedTask;
                }), observations: 2);

        var first = await fixture.Session.ObserveSpellbookAsync(AgentKnowledgeSource.Local, fixture.Entries, fixture.Identities);
        var second = await fixture.Session.ObserveSpellbookAsync(AgentKnowledgeSource.Local, fixture.Entries, fixture.Identities);

        Assert.Null(first.Error);
        Assert.Null(second.Error);
        Assert.Equal(1, requests);
        Assert.Equal(first.Value!.EvidenceId, second.Value!.ReusedEvidenceId);
        Assert.NotNull(second.Value.ComboInventory?.Proof);
        Assert.Equal(JsonSerializer.Serialize(first.Value.ComboInventory, AgentCommandJson.Stored),
            JsonSerializer.Serialize(second.Value.ComboInventory, AgentCommandJson.Stored));
    }

    /// <summary>Verifies that an otherwise reusable answer under the legacy key or another target key is ignored.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ObserveSpellbook_WrongProjectionCacheKey_RequestsFreshProof(bool otherTargets)
    {
        var card = Piece("Sol Ring");
        var response = ProofResponse([ProofRow(1, card.Name!)]);
        var requests = 0;
        var fixture = CreateInventoryObservation(
            SpecWithPackage("required", true, Quantity(card)) with { Mode = AgentMode.Tune },
            [card, Piece("Opt")], (invocation, invoke, token) => ExecuteSpellbookFixtureAsync(invocation, invoke, response, token,
                onRequest: (_, _) =>
                {
                    requests++;
                    return Task.CompletedTask;
                }), observations: 3);

        var first = await fixture.Session.ObserveSpellbookAsync(AgentKnowledgeSource.Local, fixture.Entries, fixture.Identities);
        Assert.Null(first.Error);
        var evidence = first.Value!;
        var reversed = fixture.Entries.Reverse().ToArray();
        var parameterHash = AgentLocalFingerprint.Hash(new
        {
            Entries = reversed,
            CardIds = reversed.Select(entry => fixture.Identities[entry.Name].CardId).ToArray(),
        });
        var state = fixture.Store.Open(fixture.RunId).Value!;
        var key = AgentLocalFingerprint.Hash(new
        {
            evidence.SchemaVersion,
            evidence.Tool,
            evidence.DeckRevisionId,
            evidence.IntentRevisionId,
            ParameterHash = parameterHash,
            evidence.Settings,
            Fingerprint = evidence.Fingerprint with { ResponseHash = null, ResponseObservedAt = null },
            state.ObservationSource!.ContextHash,
            FlagsHash = (string?)null,
        });
        var staleKey = otherTargets ? AgentLocalFingerprint.Hash(new
        {
            key,
            AgentSpellbookProof.CurrentProjectionVersion,
            Targets = new[] { new { PackageId = "required", EntryNames = new[] { "Opt" } } },
        }) : key;
        var reservation = fixture.Store.Reserve(fixture.RunId, AgentOperation.Observe, state.ObservationSource, fixture.RevisionId).Value!;
        Assert.Null(fixture.Store.CompleteObservation(fixture.RunId, reservation.ReservationId,
            AgentReservationStatus.Succeeded, evidence with { EvidenceId = reservation.ReservationId, ParameterHash = parameterHash },
            null, [staleKey]).Error);
        Assert.Contains(staleKey, fixture.Store.Open(fixture.RunId).Value!.ObservationCache.Keys);

        var fresh = await fixture.Session.ObserveSpellbookAsync(AgentKnowledgeSource.Local, reversed, fixture.Identities);

        Assert.Null(fresh.Error);
        Assert.NotNull(fresh.Value!.ComboInventory?.Proof);
        Assert.Null(fresh.Value.ReusedEvidenceId);
        Assert.Equal(2, requests);
    }

    /// <summary>Verifies that observations without a gated package retain the standard request body.</summary>
    [Fact]
    public async Task ObserveSpellbook_NoGatedPackage_UsesStandardBodyWithoutProof()
    {
        var card = Piece("Sol Ring") with { Quantity = 2 };
        var response = ProofResponse([ProofRow(1, card.Name!)]);
        string? requestBody = null;
        var fixture = CreateInventoryObservation(
            SpecWithPackage("confirmed", false, Quantity(card)) with { Mode = AgentMode.Tune },
            [card], (invocation, invoke, token) =>
            {
                Assert.Null(invocation.SpellbookProofTargets);
                return ExecuteSpellbookFixtureAsync(invocation, invoke, response, token,
                    onRequest: async (request, requestToken) => requestBody = await request.Content!.ReadAsStringAsync(requestToken));
            });

        var result = await fixture.Session.ObserveSpellbookAsync(AgentKnowledgeSource.Local, fixture.Entries, fixture.Identities);

        Assert.Null(result.Error);
        Assert.Null(result.Value!.ComboInventory!.Proof);
        Assert.Equal(CommanderSpellbookService.BuildRequestJson([], [card.Name!]), requestBody);
    }

    internal static object ProofRow(int index, params string[] names) => new
    {
        id = $"variant-{index}",
        uses = names.Select(name => new { card = new { name }, quantity = 1, mustBeCommander = false }),
        requires = Array.Empty<object>(),
        produces = new[] { new { feature = new { name = $"Result {index}" } } },
    };

    internal static string ProofResponse(IEnumerable<object> rows, bool includeAlmost = true)
    {
        var results = new Dictionary<string, object> { ["included"] = rows };
        if (includeAlmost)
        {
            results["almostIncluded"] = Array.Empty<object>();
        }

        return JsonSerializer.Serialize(new { next = (string?)null, results });
    }

    /// <summary>Verifies that persisted Tune Spellbook evidence satisfies the sealed package evidence provenance check.</summary>
    [Fact]
    public async Task Inventory_TuneWithSealedParameter_PassesPackageEvidenceProvenance()
    {
        var first = Piece("Sol Ring");
        var second = Piece("Voltaic Key");
        var spec = SpecWithPackage("required", true, Quantity(first), Quantity(second)) with
        {
            Mode = AgentMode.Tune,
            ToolSettings = new AgentToolSettings
            {
                Parameters = new Dictionary<string, string> { ["fixtureParameter"] = "sealed" },
            },
        };
        var combo = new SpellbookCombo(["Sol Ring", "Voltaic Key"], ["Infinite mana"], "");
        var combos = new CommanderSpellbookResult([combo], [])
        {
            Truncation = new SpellbookResultTruncation { IncludedTotal = 1, IncludedReturned = 1, AlmostTotal = 0 },
        };
        var (_, store, runId, revisionId) = await ObserveInventoryAsync(spec, [first, second], combos);
        var state = store.Open(runId).Value!;
        var revision = store.ReadRevision(runId, revisionId).Value!;
        var stored = store.ReadAnalyzeEvidence(runId, state, new Dictionary<Guid, AgentDeckRevision>
        {
            [revisionId] = revision,
        }).Value!;
        var evidence = stored.Packages[revisionId];
        var request = new AgentEvaluationRequest
        {
            Spec = state.RunSpec,
            Baseline = new AgentEvaluationRevision
            {
                Revision = revision,
                Validation = new AgentDeckValidationResult
                {
                    Status = AgentDeckValidationStatus.Pass,
                    TotalCardCount = 2,
                    Failures = [],
                    Unknowns = [],
                },
                PackageEvidence = evidence,
            },
            EvidenceWindowStart = state.RunSpec.Authorization.Budget.StartedAt,
            EvidenceWindowEnd = state.RunSpec.Authorization.Budget.Deadline,
        };

        Assert.Empty(AgentEvaluationEvidence.CheckProblems(request, revision, evidence, allowPartial: true));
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
        var fixture = CreateInventoryObservation(spec, pieces, (invocation, _, _) => Task.FromResult(new AgentToolEnvelope
        {
            Tool = invocation.Tool,
            KnowledgeSource = "local",
            Ok = combos is not null,
            Data = combos is not null ? new SpellbookObservationData(pieces.Select(ToEntry).ToArray(), combos) : null,
        }));
        var result = await fixture.Session.ObserveSpellbookAsync(AgentKnowledgeSource.Local, fixture.Entries, fixture.Identities);
        Assert.Equal(combos is null ? AgentErrorCode.ObservationFailed : (AgentErrorCode?)null, result.Error);
        return (Assert.IsType<AgentEvidence<ObservedSpellbook>>(result.Value), fixture.Store, fixture.RunId, fixture.RevisionId);
    }

    private (AgentObservationSession Session, AgentRunStore Store, string RunId, Guid RevisionId,
        DeckEntry[] Entries, IReadOnlyDictionary<string, AgentResolvedCardIdentity> Identities)
        CreateProjectionDowngradeObservation(bool unsupportedBoard, bool ambiguous, bool truncated)
    {
        var first = Piece("Sol Ring");
        var second = Piece("Voltaic Key");
        var alias = Piece("Ring alias");
        var spec = SpecWithPackage("required", true, ambiguous
            ? [Quantity(first), Quantity(second)]
            : [Quantity(first)]) with
        { Mode = AgentMode.Tune };
        var rows = Enumerable.Range(1, truncated ? 21 : 1)
            .Select(index => ambiguous ? ProofRow(index, first.Name!, second.Name!) : ProofRow(index, first.Name!));
        var response = ProofResponse(rows);
        var aliases = ambiguous ? new Dictionary<string, string> { [alias.Name!] = first.Name! } : null;
        AgentComboPiece[] pieces = ambiguous ? [first, alias, second] : [first];
        if (unsupportedBoard)
        {
            pieces = [.. pieces, Piece("Opt")];
        }

        var fixture = CreateInventoryObservation(spec, pieces,
            (invocation, invoke, token) => ExecuteSpellbookFixtureAsync(invocation, invoke, response, token, aliases),
            observations: 2);
        if (unsupportedBoard)
        {
            fixture.Entries[^1] = fixture.Entries[^1] with { Board = "sideboard" };
        }

        return fixture;
    }

    private (AgentObservationSession Session, AgentRunStore Store, string RunId, Guid RevisionId,
        DeckEntry[] Entries, IReadOnlyDictionary<string, AgentResolvedCardIdentity> Identities) CreateInventoryObservation(
        AgentRunSpec spec, IReadOnlyList<AgentComboPiece> pieces,
        Func<AgentToolInvocation, Func<IServiceProvider, CancellationToken, Task<AgentToolOutcome>>,
            CancellationToken, Task<AgentToolEnvelope>> execute,
        int observations = 1, TimeProvider? timeProvider = null, IReadOnlyList<JsonElement>? blobs = null)
    {
        var clock = timeProvider ?? TimeProvider.System;
        var runId = Guid.NewGuid();
        var runKey = runId.ToString("D");
        var now = clock.GetUtcNow();
        var duration = TimeSpan.FromMinutes(1);
        var revision = new AgentDeckRevision
        {
            RevisionId = Guid.NewGuid(),
            DeckHash = "inventory-deck",
            Entries = pieces.Select(Quantity).ToArray(),
            IntentRevisionId = Guid.NewGuid(),
            CreatedAt = now,
        };
        var store = new AgentRunStore(_root, new LocalNtfsProbe(), clock);
        var created = store.Create(spec with
        {
            RunId = runId,
            InitialDeckHash = revision.DeckHash,
            Authorization = new AgentRunAuthorization
            {
                AuthorizedBy = AgentAuthority.User,
                Mode = spec.Mode,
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
        }, revision, blobs);
        Assert.Null(created.Error);

        var entries = pieces.Select(ToEntry).ToArray();
        var identities = pieces.ToDictionary(piece => piece.Name!,
            piece => new AgentResolvedCardIdentity { CardId = piece.CardId!.Value });
        var session = new AgentObservationSession(store, runKey, _root, _root, clock, _ => null,
            (invocation, invoke, _, token) => execute(invocation, invoke, token));
        return (session, store, runKey, revision.RevisionId, entries, identities);
    }

    private static DeckEntry ToEntry(AgentComboPiece piece) => new()
    {
        Name = piece.Name!,
        NormalizedName = piece.Name!.ToLowerInvariant(),
        Quantity = piece.Quantity!.Value,
        Board = piece.DeckZone == AgentZone.CommandZone ? "commander" : "mainboard",
    };

    private async Task<AgentToolEnvelope> ExecuteSpellbookFixtureAsync(
        AgentToolInvocation invocation, Func<IServiceProvider, CancellationToken, Task<AgentToolOutcome>> invoke,
        string response, CancellationToken token, IReadOnlyDictionary<string, string>? aliases = null,
        Func<HttpRequestMessage, CancellationToken, Task>? onRequest = null, Exception? resolverError = null)
    {
        using var services = CreateSpellbookFixtureHost(
            _root, invocation.SpellbookProofTargets, response, aliases, onRequest, resolverError);
        var outcome = await invoke(services, token);
        return new AgentToolEnvelope
        {
            Tool = invocation.Tool,
            KnowledgeSource = "local",
            Ok = outcome.ErrorMessage is null,
            Data = outcome.Data,
        };
    }

    internal static ServiceProvider CreateSpellbookFixtureHost(
        string directory, IReadOnlyList<IReadOnlyList<string>>? proofTargets, string response,
        IReadOnlyDictionary<string, string>? aliases = null,
        Func<HttpRequestMessage, CancellationToken, Task>? onRequest = null, Exception? resolverError = null) =>
        AgentToolHost.Build(new AgentToolHostOptions(AgentKnowledgeSource.Local, directory, directory, null),
            requestBudget: null, sealedFlags: new Dictionary<string, bool>(), needsLocalKnowledge: false,
            configureServices: registrations =>
            {
                registrations.AddSingleton<ICanonicalCardNameResolver>(new FixtureCanonicalNames(aliases, resolverError));
                registrations.UseIsolatedSpellbookPipeline();
                registrations.AddHttpClient("commander-spellbook")
                    .ConfigurePrimaryHttpMessageHandler(() => new SpellbookHandler(response, onRequest));
            }, proofTargets: proofTargets);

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
        registrations.UseIsolatedSpellbookPipeline();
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
