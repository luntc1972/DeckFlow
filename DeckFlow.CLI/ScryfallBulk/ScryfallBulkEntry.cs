namespace DeckFlow.CLI.ScryfallBulk;

/// <summary>Metadata for a gzip-compressed Scryfall bulk JSONL file.</summary>
/// <param name="Type">The bulk data type.</param>
/// <param name="UpdatedAt">The upstream update timestamp, preserved verbatim.</param>
/// <param name="JsonlDownloadUri">The absolute URI of the compressed file.</param>
/// <param name="CompressedSize">The compressed size in bytes, if supplied.</param>
public sealed record ScryfallBulkEntry(string Type, string UpdatedAt, string JsonlDownloadUri, long? CompressedSize);
