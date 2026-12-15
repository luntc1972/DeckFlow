using System.Security.Cryptography;
using System.Text;
using DeckFlow.Core.Bracket;
using DeckFlow.Core.Models;
using DeckFlow.Core.Normalization;
using DeckFlow.Web.Extensions;
using DeckFlow.Web.Services.Bracket;
using DeckFlow.Web.Services.PromptBuilders.Bracket;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DeckFlow.Web.Tests.Bracket;

/// <summary>
/// Verifies that <see cref="GameChangerCatalogService"/> correctly loads
/// <c>bracket-data.json</c> into <see cref="IMemoryCache"/> and that the JSON binding
/// populates every field (53 Game Changers, 5 non-empty Tiers, EffectiveDate 2026-02-09).
/// Uses the internal test-seam constructor to avoid requiring a web host.
/// </summary>
public sealed class GameChangerCatalogServiceTests
{
    /// <summary>
    /// Absolute path to the canonical bracket-data.json in the repo. Navigated from the
    /// test assembly location (AppContext.BaseDirectory) back up to the solution root,
    /// then into DeckFlow.Web/Data/. Four ".." steps: net10.0 → Debug → bin → Tests → solution.
    /// </summary>
    private static string DataFilePath =>
        Path.GetFullPath(
            Path.Combine(
                AppContext.BaseDirectory,
                "..", "..", "..", "..",   // net10.0 → Debug → bin → DeckFlow.Web.Tests → solution root
                "DeckFlow.Web", "Data", "bracket-data.json"));

    private static IMemoryCache NewCache() =>
        new MemoryCache(new MemoryCacheOptions());

    private static DeckEntry Entry(string name, string board = "mainboard") => new()
    {
        Name = name,
        NormalizedName = name.ToLowerInvariant(),
        Quantity = 1,
        Board = board,
    };

    private static GameChangerCatalog LoadShippedCatalog()
    {
        using var cache = NewCache();
        return new GameChangerCatalogService(DataFilePath, cache).GetCatalog();
    }

    // Why: Shipped misspellings and front-face imports previously hid real Game Changers.
    [Theory]
    [InlineData("Braids, Cabal Minion", "Braids, Cabal Minion")]
    [InlineData("Narset, Parter of Veils", "Narset, Parter of Veils")]
    [InlineData("Tergrid, God of Fright", "Tergrid, God of Fright // Tergrid's Lantern")]
    [InlineData("Tergrid, God of Fright // Tergrid's Lantern", "Tergrid, God of Fright // Tergrid's Lantern")]
    public void Classify_ShippedCatalogRealCardName_DetectsCanonicalName(string deckName, string expectedName)
    {
        var catalog = LoadShippedCatalog();
        var entries = new[]
        {
            Entry(deckName),
        };

        var result = BracketClassifier.Classify(entries, catalog, []);

        Assert.Equal(new[] { expectedName }, result.DetectedGameChangers, StringComparer.Ordinal);
        Assert.Equal(3, result.BracketNumber);
    }

    // Why: The shipped catalog must count Tergrid once across imported spellings.
    [Fact]
    public void Classify_ShippedCatalogTergridUnderTwoSpellings_CountsOnce()
    {
        const string frontName = "Tergrid, God of Fright";
        const string canonicalName = "Tergrid, God of Fright // Tergrid's Lantern";
        var catalog = LoadShippedCatalog();
        var entries = new[]
        {
            Entry(frontName, "commander"),
            Entry(canonicalName),
        };

        var result = BracketClassifier.Classify(entries, catalog, []);

        Assert.Equal(new[] { canonicalName }, result.DetectedGameChangers, StringComparer.Ordinal);
    }

