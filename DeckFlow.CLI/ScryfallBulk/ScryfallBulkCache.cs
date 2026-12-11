namespace DeckFlow.CLI.ScryfallBulk;

/// <summary>Maintains a local cache of compressed Scryfall bulk files.</summary>
public static class ScryfallBulkCache
{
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
