using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using DeckFlow.CLI.Agent;
using DeckFlow.Core.Agent;
using DeckFlow.Core.CutLab;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Reporting;
using DeckFlow.Web.Configuration;
using DeckFlow.Web.Services;
using DeckFlow.Web.Services.CutLab;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace DeckFlow.Core.Tests.Agent.Fixtures;

internal sealed class AgentRoleCountProducerFixture : IDisposable
{
    private readonly string _dataDir = Directory.CreateTempSubdirectory("deckflow-role-count-").FullName;
    private readonly CategoryReader _categories;

    internal AgentRoleCountProducerFixture()
    {
        _categories = new CategoryReader(CategoryInputs, () => OnCategoryRead?.Invoke());
        File.WriteAllText(Path.Combine(_dataDir, "category-knowledge.db"), "category snapshot");
        File.WriteAllText(Path.Combine(_dataDir, "feedback.db"), "feedback snapshot");
    }

    internal ConcurrentQueue<Uri> Requests { get; init; } = new();
    internal ConcurrentQueue<IReadOnlyCollection<string>> CategoryInputs { get; init; } = new();
    internal Action? OnCategoryRead { get; set; }
    internal string? UnresolvedName { get; set; }
    internal Guid? UnresolvedId { get; init; }
    internal ConcurrentQueue<IReadOnlyList<string>> NameBatches { get; init; } = new();
    internal string SpellOracleText { get; init; } = "Draw two cards.";
    internal bool SpellHasTransformLandBack { get; init; }

    internal ConcurrentQueue<IReadOnlyList<Guid>> IdBatches { get; init; } = new();
    internal string DataDir => _dataDir;

    internal AgentRoleCountGoalProducer Create(
        AgentRunStore store, IReadOnlyDictionary<Guid, string> names, CutLabCategoryLookupMode? categoryLookupMode = null,
        IOracleTagRoleIndexProvider? oracleTagRoles = null, bool removeBundledOracleTagRoleIndexProvider = false,
        AgentRunDeckRulings? deckRulings = null) =>
        new(store, _dataDir, names, new FixedClock(),
            () => CreateTransport(names),
            services =>
            {
                services.AddSingleton<ICategoryKnowledgeReader>(_categories);
                // Why: The tool host registers a bundled provider before the fixture configures services.
                if (removeBundledOracleTagRoleIndexProvider)
                {
                    services.RemoveAll<IOracleTagRoleIndexProvider>();
                }

                if (oracleTagRoles is not null)
                {
                    services.AddSingleton(oracleTagRoles);
                }
                // Why: Fingerprint tests need an explicit mode while the other producer tests use the default configuration.
                if (categoryLookupMode is { } mode)
                {
                    services.AddSingleton(Options.Create(new CutLabCategoryOptions { Mode = mode }));
                }
            }, deckRulings: deckRulings);

    internal HttpMessageHandler CreateTransport(IReadOnlyDictionary<Guid, string> names) => new ScryfallTransport(this, names);

    internal void ChangeSnapshot(string filename) => File.AppendAllText(Path.Combine(_dataDir, filename), "changed");

    /// <inheritdoc />
    public void Dispose() => Directory.Delete(_dataDir, recursive: true);

    private sealed class FixedClock : TimeProvider
    {
        /// <inheritdoc />
        public override DateTimeOffset GetUtcNow() => AgentWorkflowFixture.Now;
    }

    private sealed class ScryfallTransport(
        AgentRoleCountProducerFixture fixture, IReadOnlyDictionary<Guid, string> names) : HttpMessageHandler
    {
        private readonly IReadOnlyDictionary<string, Guid> _ids =
            names.ToDictionary(pair => pair.Value, pair => pair.Key, StringComparer.OrdinalIgnoreCase);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            fixture.Requests.Enqueue(uri);
            if (uri.Host != "api.scryfall.com" || uri.AbsolutePath != "/cards/collection")
            {
                return Json(HttpStatusCode.NotFound, new { @object = "error", status = 404, code = "not_found" });
            }

            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            var identifiers = body.RootElement.GetProperty("identifiers");
            if (identifiers[0].TryGetProperty("id", out _))
            {
                var ids = identifiers.EnumerateArray().Select(identifier => identifier.GetProperty("id").GetGuid()).ToArray();
                fixture.IdBatches.Enqueue(ids);
                return Json(HttpStatusCode.OK, new
                {
                    @object = "list",
                    data = ids.Where(id => id != fixture.UnresolvedId).Select(id => CardData(names[id])).ToArray(),
                    not_found = ids.Where(id => id == fixture.UnresolvedId).Select(id => new { id }).ToArray()
                });
            }

            var requested = identifiers.EnumerateArray().Select(identifier => identifier.GetProperty("name").GetString()!).ToArray();
            fixture.NameBatches.Enqueue(requested);
            var data = requested.Where(name => !string.Equals(name, fixture.UnresolvedName, StringComparison.OrdinalIgnoreCase))
                .Select(CardData).ToArray();
            var missing = requested.Where(name => string.Equals(name, fixture.UnresolvedName, StringComparison.OrdinalIgnoreCase))
                .Select(name => new { name }).ToArray();
            return Json(HttpStatusCode.OK, new { @object = "list", data, not_found = missing });
        }

