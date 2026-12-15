namespace DeckFlow.CLI.ScryfallBulk;

/// <summary>Maintains a local cache of compressed Scryfall bulk files.</summary>
public static class ScryfallBulkCache
{
    internal static async Task<(string Path, string UpdatedAt)> GetAsync(
        IScryfallBulkDataClient client, string type, string cacheDir, bool refresh, bool offline, CancellationToken ct)
    {
        if (offline)
        {
            return await ReadCachedAsync(type, cacheDir, ct);
        }

        var (path, entry) = await EnsureAsync(client, type, cacheDir, refresh, ct);
        return (path, entry.UpdatedAt);
    }

    internal static async Task<(string Path, string UpdatedAt)> ReadCachedAsync(
        string type, string cacheDir, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var path = Path.Combine(cacheDir, type + ".jsonl.gz");
        var sidecar = Path.Combine(cacheDir, type + ".updated_at");
        if (!File.Exists(path) || !File.Exists(sidecar))
        {
            throw new FileNotFoundException($"Offline cache requires both {path} and {sidecar}.");
        }

        var updatedAt = await File.ReadAllTextAsync(sidecar, ct);
        if (string.IsNullOrWhiteSpace(updatedAt))
        {
            throw new FormatException($"Offline cache timestamp is empty: {sidecar}.");
        }

        return (path, updatedAt);
    }

    /// <summary>Returns the current cached file and its index entry, downloading when stale or forced.</summary>
    public static async Task<(string Path, ScryfallBulkEntry Entry)> EnsureAsync(
        IScryfallBulkDataClient client, string type, string cacheDir, bool refresh, CancellationToken ct = default)
    {
        var entry = await client.GetEntryAsync(type, ct);
        Directory.CreateDirectory(cacheDir);
        var path = System.IO.Path.Combine(cacheDir, type + ".jsonl.gz");
        var sidecar = System.IO.Path.Combine(cacheDir, type + ".updated_at");

        if (!refresh && File.Exists(path) && File.Exists(sidecar) &&
            await File.ReadAllTextAsync(sidecar, ct) == entry.UpdatedAt)
        {
            return (path, entry);
        }

        await client.DownloadAsync(entry, path, ct);
        await File.WriteAllTextAsync(sidecar, entry.UpdatedAt, ct);
        return (path, entry);
    }
}
