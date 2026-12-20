using System.Collections.Generic;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Integration.Scryfall;
using DeckFlow.Core.Loading;
using DeckFlow.Core.Models;
using DeckFlow.Core.Normalization;
using DeckFlow.Core.Parsing;
using DeckFlow.Web.Models;
using DeckFlow.Web.Services;
using RestSharp;
using Xunit;

namespace DeckFlow.Web.Tests;

/// <summary>
/// Covers DFC/alternate name normalization and commander detection in <see cref="DeckConvertService"/>.
/// </summary>
public sealed class DeckConvertServiceTests
{
    /// <summary>
    /// When converting Moxfield→Archidekt, entries with set+collector info have their names
    /// replaced with the canonical Scryfall name (handles DFC back-face names).
    /// </summary>
    [Fact]
    public async Task ConvertAsync_NormalizesAlternateNames_WhenMoxfieldToArchidekt()
    {
        var entries = new List<DeckEntry>
        {
            MakeEntry("Delver of Secrets", "ltr", "1"),
            MakeEntry("Insectile Aberration", "ltr", "2"),  // DFC back-face name
        };

        var scryfallResponse = MakeCollectionResponse(
        [
            MakeScryfallCard("Delver of Secrets // Insectile Aberration", "ltr", "2"),
            MakeScryfallCard("Delver of Secrets", "ltr", "1"),
        ]);

        var service = BuildService(
            moxfieldEntries: entries,
            collectionResponse: scryfallResponse);

        var result = await service.ConvertAsync(new DeckConvertRequest
        {
            SourceFormat = "Moxfield",
            TargetFormat = "Archidekt",
            InputSource = DeckInputSource.PublicUrl,
            DeckUrl = "https://moxfield.com/decks/test"
        });

        Assert.Contains("Delver of Secrets // Insectile Aberration", result.ConvertedText);
        Assert.DoesNotContain("\nInsectile Aberration ", result.ConvertedText);
    }

    /// <summary>
    /// Entries that have no set or collector info are passed through unchanged.
    /// </summary>
    [Fact]
    public async Task ConvertAsync_LeavesEntriesWithoutSetInfo_Unchanged()
    {
        var entries = new List<DeckEntry>
        {
            MakeEntry("Lightning Bolt", null, null),
        };

        var service = BuildService(
            moxfieldEntries: entries,
            collectionResponse: MakeCollectionResponse([]));

        var result = await service.ConvertAsync(new DeckConvertRequest
        {
            SourceFormat = "Moxfield",
            TargetFormat = "Archidekt",
            InputSource = DeckInputSource.PublicUrl,
            DeckUrl = "https://moxfield.com/decks/test"
        });

        Assert.Contains("Lightning Bolt", result.ConvertedText);
    }

    /// <summary>
    /// Normalization is skipped when converting in the non-Moxfield-to-Archidekt direction.
    /// </summary>
    [Fact]
    public async Task ConvertAsync_SkipsNormalization_WhenNotMoxfieldToArchidekt()
    {
        var collectionCallCount = 0;
        var entries = new List<DeckEntry>
        {
            MakeEntry("Some Card", "abc", "1"),
        };

        var service = BuildService(
            archidektEntries: entries,
            collectionResponse: MakeCollectionResponse([]),
            onCollectionCall: () => collectionCallCount++);

        await service.ConvertAsync(new DeckConvertRequest
        {
            SourceFormat = "Archidekt",
            TargetFormat = "Moxfield",
            InputSource = DeckInputSource.PublicUrl,
            DeckUrl = "https://archidekt.com/decks/123/test"
        });

        Assert.Equal(0, collectionCallCount);
    }

    /// <summary>
    /// Preserves sideboard entries when converting Archidekt text to Moxfield text.
    /// </summary>
    [Fact]
    public async Task ConvertAsync_PreservesSideboard_WhenArchidektToMoxfield()
    {
        var service = BuildService(archidektEntries:
        [
            MakeEntry("Sideboard Card", null, null) with { Board = "sideboard" }
        ]);

        var result = await service.ConvertAsync(new DeckConvertRequest
        {
            SourceFormat = "Archidekt",
            TargetFormat = "Moxfield",
            InputSource = DeckInputSource.PublicUrl,
            DeckUrl = "https://archidekt.com/decks/123/test"
        });

        Assert.Contains("// Sideboard", result.ConvertedText);
        Assert.Contains("1 Sideboard Card", result.ConvertedText);
    }

    /// <summary>
    /// Preserves the commander and deck blocks when converting to Moxfield.
    /// </summary>
    [Fact]
    public async Task ConvertAsync_PreservesCommander_WhenArchidektToMoxfield()
    {
        var service = BuildService(archidektEntries:
        [
            MakeEntry("Kinnan, Bonder Prodigy", null, null) with { Board = "commander" },
            MakeEntry("Forest", null, null)
        ]);

        var result = await service.ConvertAsync(new DeckConvertRequest
        {
            SourceFormat = "Archidekt",
            TargetFormat = "Moxfield",
            InputSource = DeckInputSource.PublicUrl,
            DeckUrl = "https://archidekt.com/decks/123/test"
        });

        Assert.Equal("Commander\n1 Kinnan, Bonder Prodigy\n\nDeck\n1 Forest".Replace("\n", Environment.NewLine), result.ConvertedText);
    }