        private object CardData(string name)
        {
            var id = _ids[name];
            var land = id == AgentWorkflowFixture.Island;
            var commander = id == AgentWorkflowFixture.Commander;
            var data = new
            {
                @object = "card",
                id,
                oracle_id = id,
                name = names[id],
                mana_cost = land ? "" : "{2}{U}",
                cmc = land ? 0 : 3,
                type_line = land ? "Basic Land — Island" : commander ? "Legendary Creature — Human Wizard" : "Sorcery",
                oracle_text = land ? "{T}: Add {U}." : commander ? "" : fixture.SpellOracleText,
                color_identity = new[] { "U" },
                produced_mana = land ? new[] { "U" } : Array.Empty<string>(),
                keywords = Array.Empty<string>(),
                layout = "normal",
                legalities = new { commander = "legal" }
            };

            if (land || commander || !fixture.SpellHasTransformLandBack)
            {
                return data;
            }

            var transform = JsonSerializer.SerializeToNode(data)!.AsObject();
            transform["layout"] = "transform";
            transform["type_line"] = "Legendary Enchantment // Legendary Land";
            transform["card_faces"] = JsonSerializer.SerializeToNode(new[]
            {
                new { name = names[id], type_line = "Legendary Enchantment", mana_cost = "{2}{U}", oracle_text = fixture.SpellOracleText },
                new { name = "Fixture Land Back", type_line = "Legendary Land", mana_cost = "", oracle_text = "" }
            });
            return transform;
        }

        private static HttpResponseMessage Json(HttpStatusCode status, object value) => new(status)
        {
            Content = new StringContent(JsonSerializer.Serialize(value), System.Text.Encoding.UTF8, "application/json")
        };
    }

    private sealed class CategoryReader(
        ConcurrentQueue<IReadOnlyCollection<string>> inputs, Action onRead) : ICategoryKnowledgeReader
    {
        /// <inheritdoc />
        public Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> GetCategoriesForNamesAsync(
            IReadOnlyCollection<string> cardNames, CategoryLookupOptions options, CancellationToken cancellationToken = default) =>
            GetCategoriesForNamesAsync(cardNames, cancellationToken);

        /// <inheritdoc />
        public Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> GetCategoriesForNamesAsync(
            IReadOnlyCollection<string> cardNames, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            inputs.Enqueue(cardNames.ToArray());
            onRead();
            return Task.FromResult<IReadOnlyDictionary<string, IReadOnlyList<string>>>(
                new Dictionary<string, IReadOnlyList<string>>());
        }

        /// <inheritdoc />
        public Task<IReadOnlyDictionary<string, IReadOnlyList<BoardCategoryRole>>> GetBoardRolesForNamesAsync(
            IReadOnlyCollection<string> cardNames, string board, CategoryLookupOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            inputs.Enqueue(cardNames.ToArray());
            onRead();
            return Task.FromResult<IReadOnlyDictionary<string, IReadOnlyList<BoardCategoryRole>>>(
                new Dictionary<string, IReadOnlyList<BoardCategoryRole>>());
        }

        /// <inheritdoc />
        public Task<IReadOnlyList<CategoryKnowledgeRow>> GetCategoryRowsAsync(
            string cardName, string? boardFilter = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc />
        public Task<IReadOnlyList<CategoryKnowledgeRow>> GetCategoryRowsForCommanderAsync(
            string commanderName, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc />
        public Task<IReadOnlyList<CategoryKnowledgeRow>> GetCategoryRowsForCommanderAsync(
            string commanderName, int maxRows, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc />
        public Task<IReadOnlyDictionary<string, int>> GetCategoryDeckCountsForCommanderAsync(
            string commanderName, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc />
        public Task<int> GetProcessedDeckCountAsync(CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc />
        public Task<int> GetCommanderDeckCountAsync(string commanderName, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc />
        public Task<IReadOnlyList<string>> GetCategoriesAsync(string cardName, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc />
        public Task<IReadOnlyDictionary<string, int>> GetCategoryDeckCountsAsync(
            string cardName, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc />
        public Task<CardDeckTotals> GetCardDeckTotalsAsync(
            string cardName, string? boardFilter = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