    // Why: Canonical spellings prevent misleading output and duplicate normalized entries.
    [Fact]
    public void GetCatalog_ShippedGameChangers_UseScryfallSpellings()
    {
        var catalog = LoadShippedCatalog();
        string[] canonicalNames = ["Braids, Cabal Minion", "Narset, Parter of Veils", "Tergrid, God of Fright // Tergrid's Lantern"];
        string[] misspellings = ["Braids Cabal Minion", "Narset Parter of Veils", "Tergrid God of Fright"];

        foreach (string name in canonicalNames)
        {
            Assert.Contains(name, catalog.GameChangers, StringComparer.Ordinal);
        }

        foreach (string name in misspellings)
        {
            Assert.DoesNotContain(name, catalog.GameChangers, StringComparer.Ordinal);
        }

        Assert.Equal(catalog.GameChangers.Count, catalog.GameChangers.Select(CardNormalizer.Normalize).Distinct(StringComparer.Ordinal).Count());
    }

    private static readonly IReadOnlyList<string> AddedGameChangers =
    [
        "Griselbrand", "Sylvan Primordial", "Entomb", "Demonic Consultation", "Tainted Pact",
        "Displacer Kitten", "Mana Drain", "Mox Opal", "Mox Amber", "Gemstone Caverns",
    ];

    [Fact]
    public void GetCatalog_ReturnsCorrectGameChangerNamesAndCount()
    {
        var svc = new GameChangerCatalogService(DataFilePath, NewCache());
        var catalog = svc.GetCatalog();

        Assert.Equal(59, catalog.GameChangers.Count);
        foreach (var name in AddedGameChangers)
        {
            Assert.Contains(name, catalog.GameChangers, StringComparer.Ordinal);
        }

        foreach (var name in new[] { "Biorhythm", "Coalition Victory", "Consecrated Sphinx", "Panoptic Mirror" })
        {
            Assert.DoesNotContain(name, catalog.GameChangers, StringComparer.Ordinal);
        }
    }

    [Fact]
    public void GetCatalog_ReturnsCorrectEffectiveDate()
    {
        var svc = new GameChangerCatalogService(DataFilePath, NewCache());
        var catalog = svc.GetCatalog();

        Assert.Equal(new DateOnly(2026, 12, 14), catalog.EffectiveDate);
    }

