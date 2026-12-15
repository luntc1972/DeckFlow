using System.Security.Cryptography;
using System.Text.Json;

namespace DeckFlow.CLI.Agent;

internal static class AgentLocalFingerprint
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    internal static async Task<string?> ReadAsync(string dataDir, string database, CancellationToken cancellationToken)
    {
        var path = Path.Combine(dataDir, database);
        var main = await HashFileAsync(path, cancellationToken);
        var wal = await HashFileAsync(path + "-wal", cancellationToken);
        return main is null && wal is null ? null : Hash(new { Main = main, Wal = wal });
    }

    private static async Task<string?> HashFileAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
            return Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellationToken));
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
    }

    internal static string Hash<T>(T value) => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value, JsonOptions))).ToLowerInvariant();
}