    /// <summary>
    /// When the Scryfall name matches the entry name, the entry is returned unchanged.
    /// </summary>
    [Fact]
    public async Task ConvertAsync_KeepsName_WhenScryfallReturnsMatchingName()
    {
        var entries = new List<DeckEntry>
        {
            MakeEntry("Lightning Bolt", "lea", "161"),
        };

        var scryfallResponse = MakeCollectionResponse(
        [
            MakeScryfallCard("Lightning Bolt", "lea", "161"),
        ]);

        var service = BuildService(
            moxfieldEntries: entries,
            collectionResponse: scryfallResponse);

        var result = await service.ConvertAsync(new DeckConvertRequest
        {
            SourceFormat = "Moxfield",
            TargetFormat = "Archidekt",
            InputSource = DeckInputSource.PublicUrl,
            DeckUrl = "https://moxfield.com/decks/test"
        });

        Assert.Contains("Lightning Bolt", result.ConvertedText);
    }

    /// <summary>
    /// When a Moxfield import has no commander board entry and exactly 99 cards,
    /// CommanderMissing is true in the result.
    /// </summary>
    [Fact]
    public async Task ConvertAsync_ReportsCommanderMissing_WhenNoCommanderAndOnly99Cards()
    {
        var entries = new List<DeckEntry>();
        for (var i = 0; i < 99; i++)
        {
            entries.Add(MakeEntry($"Card {i}", null, null));
        }

        var service = BuildService(moxfieldEntries: entries);

        var result = await service.ConvertAsync(new DeckConvertRequest
        {
            SourceFormat = "Moxfield",
            TargetFormat = "Archidekt",
            InputSource = DeckInputSource.PublicUrl,
            DeckUrl = "https://moxfield.com/decks/test"
        });

        Assert.True(result.CommanderMissing);
    }

    /// <summary>
    /// When CommanderOverride is provided and no commander is in the import,
    /// the override is prepended as the commander and CommanderMissing is false.
    /// </summary>
    [Fact]
    public async Task ConvertAsync_InjectsCommanderOverride_WhenCommanderMissing()
    {
        var entries = new List<DeckEntry>
        {
            MakeEntry("Lightning Bolt", null, null),
        };

        var service = BuildService(moxfieldEntries: entries);

        var result = await service.ConvertAsync(new DeckConvertRequest
        {
            SourceFormat = "Moxfield",
            TargetFormat = "Archidekt",
            InputSource = DeckInputSource.PublicUrl,
            DeckUrl = "https://moxfield.com/decks/test",
            CommanderOverride = "Atraxa, Praetors' Voice"
        });

        Assert.False(result.CommanderMissing);
        Assert.Contains("Atraxa, Praetors' Voice", result.ConvertedText);
        Assert.Contains("Commander", result.ConvertedText);
    }

    /// <summary>
    /// A non-successful Scryfall collection response leaves Moxfield entry names unchanged.
    /// </summary>
    [Fact]
    public async Task ConvertAsync_ReturnsOriginalNames_WhenScryfallReturnsNon2xx()
    {
        var entries = new List<DeckEntry> { MakeEntry("Insectile Aberration", "ltr", "2") };
        var service = BuildService(
            moxfieldEntries: entries,
            collectionResponse: new RestResponse<ScryfallCollectionResponse>(new RestRequest("cards/collection"))
            {
                StatusCode = HttpStatusCode.ServiceUnavailable
            });

        var result = await service.ConvertAsync(CreateMoxfieldToArchidektRequest());

        Assert.Contains("Insectile Aberration", result.ConvertedText);
    }

    /// <summary>
    /// A null Scryfall collection payload leaves Moxfield entry names unchanged.
    /// </summary>
    [Fact]
    public async Task ConvertAsync_ReturnsOriginalNames_WhenScryfallReturnsNullData()
    {
        var entries = new List<DeckEntry> { MakeEntry("Insectile Aberration", "ltr", "2") };
        var service = BuildService(
            moxfieldEntries: entries,
            collectionResponse: new RestResponse<ScryfallCollectionResponse>(new RestRequest("cards/collection"))
            {
                StatusCode = HttpStatusCode.OK
            });

        var result = await service.ConvertAsync(CreateMoxfieldToArchidektRequest());

        Assert.Contains("Insectile Aberration", result.ConvertedText);
    }