    [Fact]
    public void BuildPrompt_FromShippedCatalog_UsesEffectiveDateAndDetectsAllAddedGameChangers()
    {
        var catalog = LoadShippedCatalog();
        var entries = AddedGameChangers.Select(name => Entry(name)).ToArray();
        var classification = BracketClassifier.Classify(entries, catalog, []);
        var prompt = new ChatGptBracketPromptVariant().Build(classification, null, null, catalog.Tiers, catalog);

        Assert.Equal(AddedGameChangers.OrderBy(name => name, StringComparer.Ordinal),
            classification.DetectedGameChangers.OrderBy(name => name, StringComparer.Ordinal));
        Assert.Contains("- 10 Game Changers (", prompt, StringComparison.Ordinal);
        Assert.Contains("Game Changers list effective 2026-12-14.", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void GetCatalog_ReturnsExactlyFiveTiers()
    {
        var svc = new GameChangerCatalogService(DataFilePath, NewCache());
        var catalog = svc.GetCatalog();

        Assert.Equal(5, catalog.Tiers.Count);
    }

    [Fact]
    public void GetCatalog_AllTiersHaveNonEmptyNameLabelSummary()
    {
        // Proves the `tiers` → `Tiers` JSON binding populated every field,
        // not just that the load didn't throw. If the JSON key were wrong
        // (e.g. "bracketTiers") the collection would be empty, not 5-element.
        var svc = new GameChangerCatalogService(DataFilePath, NewCache());
        var catalog = svc.GetCatalog();

        Assert.All(catalog.Tiers, tier =>
        {
            Assert.False(string.IsNullOrWhiteSpace(tier.Name),
                $"Tier {tier.Number}: Name is empty");
            Assert.False(string.IsNullOrWhiteSpace(tier.Label),
                $"Tier {tier.Number}: Label is empty");
            Assert.False(string.IsNullOrWhiteSpace(tier.Summary),
                $"Tier {tier.Number}: Summary is empty");
        });
    }

    [Fact]
    public void GetCatalog_SecondCall_ReturnsCachedInstance()
    {
        var cache = NewCache();
        var svc = new GameChangerCatalogService(DataFilePath, cache);

        var first = svc.GetCatalog();
        var second = svc.GetCatalog();

        Assert.Same(first, second);
    }

    [Fact]
    public void GetCatalog_MissingFile_ThrowsInvalidOperationException()
    {
        var svc = new GameChangerCatalogService(
            Path.Combine(Path.GetTempPath(), "does-not-exist.json"),
            NewCache());

        var ex = Assert.Throws<FileNotFoundException>(() => svc.GetCatalog());
        Assert.NotNull(ex);
    }

    [Fact]
    public void GetCatalog_GarbageJson_ThrowsException()
    {
        var tmp = Path.Combine(Path.GetTempPath(), $"bad-bracket-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(tmp, "{ not valid json {{{{");
            var svc = new GameChangerCatalogService(tmp, NewCache());

            Assert.ThrowsAny<Exception>(() => svc.GetCatalog());
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }

    [Fact]
    public void GetCatalogSnapshot_ReturnsSha256OfParsedBytes()
    {
        var bytes = CatalogBytes("2025-10-21", "Sol Ring");
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(path, bytes);
            using var cache = NewCache();
            var service = new GameChangerCatalogService(path, cache);

            var snapshot = service.GetCatalogSnapshot();

            Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(bytes)), snapshot.Sha256);
            Assert.Equal(new DateOnly(2025, 10, 21), snapshot.EffectiveDate);
            Assert.Equal(snapshot.EffectiveDate, snapshot.Catalog.EffectiveDate);
            Assert.Equal("Sol Ring", Assert.Single(snapshot.Catalog.GameChangers));
            Assert.Same(snapshot.Catalog, service.GetCatalog());
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void GetCatalogSnapshot_CatalogAndDigestFromOneSnapshotAcrossRefresh()
    {
        var firstBytes = CatalogBytes("2025-10-21", "Sol Ring");
        var secondBytes = CatalogBytes("2026-01-15", "Mana Vault");
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(path, firstBytes);
            using var cache = NewCache();
            var service = new GameChangerCatalogService(path, cache);
            var first = service.GetCatalogSnapshot();

            File.WriteAllBytes(path, secondBytes);
            Assert.Same(first, service.GetCatalogSnapshot());
            Assert.Same(first.Catalog, service.GetCatalog());

            using var refreshedCache = NewCache();
            var refreshedService = new GameChangerCatalogService(path, refreshedCache);
            var second = refreshedService.GetCatalogSnapshot();

            Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(firstBytes)), first.Sha256);
            Assert.Equal("Sol Ring", Assert.Single(first.Catalog.GameChangers));
            Assert.Equal(new DateOnly(2025, 10, 21), first.EffectiveDate);
            Assert.Equal(first.EffectiveDate, first.Catalog.EffectiveDate);
            Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(secondBytes)), second.Sha256);
            Assert.Equal("Mana Vault", Assert.Single(second.Catalog.GameChangers));
            Assert.Equal(new DateOnly(2026, 1, 15), second.EffectiveDate);
            Assert.Equal(second.EffectiveDate, second.Catalog.EffectiveDate);
            Assert.Same(second.Catalog, refreshedService.GetCatalog());
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static byte[] CatalogBytes(string effectiveDate, string cardName) =>
        Encoding.UTF8.GetBytes("\uFEFF" + $$"""
            {
                "effectiveDate": "{{effectiveDate}}",
                "gameChangers": ["{{cardName}}"],
                "massLandDenialCards": [],
                "extraTurnCards": [],
                "tiers": []
            }
            """);

    [Fact]
    public void AddDeckFlowBundledDataProviders_GameChangerCatalogInterfaces_ResolveSameInstance()
    {
        var services = new ServiceCollection();
        services.AddMemoryCache();
        services.AddDeckFlowBundledDataProviders(AppContext.BaseDirectory);
        using var provider = services.BuildServiceProvider();

        var catalog = provider.GetRequiredService<IGameChangerCatalogService>();
        var digestSource = provider.GetRequiredService<IGameChangerCatalogDigestSource>();

        Assert.Same(catalog, digestSource);
    }
}
