using System.Net;
using System.Runtime.CompilerServices;
using System.Text.Json;
using DeckFlow.Core.Content;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Integration.Scryfall;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Models;
using DeckFlow.Studio.Services.CreatorStyle;
using DeckFlow.Web.Services;
using DeckFlow.Web.Services.Scryfall;
using Microsoft.Data.Sqlite;
using RestSharp;
using Xunit;

namespace DeckFlow.Studio.Tests.Services.CreatorStyle;

public sealed class MeasuredStyleProfileGoldenTests
{
    private const string GoldenFileName = "MeasuredStyleProfile.option-off.json";

    // Why: The builder sorts by deck ID, and the golden's floating-point sums depend on the original sample order.
    private static readonly IReadOnlyDictionary<string, string> DeckIds = BrambleSeedCorpusFixture.Samples
        .Select((sample, index) => (OriginalId: sample.DeckId, OrderedId: $"{index + 1}-{sample.DeckId}"))
        .ToDictionary(deck => deck.OriginalId, deck => deck.OrderedId, StringComparer.Ordinal);

    [Fact]
    public async Task BuildAsync_MatchesPreT3OptionOffGolden()
    {
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        var directory = Directory.CreateTempSubdirectory("deckflow-style-golden-");
        string creatorDb = Path.Combine(directory.FullName, "creator-style.sqlite");
        string knowledgeDb = Path.Combine(directory.FullName, "category-knowledge.sqlite");
        try
        {
            var sourceStore = new CreatorProfileSourceStore(creatorDb);
            await sourceStore.UpsertAsync(new CreatorProfileSource
            {
                Slug = BrambleSeedCorpusFixture.CreatorSlug,
                Platform = BrambleSeedCorpusFixture.Platform,
                ProfileUsername = BrambleSeedCorpusFixture.Username,
                FolderWeights = BrambleSeedCorpusFixture.FolderWeights,
                UpdatedUtc = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero)
            });
            var knowledge = new CategoryKnowledgeRepository(knowledgeDb);
            await knowledge.AddDeckIdsAsync(["baseline-ramp", "baseline-removal"]);
            await knowledge.MarkDeckProcessedAsync("baseline-ramp", "Commander One");
            await knowledge.MarkDeckProcessedAsync("baseline-removal", "Commander Two");
            await knowledge.PersistObservedCategoriesAsync("archidekt_live:baseline-ramp", "Cultivate", ["ramp"]);
            await knowledge.PersistObservedCategoriesAsync("archidekt_live:baseline-removal", "Swords to Plowshares", ["removal"]);

            var fixture = new FixtureServices();
            var cache = new CreatorDeckCacheStore(creatorDb);
            var crawler = new CreatorProfileDeckCrawler(fixture, fixture, fixture, fixture,
                new MoxfieldRequestPacer(TimeSpan.Zero), sourceStore, cache, cache,
                nowUtc: () => now);

            // Why: The golden uses all six abbreviated decks at their original quantities.
            await crawler.CrawlAsync(BrambleSeedCorpusFixture.CreatorSlug);
            foreach (var sample in BrambleSeedCorpusFixture.Samples)
            {
                Assert.True(await cache.SetIncludedOverrideAsync(BrambleSeedCorpusFixture.CreatorSlug, DeckIds[sample.DeckId], true));
            }

            var builder = new MeasuredStyleProfileBuilder(crawler, new CreatorDeckCategoryResolver(knowledge, fixture),
                knowledge, fixture, fixture, new CreatorStyleProfileStore(creatorDb), sourceStore, cache, cache,
                logger: null, nowUtc: () => now);
            var profile = await builder.BuildAsync(BrambleSeedCorpusFixture.CreatorSlug, BrambleSeedCorpusFixture.Platform);
            Assert.Contains(profile.MeasuredMetrics, metric => metric.Metric == "category_ratio:ramp");
            Assert.DoesNotContain(profile.MeasuredMetrics, metric => metric.Metric == "category_ratio:anarchy");
            byte[] actual = JsonSerializer.SerializeToUtf8Bytes(profile);

            if (Environment.GetEnvironmentVariable("DECKFLOW_WRITE_GOLDEN") == "1")
            {
                string sourceGoldenPath = GetSourceGoldenPath();
                Directory.CreateDirectory(Path.GetDirectoryName(sourceGoldenPath)!);
                await File.WriteAllBytesAsync(sourceGoldenPath, actual);
                return;
            }

            string goldenPath = Path.Combine(AppContext.BaseDirectory, "Services", "CreatorStyle", "Golden", GoldenFileName);
            byte[] expected = await File.ReadAllBytesAsync(goldenPath);
            Assert.True(expected.Length > 0, "Capture the golden on revision 088653d5 with DECKFLOW_WRITE_GOLDEN=1.");
            Assert.Equal(expected, actual);
        }
        finally
        {
            ClearPool(creatorDb);
            ClearPool(knowledgeDb);
            directory.Delete(recursive: true);
        }
    }

    private static string GetSourceGoldenPath([CallerFilePath] string sourceFile = "")
        => Path.Combine(Path.GetDirectoryName(sourceFile)!, "Golden", GoldenFileName);

    private static void ClearPool(string databasePath)
    {
        using var connection = new SqliteConnection($"Data Source={databasePath}");
        SqliteConnection.ClearPool(connection);
    }

    private sealed class FixtureServices : IArchidektOwnerClient, IArchidektDeckImporter, IMoxfieldOwnerClient,
        IMoxfieldDeckImporter, IScryfallTaggerLookupService, ICommanderSpellbookService, IScryfallCardResolver
    {
        private readonly Dictionary<string, ScryfallCard> _cards = BrambleSeedCorpusFixture.Samples
            .SelectMany(sample => sample.Entries)
            .Select(entry => entry.Name)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToDictionary(name => name, CreateCard, StringComparer.OrdinalIgnoreCase);

        public Task<string?> ResolveUsernameAsync(string usernameOrUrl, CancellationToken cancellationToken = default)
            => Task.FromResult<string?>(BrambleSeedCorpusFixture.Username);

        public Task<ArchidektDeckListResult> ListDeckSummariesAsync(string ownerUsername, CancellationToken cancellationToken = default)
            => Task.FromResult(new ArchidektDeckListResult
            {
                Decks = BrambleSeedCorpusFixture.DeckSummaries
                    .Select(summary => summary with { Id = DeckIds[summary.Id] })
                    .ToArray(),
                HasUpstreamFailure = false
            });

        public Task<List<DeckEntry>> ImportAsync(string urlOrDeckId, CancellationToken cancellationToken = default)
        {
            var sample = BrambleSeedCorpusFixture.Samples.Single(sample => DeckIds[sample.DeckId] == urlOrDeckId);
            return Task.FromResult(sample.Entries.Select(entry => entry with { CategoryLabels = ["anarchy"] }).ToList());
        }

        Task<MoxfieldDeckListResult> IMoxfieldOwnerClient.ListDeckSummariesAsync(string username, CancellationToken cancellationToken)
            => throw new InvalidOperationException("The golden fixture uses Archidekt.");

        Task<List<DeckEntry>> IMoxfieldDeckImporter.ImportAsync(string urlOrDeckId, CancellationToken cancellationToken)
            => throw new InvalidOperationException("The golden fixture uses Archidekt.");

        public Task<IReadOnlyList<string>> LookupOracleTagsAsync(string cardName, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<string>>(cardName == "Rhystic Study" ? ["draw"] : []);

        public Task<CommanderSpellbookResult?> FindCombosAsync(IReadOnlyList<DeckEntry> entries, CancellationToken cancellationToken)
            => Task.FromResult<CommanderSpellbookResult?>(null);

        public Task<RestResponse<ScryfallCollectionResponse>> ExecuteCollectionAsync(RestRequest request, CancellationToken cancellationToken, Action? onRequestAdmitted)
            => Task.FromResult(new RestResponse<ScryfallCollectionResponse>(request)
            {
                StatusCode = HttpStatusCode.OK,
                Data = new ScryfallCollectionResponse([.. _cards.Values], null)
            });

        public Task<ScryfallCard?> SearchFallbackCardAsync(string cardName, CancellationToken cancellationToken)
            => Task.FromResult(_cards.GetValueOrDefault(cardName));

        public Task<ScryfallCard?> SearchPrintingFallbackCardAsync(string cardName, CancellationToken cancellationToken)
            => SearchFallbackCardAsync(cardName, cancellationToken);

        public Task<ScryfallCard?> ResolveSingleAsync(string cardName, CancellationToken cancellationToken)
            => SearchFallbackCardAsync(cardName, cancellationToken);

        private static ScryfallCard CreateCard(string name)
        {
            bool isLand = name is "Command Tower" or "Plains" or "Swamp" or "Island" or "Forest" or "Mountain";
            return new ScryfallCard(
                Name: name,
                ManaCost: isLand ? null : "{2}",
                TypeLine: isLand ? "Land" : "Artifact",
                OracleText: isLand ? "{T}: Add {W}." : null,
                Power: null,
                Toughness: null,
                Keywords: null,
                ColorIdentity: null,
                SetCode: null,
                SetName: null,
                CollectorNumber: null,
                Cmc: isLand ? 0 : 2,
                ProducedMana: isLand ? ["W"] : null);
        }
    }
}
