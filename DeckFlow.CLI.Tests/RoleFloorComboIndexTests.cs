using System.IO.Compression;
using System.Text.Json;
using DeckFlow.CLI;
using Xunit;
using static DeckFlow.CLI.Tests.RoleFloorBulkFile;

namespace DeckFlow.CLI.Tests;

public sealed class RoleFloorComboIndexTests : IDisposable
{
    private readonly RoleFloorBulkFile _bulkFile = new();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LoadAsync_LoadsBulkVariantsAndTimestamp(bool gzip)
    {
        var index = await _bulkFile.LoadAsync([Variant("1", [Use("Sol Ring")])], gzip);

        Assert.Equal(1, index.Count);
        Assert.Equal(Timestamp, index.SourceTimestamp);
        Assert.Equal("Infinite damage", Assert.Single(Assert.Single(index.FindIncluded(["Sol Ring"], [])).Results));
    }

    [Fact]
    public async Task LoadAsync_LoadsExampleVariant()
    {
        var index = await _bulkFile.LoadAsync([Variant("1", [Use("Sol Ring")], status: "E")]);

        Assert.Equal(1, index.Count);
        Assert.Single(index.FindIncluded(["Sol Ring"], []));
    }

    [Fact]
    public async Task FindIncluded_RequiresAllPiecesAcrossBoardsAndNormalizesNames()
    {
        var index = await _bulkFile.LoadAsync([Variant("1", [Use("Kinnan, Bonder Prodigy"), Use("Basalt Monolith")])]);

        Assert.Single(index.FindIncluded(["  BASALT MONOLITH  "], ["kinnan, bonder prodigy"]));
        Assert.Empty(index.FindIncluded([], ["Kinnan, Bonder Prodigy"]));
    }

    [Fact]
    public async Task LoadAsync_ExcludesNrAndTemplateVariants()
    {
        var index = await _bulkFile.LoadAsync([
            Variant("1", [Use("Sol Ring")]),
            Variant("2", [Use("Arcane Signet")], status: "NR"),
            Variant("3", [Use("Mind Stone")], requires: [new { template = new { name = "Any artifact" }, quantity = 1 }])
        ]);

        Assert.Equal(1, index.Count);
        var combo = Assert.Single(index.FindIncluded(["Sol Ring", "Arcane Signet", "Mind Stone"], []));
        Assert.Equal("Sol Ring", Assert.Single(combo.CardNames));
    }

    [Fact]
    public async Task FindIncluded_MustBeCommanderRequiresTheSpecifiedCommander()
    {
        var index = await _bulkFile.LoadAsync([Variant("1", [Use("Kinnan, Bonder Prodigy", mustBeCommander: true), Use("Basalt Monolith")])]);

        Assert.Single(index.FindIncluded(["Basalt Monolith"], ["Kinnan, Bonder Prodigy"]));
        Assert.Empty(index.FindIncluded(["Kinnan, Bonder Prodigy", "Basalt Monolith"], ["Other Commander"]));
    }

    [Fact]
    public async Task FindIncluded_ReturnsAtMostTwentyInDescendingPopularityOrder()
    {
        var variants = Enumerable.Range(1, 25)
            .Select(i => Variant(i.ToString(), [Use("Sol Ring"), Use($"Piece {i}")], popularity: i))
            .ToArray();
        var index = await _bulkFile.LoadAsync(variants);
        string[] cards = ["Sol Ring", .. Enumerable.Range(1, 25).Select(i => $"Piece {i}")];

        Assert.Equal(Enumerable.Range(6, 20).Reverse().Select(i => (int?)i),
            index.FindIncluded(cards, []).Select(combo => combo.Popularity));
    }

    [Fact]
    public async Task FindIncluded_TiedPopularityAtCapKeepsFileOrder()
    {
        var variants = Enumerable.Range(1, 21)
            .Select(i => Variant(i.ToString(), [Use("Sol Ring"), Use($"Piece {i}")]))
            .ToArray();
        var index = await _bulkFile.LoadAsync(variants);

        // Each unique piece is its variant's anchor. Reverse their traversal order relative to the file.
        string[] cards = ["Sol Ring", .. Enumerable.Range(1, 21).Reverse().Select(i => $"Piece {i}")];
        var included = index.FindIncluded(cards, []);

        Assert.Equal(Enumerable.Range(1, 20).Select(i => $"Piece {i}"),
            included.Select(combo => combo.CardNames.Single(name => name.StartsWith("Piece ", StringComparison.Ordinal))));
    }

    [Fact]
    public async Task LoadAsync_MissingFileThrows()
        => Assert.NotNull(await Record.ExceptionAsync(() => RoleFloorComboIndex.LoadAsync(_bulkFile.PathFor("missing.json"))));

    [Fact]
    public async Task LoadAsync_InvalidJsonThrows()
    {
        string path = _bulkFile.PathFor("invalid.json");
        await File.WriteAllTextAsync(path, "{invalid");
        Assert.NotNull(await Record.ExceptionAsync(() => RoleFloorComboIndex.LoadAsync(path)));
    }

    [Fact]
    public async Task LoadAsync_NoUsableVariantsThrows()
        => Assert.NotNull(await Record.ExceptionAsync(() => _bulkFile.LoadAsync([Variant("1", [Use("Sol Ring")], status: "NR")])));

    public void Dispose() => _bulkFile.Dispose();
}

internal sealed class RoleFloorBulkFile : IDisposable
{
    internal const string Timestamp = "2026-12-20T12:00:00Z";
    private readonly string _directory = Directory.CreateTempSubdirectory().FullName;

    internal string PathFor(string filename) => Path.Combine(_directory, filename);

    internal static object Use(string name, bool mustBeCommander = false)
        => new { card = new { name }, mustBeCommander, quantity = 1 };

    internal static object Variant(
        string id, object[] uses, string result = "Infinite damage", string status = "OK",
        object[]? requires = null, int popularity = 6)
        => new { id, status, uses, requires = requires ?? [], produces = new[] { new { feature = new { name = result } } }, popularity };

    internal async Task<RoleFloorComboIndex> LoadAsync(object[] variants, bool gzip = false)
    {
        string path = Path.Combine(_directory, gzip ? "variants.json.gz" : "variants.json");
        byte[] json = JsonSerializer.SerializeToUtf8Bytes(new { timestamp = Timestamp, version = "1", variants });
        if (gzip)
        {
            await using var file = File.Create(path);
            await using var compressed = new GZipStream(file, CompressionMode.Compress);
            await compressed.WriteAsync(json);
        }
        else
        {
            await File.WriteAllBytesAsync(path, json);
        }

        return await RoleFloorComboIndex.LoadAsync(path);
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);
}
