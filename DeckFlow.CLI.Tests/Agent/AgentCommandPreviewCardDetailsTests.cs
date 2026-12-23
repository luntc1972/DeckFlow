using System.Text.Json;
using DeckFlow.CLI.Agent;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Tests.Agent.Fixtures;
using Microsoft.Extensions.DependencyInjection;
using static DeckFlow.Core.Tests.Agent.Fixtures.AgentWorkflowFixture;

namespace DeckFlow.Core.Tests.Agent;

/// <summary>Checks the display data and provider limits of preview catalog extensions.</summary>
public sealed class AgentCommandPreviewCardDetailsTests
{
    private static readonly Guid CommanderId = AgentWorkflowFixture.Commander;
    private static readonly Guid Added = AgentPreviewResolutionFixture.AddedCard;

    /// <summary>Stores verified display data in the extension without owner categories or the initial marker.</summary>
    [Fact]
    public async Task Preview_ApprovedNewCard_StoresDetailsInExtension()
    {
        using var run = new DetailsRun();
        var initial = await run.InitAsync();
        var store = new AgentRunStore(run.Root, run, TimeProvider.System);
        var runId = initial.RunId.ToString("D");
        var initialCatalog = Assert.Single(initial.BlobHashes
            .Select(hash => AgentRunCardCatalog.TryRead(AgentCommandException.Require(store.ReadBlob(runId, hash))))
            .OfType<AgentRunCardCatalog>());
        Assert.NotNull(initialCatalog.CardDetails);
        Assert.DoesNotContain(Added, initialCatalog.Cards.Keys);

        using var input = new StringReader(JsonSerializer.Serialize(new
        {
            BaseRevisionId = initial.CurrentRevisionId,
            Adds = new[] { Card(Added) },
            Removes = new[] { Card(Island) }
        }, AgentCommandJson.Output));
        var preview = run.Session(input);
        await preview.PreviewAsync(new AgentCommands.Request { RunId = runId, State = initial }, CancellationToken.None);

        var state = preview.Open(runId);
        var blob = AgentCommandException.Require(store.ReadBlob(runId, Assert.Single(state.CatalogExtensionHashes)));
        Assert.False(blob.TryGetProperty("cardDetails", out _));
        var extension = Assert.IsType<AgentRunCardCatalog>(AgentRunCardCatalog.TryRead(blob));
        var entry = Assert.Single(extension.Cards);
        Assert.Equal(Added, entry.Key);
        Assert.Equal("Added Artifact", entry.Value.Name);
        Assert.Equal("Artifact", entry.Value.TypeLine);
        Assert.Equal("{1}", entry.Value.ManaCost);
        Assert.Null(entry.Value.Categories);
    }

    /// <summary>Requires both sealed permissions before making a Scryfall request.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData(AgentProviderData.CardId)]
    [InlineData(AgentProviderData.CardName)]
    public async Task Preview_ScryfallPermissionMissing_RejectsWithoutRequests(AgentProviderData? allowedData)
    {
        using var run = new AgentPreviewResolutionFixture
        {
            ScryfallAllowedData = allowedData is { } data ? [data] : []
        };
        await run.InitAsync();
        var before = run.State;

        var error = await Assert.ThrowsAsync<AgentCommandException>(() => run.PreviewAsync(Added));

        Assert.Equal(AgentErrorCode.UnsupportedProvider, error.Code);
        Assert.Equal(0, run.Requests);
        AssertChargedWithoutExtension(before, run.State);
    }

    /// <summary>Stops nested Scryfall requests at the observation request limit.</summary>
    [Fact]
    public async Task Preview_NestedRequestBudgetExceeded_RejectsAtRequestLimit()
    {
        using var run = new AgentPreviewResolutionFixture { IdentityAttempts = AgentCostTable.MaxNestedRequests + 1 };
        await run.InitAsync();
        var before = run.State;

        var error = await Assert.ThrowsAsync<AgentCommandException>(() => run.PreviewAsync(Added));

        Assert.Equal(AgentErrorCode.RevisionEvidenceMissing, error.Code);
        Assert.Equal(AgentCostTable.MaxNestedRequests, run.Requests);
        AssertChargedWithoutExtension(before, run.State);
    }

