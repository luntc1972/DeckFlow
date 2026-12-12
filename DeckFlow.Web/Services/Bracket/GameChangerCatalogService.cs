using System.Security.Cryptography;
using System.Text.Json;
using DeckFlow.Core.Bracket;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Caching.Memory;

namespace DeckFlow.Web.Services.Bracket;

/// <summary>
/// Loads <c>bracket-data.json</c> on demand and caches its catalog and digest together
/// in <see cref="IMemoryCache"/>. A missing or unparseable file throws before a snapshot is cached.
/// </summary>
public sealed class GameChangerCatalogService : IGameChangerCatalogService, IGameChangerCatalogDigestSource
{
    private const string CacheKey = "bracket:game-changer-catalog";

    private static readonly JsonSerializerOptions JsonOptions =
        new(JsonSerializerDefaults.Web);

    private readonly string _dataFilePath;
    private readonly IMemoryCache _cache;

    /// <summary>
    /// DI constructor — locates <c>bracket-data.json</c> inside the web app's
    /// <c>Data/</c> directory via <c>IWebHostEnvironment.ContentRootPath</c>.
    /// </summary>
    /// <param name="env">Web host environment (<c>ContentRootPath</c> must be set).</param>
    /// <param name="cache">Application-level memory cache.</param>
    public GameChangerCatalogService(IWebHostEnvironment env, IMemoryCache cache)
        : this(DataFilePathFor(env.ContentRootPath), cache)
    {
    }

    internal static string DataFilePathFor(string contentRootPath) =>
        Path.Combine(contentRootPath, "Data", "bracket-data.json");

    /// <summary>
    /// Test-seam constructor — accepts an explicit data file path so tests can point
    /// at the repo's <c>bracket-data.json</c> without standing up a full web host.
    /// </summary>
    /// <param name="dataFilePath">Absolute path to the bracket-data JSON file.</param>
    /// <param name="cache">Memory cache instance (use <c>new MemoryCache(…)</c> in tests).</param>
    internal GameChangerCatalogService(string dataFilePath, IMemoryCache cache)
    {
        ArgumentNullException.ThrowIfNull(dataFilePath);
        ArgumentNullException.ThrowIfNull(cache);
        _dataFilePath = dataFilePath;
        _cache = cache;
    }

    /// <inheritdoc/>
    public GameChangerCatalog GetCatalog() => GetCatalogSnapshot().Catalog;

    /// <inheritdoc/>
    public GameChangerCatalogSnapshot GetCatalogSnapshot()
    {
        if (_cache.TryGetValue<GameChangerCatalogSnapshot>(CacheKey, out var cached) && cached is not null)
            return cached;

        var bytes = File.ReadAllBytes(_dataFilePath);
        using var reader = new StreamReader(new MemoryStream(bytes, writable: false));
        var catalog = JsonSerializer.Deserialize<GameChangerCatalog>(reader.ReadToEnd(), JsonOptions)
            ?? throw new InvalidOperationException("bracket-data.json could not be loaded");
        var snapshot = new GameChangerCatalogSnapshot(
            catalog, catalog.EffectiveDate, Convert.ToHexStringLower(SHA256.HashData(bytes)));

        _cache.Set(CacheKey, snapshot, TimeSpan.FromHours(24));
        return snapshot;
    }
}
