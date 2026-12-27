using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using DeckFlow.Core.Diffing;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Loading;
using DeckFlow.Core.Models;
using DeckFlow.Core.Normalization;
using DeckFlow.Core.Parsing;
using DeckFlow.Web.Models;
using DeckFlow.Web.Services;
using Xunit;

namespace DeckFlow.Web.Tests;

/// <summary>
/// Covers deck-size validation and same-system compare paths in <see cref="DeckSyncService"/>.
/// </summary>
public sealed class DeckSyncServiceTests
{
    /// <summary>
    /// Rejects compares when the Moxfield-side deck does not contain exactly 100 playable cards.
    /// </summary>
    [Fact]
    public async Task CompareDecksAsync_ThrowsWhenMoxfieldDeckIsNot100Cards()
    {
        var service = new DeckSyncService(
            new DeckEntryLoader(
            new FakeMoxfieldDeckImporter(CreateDeckEntries(99)),
            new FakeArchidektDeckImporter(CreateDeckEntries(100)),
            new MoxfieldParser(),
            new ArchidektParser()));

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => service.CompareDecksAsync(
            new DeckDiffRequest
            {
                MoxfieldInputSource = DeckInputSource.PublicUrl,
                MoxfieldUrl = "https://moxfield.com/decks/test",
                ArchidektInputSource = DeckInputSource.PublicUrl,
                ArchidektUrl = "https://archidekt.com/decks/123/test"
            },
            CancellationToken.None));