    private static void AssertChargedWithoutExtension(AgentRunState before, AgentRunState after)
    {
        Assert.Equal(before.CurrentRevisionId, after.CurrentRevisionId);
        Assert.Equal(before.GetChargedCost().Proposals + 1, after.GetChargedCost().Proposals);
        Assert.Empty(after.CatalogExtensionHashes);
    }

    private sealed class DetailsRun : IDisposable, IAgentRunRootProbe, IAgentCommanderFacts, IAgentCardFacts
    {
        internal string Root { get; } = Directory.CreateTempSubdirectory("deckflow-preview-details-").FullName;

        private static readonly AgentCardFacts[] Cards =
        [
            Facts(CommanderId, "Fixture Commander", "Legendary Creature — Human", "{2}{U}"),
            Facts(Island, "Island", "Basic Land — Island", ""),
            Facts(Added, "Added Artifact", "Artifact", "{1}")
        ];

        internal async Task<AgentRunState> InitAsync()
        {
            var spec = new AgentCommandRunSpec
            {
                SchemaVersion = 1,
                Mode = AgentMode.Tune,
                PoolMode = AgentPoolMode.ApprovedList,
                ApprovedPool = [Card(Island, 99), Card(Added)],
                Commanders = [new AgentCommanderSlot { CardId = CommanderId, Slot = 1 }],
                InitialDeck = [Card(CommanderId, zone: AgentZone.CommandZone), Card(Island, 99)],
                Goals = [new AgentGoal
                {
                    Kind = AgentGoalKind.DeckCount, Unit = AgentGoalUnit.Count, Direction = AgentGoalDirection.Decrease
                }],
                KnowledgeSource = AgentProvider.Local,
                Providers = [new AgentProviderPermission
                {
                    Provider = AgentProvider.Scryfall, AllowedData = [AgentProviderData.CardId, AgentProviderData.CardName]
                }],
                CanonicalCards = new Dictionary<Guid, AgentCommandRunSpec.CardIdentity>
                {
                    [CommanderId] = new() { Name = "Fixture Commander" },
                    [Island] = new() { Name = "Island", Categories = ["Owner category"] }
                }
            };
            var specPath = System.IO.Path.Combine(Root, "spec.json");
            var budgetPath = System.IO.Path.Combine(Root, "budget.json");
            await File.WriteAllTextAsync(specPath, JsonSerializer.Serialize(spec, AgentCommandJson.Output));
            await File.WriteAllTextAsync(budgetPath, """{"observations":10,"proposals":10,"acceptedRevisions":6,"durationMinutes":20}""");
            var request = new AgentCommands.Request();
            await Session(TextReader.Null).InitAsync(specPath, budgetPath, request, CancellationToken.None);
            return Assert.IsType<AgentRunState>(request.State);
        }

        internal AgentCommandSession Session(TextReader input) => new(
            name => name == "MTG_DATA_DIR" ? Root : null, input, TimeProvider.System, this,
            observationFactory: null, unbudgetedCardResolutionServices: () => new ServiceCollection()
                .AddSingleton<IAgentCommanderFacts>(this)
                .AddSingleton<IAgentCardFacts>(this)
                .BuildServiceProvider());

        private static AgentCardFacts Facts(Guid id, string name, string typeLine, string manaCost) => new()
        {
            CardId = id,
            Name = name,
            TypeLine = typeLine,
            ManaCost = manaCost,
            ColorIdentity = id == CommanderId ? ["U"] : [],
            Legalities = new Dictionary<string, string> { ["commander"] = "legal" }
        };

        AgentCommanderFacts? IAgentCommanderFacts.GetFacts(Guid cardId) => cardId == CommanderId
            ? new AgentCommanderFacts { TypeLine = "Legendary Creature — Human", OracleText = "", Keywords = [], FaceTexts = [] }
            : null;

        Task<IReadOnlyList<AgentCardFacts>?> IAgentCardFacts.ResolveAsync(
            IReadOnlyList<Guid> ids, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<AgentCardFacts>?>(Cards.Where(card => ids.Contains(card.CardId)).ToArray());

        Task<AgentCardRulings?> IAgentCardFacts.GetRulingsAsync(Guid canonicalId, CancellationToken cancellationToken) =>
            Task.FromResult<AgentCardRulings?>(null);

        AgentRunRootVolume IAgentRunRootProbe.GetVolume(string fullPath) => AgentRunRootVolume.LocalFixedNtfs;

        /// <inheritdoc />
        public void Dispose() => Directory.Delete(Root, recursive: true);
    }
}
