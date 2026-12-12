using System.IO.Compression;
using System.Text;
using DeckFlow.CLI.ScryfallBulk;
using Xunit;

namespace DeckFlow.Core.Tests.ScryfallBulk;

/// <summary>Supplies bulk metadata and deterministic downloaded content without network access.</summary>
internal sealed class FakeBulkClient(ScryfallBulkEntry entry, string? fixtureName = null) : IScryfallBulkDataClient
{
    /// <summary>Gets whether bulk metadata was requested.</summary>
    public bool Called { get; private set; }

    public bool FailOnAnyCall { get; init; }

    /// <summary>Gets the number of attempted downloads.</summary>
    public int Downloads { get; private set; }

    /// <summary>Gets or sets custom content replacing the JSONL fixture.</summary>
    public string? BulkContent { get; init; }

    /// <summary>Gets or sets additional JSONL content appended to the fixture.</summary>
    public string? ExtraLine { get; set; }

    /// <summary>Gets or sets an error to throw when downloading.</summary>
    public Exception? DownloadError { get; set; }

    /// <summary>Creates a client for the named oracle bulk fixture.</summary>
    public static FakeBulkClient ForOracleFixture(string type, string? bulkContent = null, Exception? downloadError = null) =>
        new(new ScryfallBulkEntry(type, "2026-12-09T00:00:00Z", "unused", null), type.Replace('_', '-') + "-sample.jsonl")
        {
            BulkContent = bulkContent,
            DownloadError = downloadError,
        };

    /// <summary>Additional clients serving other bulk types.</summary>
    public IReadOnlyDictionary<string, FakeBulkClient> AdditionalTypes { get; init; } =
        new Dictionary<string, FakeBulkClient>();

    /// <inheritdoc />
    public Task<ScryfallBulkEntry> GetEntryAsync(string type, CancellationToken cancellationToken = default)
    {
        Assert.False(FailOnAnyCall, "Unexpected metadata request.");
        Called = true;
        if (AdditionalTypes.TryGetValue(type, out var additional))
            return additional.GetEntryAsync(type, cancellationToken);

        Assert.Equal(entry.Type, type);
        return Task.FromResult(entry);
    }

    /// <inheritdoc />
    public async Task DownloadAsync(ScryfallBulkEntry entry, string targetPath, CancellationToken cancellationToken = default)
    {
        Assert.False(FailOnAnyCall, "Unexpected download request.");
        if (AdditionalTypes.TryGetValue(entry.Type, out var additional))
        {
            await additional.DownloadAsync(entry, targetPath, cancellationToken);
            return;
        }

        Downloads++;
        if (DownloadError != null)
            throw DownloadError;

        if (fixtureName is null)
        {
            File.WriteAllText(targetPath, "downloaded");
            return;
        }

        await using var fixture = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Fixtures", "OracleTags", fixtureName));
        await using var target = File.Create(targetPath);
        await using var gzip = new GZipStream(target, CompressionMode.Compress);
        if (BulkContent != null)
            await gzip.WriteAsync(Encoding.UTF8.GetBytes(BulkContent), cancellationToken);
        else
            await fixture.CopyToAsync(gzip, cancellationToken);
        if (ExtraLine is not null)
            await gzip.WriteAsync(Encoding.UTF8.GetBytes("\n" + ExtraLine + "\n"), cancellationToken);
    }
}
