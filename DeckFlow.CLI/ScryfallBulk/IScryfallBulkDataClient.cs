namespace DeckFlow.CLI.ScryfallBulk;

/// <summary>Reads the Scryfall bulk index and downloads compressed JSONL files.</summary>
public interface IScryfallBulkDataClient
{
    /// <summary>Finds the requested type, or throws if the index does not contain it.</summary>
    Task<ScryfallBulkEntry> GetEntryAsync(string type, CancellationToken cancellationToken = default);

    /// <summary>Downloads the compressed file and replaces the target only on success.</summary>
    Task DownloadAsync(ScryfallBulkEntry entry, string targetPath, CancellationToken cancellationToken = default);
}