        Assert.Equal("Moxfield deck must contain exactly 100 cards across commander and mainboard. Found 99.", exception.Message);
    }

    /// <summary>
    /// Allows standard compares when both decks have a legal Commander card count.
    /// </summary>
    [Fact]
    public async Task CompareDecksAsync_AllowsExactly100Cards()
    {
        var service = new DeckSyncService(
            new DeckEntryLoader(
            new FakeMoxfieldDeckImporter(CreateDeckEntries(100)),
            new FakeArchidektDeckImporter(CreateDeckEntries(100)),
            new MoxfieldParser(),
            new ArchidektParser()));

        var result = await service.CompareDecksAsync(
            new DeckDiffRequest
            {
                MoxfieldInputSource = DeckInputSource.PublicUrl,
                MoxfieldUrl = "https://moxfield.com/decks/test",
                ArchidektInputSource = DeckInputSource.PublicUrl,
                ArchidektUrl = "https://archidekt.com/decks/123/test"
            },
            CancellationToken.None);

        Assert.NotNull(result);
    }

    /// <summary>
    /// Excludes sideboard entries from the deck comparison.
    /// </summary>
    [Fact]
    public async Task CompareDecksAsync_ExcludesSideboardEntriesFromDiff()
    {
        var moxfieldEntries = CreateDeckEntries(100);
        moxfieldEntries.Add(new DeckEntry
        {
            Name = "Sideboard Card",
            NormalizedName = CardNormalizer.Normalize("Sideboard Card"),
            Quantity = 1,
            Board = "sideboard"
        });
        var service = new DeckSyncService(
            new DeckEntryLoader(
            new FakeMoxfieldDeckImporter(moxfieldEntries),
            new FakeArchidektDeckImporter(CreateDeckEntries(100)),
            new MoxfieldParser(),
            new ArchidektParser()));

        var result = await service.CompareDecksAsync(
            new DeckDiffRequest
            {
                MoxfieldInputSource = DeckInputSource.PublicUrl,
                MoxfieldUrl = "https://moxfield.com/decks/test",
                ArchidektInputSource = DeckInputSource.PublicUrl,
                ArchidektUrl = "https://archidekt.com/decks/123/test"
            },
            CancellationToken.None);

        Assert.DoesNotContain(result.Diff.ToAdd, entry => entry.Name == "Sideboard Card");
        Assert.DoesNotContain(result.Diff.OnlyInArchidekt, entry => entry.Name == "Sideboard Card");
    }

    /// <summary>
    /// Verifies that two Moxfield decks can be compared directly.
    /// </summary>
    [Fact]
    public async Task CompareDecksAsync_AllowsMoxfieldToMoxfieldComparisons()
    {
        var service = new DeckSyncService(
            new DeckEntryLoader(
            new FakeMoxfieldDeckImporter(url => CreateDeckEntries(url.Contains("source", StringComparison.OrdinalIgnoreCase) ? 100 : 100)),
            new FakeArchidektDeckImporter(url => CreateDeckEntries(99)),
            new MoxfieldParser(),
            new ArchidektParser()));

        var result = await service.CompareDecksAsync(
            new DeckDiffRequest
            {
                Direction = SyncDirection.MoxfieldToMoxfield,
                MoxfieldInputSource = DeckInputSource.PublicUrl,
                MoxfieldUrl = "https://moxfield.com/decks/source",
                ArchidektInputSource = DeckInputSource.PublicUrl,
                ArchidektUrl = "https://moxfield.com/decks/target"
            },
            CancellationToken.None);

        Assert.NotNull(result);
    }

    /// <summary>
    /// Verifies that two Archidekt decks can be compared directly.
    /// </summary>
    [Fact]
    public async Task CompareDecksAsync_AllowsArchidektToArchidektComparisons()
    {
        var service = new DeckSyncService(
            new DeckEntryLoader(
            new FakeMoxfieldDeckImporter(url => CreateDeckEntries(99)),
            new FakeArchidektDeckImporter(url => CreateDeckEntries(url.Contains("source", StringComparison.OrdinalIgnoreCase) ? 100 : 100)),
            new MoxfieldParser(),
            new ArchidektParser()));

        var result = await service.CompareDecksAsync(
            new DeckDiffRequest
            {
                Direction = SyncDirection.ArchidektToArchidekt,
                MoxfieldInputSource = DeckInputSource.PublicUrl,
                MoxfieldUrl = "https://archidekt.com/decks/target",
                ArchidektInputSource = DeckInputSource.PublicUrl,
                ArchidektUrl = "https://archidekt.com/decks/source"
            },
            CancellationToken.None);

        Assert.NotNull(result);
    }

    [Theory]
    [InlineData(SyncDirection.MoxfieldToArchidekt)]
    [InlineData(SyncDirection.ArchidektToMoxfield)]
    [InlineData(SyncDirection.ArchidektToArchidekt)]
    public async Task CompareDecksAsync_ExcludesArchidektMaybeboardFromLoadedDecksAndDiff(SyncDirection direction)
    {
        const string card = "Archidekt Maybe Card";
        var archidektEntries = CreateDeckEntries(100);
        archidektEntries.Add(CreateEntry(card, "maybeboard"));
        var service = CreateSyncService(CreateDeckEntries(100), archidektEntries);

        var result = await service.CompareDecksAsync(CreateSyncRequest(direction), CancellationToken.None);

        Assert.DoesNotContain(result.LoadedDecks.MoxfieldEntries, entry => entry.Name == card);
        Assert.DoesNotContain(result.LoadedDecks.ArchidektEntries, entry => entry.Name == card);
        Assert.DoesNotContain(result.Diff.ToAdd, entry => entry.Name == card);
        Assert.DoesNotContain(result.Diff.CountMismatch, entry => entry.Name == card);
        Assert.DoesNotContain(result.Diff.OnlyInArchidekt, entry => entry.Name == card);
        Assert.DoesNotContain(result.Diff.PrintingConflicts, conflict => conflict.CardName == card);
    }

    [Fact]
    public async Task BuildFullImport_ExcludesArchidektSourceMaybeboard()
    {
        const string card = "Archidekt Maybe Card";
        var archidektEntries = CreateDeckEntries(100);
        archidektEntries.Add(CreateEntry(card, "maybeboard"));
        var service = CreateSyncService(CreateDeckEntries(100), archidektEntries);
        var request = CreateSyncRequest(SyncDirection.ArchidektToMoxfield);

        var result = await service.CompareDecksAsync(request, CancellationToken.None);
        var outputs = DeckSyncOutputBuilder.Build(request, result);

        Assert.DoesNotContain(card, outputs.FullImportText, StringComparison.Ordinal);
        Assert.DoesNotContain("Maybeboard Card", outputs.FullImportText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BuildFullImport_KeepsSourceMainboardCardWhenTargetHasItOnlyInMaybeboard()
    {
        const string card = "Shared Card";
        var moxfieldEntries = CreateDeckEntries(99);
        moxfieldEntries.Add(CreateEntry(card, "mainboard"));
        var archidektEntries = CreateDeckEntries(100);
        archidektEntries.Add(CreateEntry(card, "maybeboard"));
        var service = CreateSyncService(moxfieldEntries, archidektEntries);
        var request = CreateSyncRequest(SyncDirection.MoxfieldToArchidekt);

        var result = await service.CompareDecksAsync(request, CancellationToken.None);
        var outputs = DeckSyncOutputBuilder.Build(request, result);

        Assert.Matches(@"(?m)^// Mainboard\r?\n(?:[^\r\n]+\r?\n)*1 Shared Card\r?$", outputs.FullImportText);
        Assert.Contains(result.Diff.ToAdd, entry => entry.Name == card && entry.Board == "mainboard");
    }

    private static DeckSyncService CreateSyncService(List<DeckEntry> moxfieldEntries, List<DeckEntry> archidektEntries)
    {
        return new DeckSyncService(new DeckEntryLoader(
            new FakeMoxfieldDeckImporter(moxfieldEntries),
            new FakeArchidektDeckImporter(url => url.Contains("/456/", StringComparison.Ordinal)
                ? archidektEntries
                : CreateDeckEntries(100)),
            new MoxfieldParser(),
            new ArchidektParser()));
    }

    private static DeckDiffRequest CreateSyncRequest(SyncDirection direction) => new()
    {
        Direction = direction,
        MoxfieldInputSource = DeckInputSource.PublicUrl,
        MoxfieldUrl = direction == SyncDirection.ArchidektToArchidekt
            ? "https://archidekt.com/decks/123/left"
            : "https://moxfield.com/decks/left",
        ArchidektInputSource = DeckInputSource.PublicUrl,
        ArchidektUrl = "https://archidekt.com/decks/456/right",
    };

    private static DeckEntry CreateEntry(string name, string board) => new()
    {
        Name = name,
        NormalizedName = CardNormalizer.Normalize(name),
        Quantity = 1,
        Board = board,
    };

    private static List<DeckEntry> CreateDeckEntries(int count)
    {
        return
        [
            new DeckEntry
            {
                Name = "Commander Card",
                NormalizedName = CardNormalizer.Normalize("Commander Card"),
                Quantity = 1,
                Board = "commander"
            },
            new DeckEntry
            {
                Name = "Mainboard Card",
                NormalizedName = CardNormalizer.Normalize("Mainboard Card"),
                Quantity = count - 1,
                Board = "mainboard"
            },
            new DeckEntry
            {
                Name = "Maybeboard Card",
                NormalizedName = CardNormalizer.Normalize("Maybeboard Card"),
                Quantity = 5,
                Board = "maybeboard"
            }
        ];
    }

    private sealed class FakeMoxfieldDeckImporter : IMoxfieldDeckImporter
    {
        private readonly Func<string, List<DeckEntry>> _entriesFactory;

        public FakeMoxfieldDeckImporter(List<DeckEntry> entries)
            : this(_ => entries)
        {
        }

        public FakeMoxfieldDeckImporter(Func<string, List<DeckEntry>> entriesFactory)
        {
            _entriesFactory = entriesFactory;
        }

        public Task<List<DeckEntry>> ImportAsync(string urlOrDeckId, CancellationToken cancellationToken = default)
            => Task.FromResult(_entriesFactory(urlOrDeckId));
    }

    private sealed class FakeArchidektDeckImporter : IArchidektDeckImporter
    {
        private readonly Func<string, List<DeckEntry>> _entriesFactory;

        public FakeArchidektDeckImporter(List<DeckEntry> entries)
            : this(_ => entries)
        {
        }

        public FakeArchidektDeckImporter(Func<string, List<DeckEntry>> entriesFactory)
        {
            _entriesFactory = entriesFactory;
        }

        public Task<List<DeckEntry>> ImportAsync(string urlOrDeckId, CancellationToken cancellationToken = default)
            => Task.FromResult(_entriesFactory(urlOrDeckId));
    }
}
