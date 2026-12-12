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
}