    /// <summary>
    /// A full batch of distinct printings plus one entry whose set code is a case variant of an
    /// existing entry's (76 raw entries) collapses to exactly one batch of 75 in the end-to-end
    /// <see cref="DeckConvertService"/> pipeline. NOTE (corrects the plan's premise, verified
    /// empirically): <c>NormalizeNamesAsync</c>'s own (Set, Collector) grouping and the shared
    /// <c>ScryfallCollectionResolver</c>'s HashSet dedup are each independently sufficient to
    /// collapse a case-variant duplicate, since 113-01 rewired <see cref="DeckConvertService"/>
    /// onto the shared resolver, which dedupes every input it receives regardless of whether the
    /// caller pre-deduped. A case-variant duplicate is therefore caught by BOTH layers; disabling
    /// either one alone leaves the other still collapsing it, so this test cannot be made sensitive
    /// to just one layer (confirmed via the RED step: disabling either layer alone still passes,
    /// disabling both together fails with an actual count of 2). Direct single-layer coverage of
    /// the resolver's own dedup lives in <c>ScryfallCollectionResolverTests</c>.
    /// </summary>
    [Fact]
    public async Task ConvertAsync_CaseVariantSetCodeStraddlesBatchBoundary_SendsOneCollectionRequest()
    {
        var collectionCallCount = 0;
        var entries = Enumerable.Range(0, ScryfallLimits.CollectionBatchSize)
            .Select(index => MakeEntry($"Card {index}", "ltr", index.ToString()))
            .ToList();
        entries.Add(MakeEntry("Card 0 Duplicate", "LTR", "0"));

        var service = BuildService(
            moxfieldEntries: entries,
            collectionResponse: MakeCollectionResponse([]),
            onCollectionCall: () => collectionCallCount++);

        await service.ConvertAsync(CreateMoxfieldToArchidektRequest());

        Assert.Equal(1, collectionCallCount);
    }

    /// <summary>
    /// Printings beyond the shared collection batch size produce a second request.
    /// </summary>
    [Fact]
    public async Task ConvertAsync_SendsTwoCollectionRequests_WhenDistinctPrintingsExceedBatchSize()
    {
        var collectionCallCount = 0;
        var entries = Enumerable.Range(0, ScryfallLimits.CollectionBatchSize + 1)
            .Select(index => MakeEntry($"Card {index}", "ltr", index.ToString()))
            .ToList();
        var service = BuildService(
            moxfieldEntries: entries,
            collectionResponse: MakeCollectionResponse([]),
            onCollectionCall: () => collectionCallCount++);

        await service.ConvertAsync(CreateMoxfieldToArchidektRequest());

        Assert.Equal(2, collectionCallCount);
    }

    private static DeckConvertService BuildService(
        List<DeckEntry>? moxfieldEntries = null,
        List<DeckEntry>? archidektEntries = null,
        RestResponse<ScryfallCollectionResponse>? collectionResponse = null,
        System.Action? onCollectionCall = null)
    {
        return TestServiceFactory.CreateDeckConvertService(
            new DeckEntryLoader(
            new FakeMoxfieldDeckImporter(moxfieldEntries ?? []),
            new FakeArchidektDeckImporter(archidektEntries ?? []),
            new MoxfieldParser(),
            new ArchidektParser()),
            executeCollectionAsync: (_, _) =>
            {
                onCollectionCall?.Invoke();
                return Task.FromResult(collectionResponse ?? MakeCollectionResponse([]));
            });
    }

    private static DeckConvertRequest CreateMoxfieldToArchidektRequest() =>
        new()
        {
            SourceFormat = "Moxfield",
            TargetFormat = "Archidekt",
            InputSource = DeckInputSource.PublicUrl,
            DeckUrl = "https://moxfield.com/decks/test"
        };

    private static DeckEntry MakeEntry(string name, string? setCode, string? collectorNumber) =>
        new()
        {
            Name = name,
            NormalizedName = CardNormalizer.Normalize(name),
            Quantity = 1,
            Board = "mainboard",
            SetCode = setCode,
            CollectorNumber = collectorNumber
        };

    private static RestResponse<ScryfallCollectionResponse> MakeCollectionResponse(List<ScryfallCard> cards) =>
        new(new RestRequest("cards/collection"))
        {
            StatusCode = HttpStatusCode.OK,
            Data = new ScryfallCollectionResponse(cards, null)
        };

    private static ScryfallCard MakeScryfallCard(string name, string setCode, string collectorNumber) =>
        new(name, null, string.Empty, null, null, null, null, null, setCode, null, collectorNumber);

    private sealed class FakeMoxfieldDeckImporter(List<DeckEntry> entries) : IMoxfieldDeckImporter
    {
        public Task<List<DeckEntry>> ImportAsync(string urlOrDeckId, CancellationToken cancellationToken = default)
            => Task.FromResult(entries);
    }

    private sealed class FakeArchidektDeckImporter(List<DeckEntry> entries) : IArchidektDeckImporter
    {
        public Task<List<DeckEntry>> ImportAsync(string urlOrDeckId, CancellationToken cancellationToken = default)
            => Task.FromResult(entries);
    }
}
