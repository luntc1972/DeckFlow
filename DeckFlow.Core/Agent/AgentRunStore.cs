using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text.Json;

namespace DeckFlow.Core.Agent;

/// <summary>Persists private agent runs and their immutable, content-addressed JSON blobs.</summary>
/// <remarks>
/// Configure a private data directory outside the public checkout, with filesystem permissions
/// that restrict access to the intended users. Integrity hashes detect corruption, not tampering.
/// </remarks>
public sealed class AgentRunStore
{
    private const string StateFileName = "state.json";
    private const string TempSuffix = ".tmp-";
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly string? _runRoot;
    private readonly IAgentRunRootProbe _rootProbe;
    private readonly TimeProvider _timeProvider;
    private readonly int _retryCount;
    private readonly TimeSpan _retryDelay;

    /// <summary>Creates a store configured for the supplied private data directory.</summary>
    /// <param name="runRoot">The configured data directory containing the agent-runs directory.</param>
    /// <param name="rootProbe">The provider that classifies the configured volume.</param>
    /// <param name="timeProvider">The clock used to timestamp state commits.</param>
    /// <param name="retryCount">The number of retries after the initial lock or replace attempt.</param>
    /// <param name="retryDelay">The time between retries, defaulting to 100 milliseconds.</param>
    public AgentRunStore(
        string? runRoot,
        IAgentRunRootProbe rootProbe,
        TimeProvider timeProvider,
        int retryCount = 10,
        TimeSpan? retryDelay = null)
    {
        ArgumentNullException.ThrowIfNull(rootProbe);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentOutOfRangeException.ThrowIfNegative(retryCount);
        var delay = retryDelay ?? TimeSpan.FromMilliseconds(100);
        ArgumentOutOfRangeException.ThrowIfLessThan(delay, TimeSpan.Zero, nameof(retryDelay));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(delay, TimeSpan.FromMilliseconds(int.MaxValue), nameof(retryDelay));

        _runRoot = runRoot;
        _rootProbe = rootProbe;
        _timeProvider = timeProvider;
        _retryCount = retryCount;
        _retryDelay = delay;
    }

    /// <summary>Opens the last committed state and removes interrupted state writes under the run lock.</summary>
    public AgentRunStoreResult<AgentRunState> Open(string runId) =>
        WithRun(runId, (runDirectory, id) =>
        {
            if (!Directory.Exists(runDirectory))
            {
                return AgentRunStoreResult<AgentRunState>.Failure(AgentErrorCode.StateMissing);
            }

            using var processLock = AcquireLock(runDirectory);
            var state = RecoverAndReadState(runDirectory, id);
            return state is null
                ? AgentRunStoreResult<AgentRunState>.Failure(AgentErrorCode.StateMissing)
                : AgentRunStoreResult<AgentRunState>.Success(state);
        });

    /// <summary>Commits state after persisting any new JSON blobs and attaching their hashes.</summary>
    /// <remarks>A subsequent save must preserve the committed run specification.</remarks>
    public AgentRunStoreResult<AgentRunState> Save(AgentRunState state, IReadOnlyList<JsonElement>? blobs = null) =>
        Update(state.RunId.ToString("D"), _ => AgentRunStoreResult<AgentRunState>.Success(state), blobs, create: true);

    /// <summary>Reads and verifies an immutable JSON blob addressed by its lowercase SHA-256 hash.</summary>
    public AgentRunStoreResult<JsonElement> ReadBlob(string runId, string hash) =>
        WithRun(runId, (runDirectory, _) =>
        {
            if (!IsHash(hash))
            {
                return AgentRunStoreResult<JsonElement>.Failure(AgentErrorCode.PathTraversal);
            }

            var bytes = ReadVerifiedBlob(BlobPath(runDirectory, hash), hash);
            if (bytes is null)
            {
                return AgentRunStoreResult<JsonElement>.Failure(AgentErrorCode.StateMissing);
            }

            using var document = JsonDocument.Parse(bytes);
            return AgentRunStoreResult<JsonElement>.Success(document.RootElement.Clone());
        });

    // Future state transitions can validate and update the same committed version under the process lock.
    internal AgentRunStoreResult<AgentRunState> Update(
        string runId,
        Func<AgentRunState?, AgentRunStoreResult<AgentRunState>> update,
        IReadOnlyList<JsonElement>? blobs,
        bool create) =>
        WithRun(runId, (runDirectory, id) =>
        {
            if (create)
            {
                Directory.CreateDirectory(runDirectory);
            }
            else if (!Directory.Exists(runDirectory))
            {
                return AgentRunStoreResult<AgentRunState>.Failure(AgentErrorCode.StateMissing);
            }

            using var processLock = AcquireLock(runDirectory);
            var previous = RecoverAndReadState(runDirectory, id);
            if (previous is null && !create)
            {
                return AgentRunStoreResult<AgentRunState>.Failure(AgentErrorCode.StateMissing);
            }

            var previousSpec = previous is null ? null : Canonicalize(JsonSerializer.SerializeToElement(previous.RunSpec, JsonOptions));
            var proposed = update(previous);
            if (proposed.Error is not null)
            {
                return proposed;
            }

            var next = proposed.Value;
            if (!IsValidState(next, id)
                || ChangesSeal(next, previousSpec)
                || blobs?.Any(blob => blob.ValueKind == JsonValueKind.Undefined) == true)
            {
                return AgentRunStoreResult<AgentRunState>.Failure(AgentErrorCode.InvalidRunInput);
            }

            return CommitState(runDirectory, next, blobs, previous is not null);
        });

    private static bool ChangesSeal(AgentRunState next, byte[]? previousSpec) =>
        previousSpec is not null
        && !previousSpec.AsSpan().SequenceEqual(Canonicalize(JsonSerializer.SerializeToElement(next.RunSpec, JsonOptions)));

    private AgentRunStoreResult<T> WithRun<T>(string runId, Func<string, Guid, AgentRunStoreResult<T>> action)
    {
        if (!Guid.TryParseExact(runId, "D", out var id)
            || id == Guid.Empty
            || !string.Equals(runId, id.ToString("D"), StringComparison.OrdinalIgnoreCase))
        {
            return AgentRunStoreResult<T>.Failure(AgentErrorCode.PathTraversal);
        }

        var root = NormalizeRunRoot(_runRoot);
        if (root is null || _rootProbe.GetVolume(root) != AgentRunRootVolume.LocalFixedNtfs)
        {
            return AgentRunStoreResult<T>.Failure(AgentErrorCode.RunRootRejected);
        }

        try
        {
            var volumeRoot = Path.GetPathRoot(root)!;
            var checkedRoot = volumeRoot;
            foreach (var component in root[volumeRoot.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
            {
                checkedRoot = ChildPath(checkedRoot, component);
            }

            var runsDirectory = ChildPath(checkedRoot, "agent-runs");
            return action(ChildPath(runsDirectory, id.ToString("D")), id);
        }
        catch (StoreException exception)
        {
            return AgentRunStoreResult<T>.Failure(exception.Error);
        }
        catch (JsonException)
        {
            return AgentRunStoreResult<T>.Failure(AgentErrorCode.StateCorrupt);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return AgentRunStoreResult<T>.Failure(AgentErrorCode.RunStorageFailure);
        }
    }

    private static string? NormalizeRunRoot(string? root)
    {
        if (string.IsNullOrWhiteSpace(root)
            || (root.Length >= 2 && IsSeparator(root[0]) && IsSeparator(root[1]))
            || !Path.IsPathFullyQualified(root)
            || root.Split(['/', '\\']).Contains(".."))
        {
            return null;
        }

        try
        {
            return Path.GetFullPath(root);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    private static bool IsSeparator(char character) => character is '/' or '\\';

    private static string ChildPath(string parent, string name)
    {
        if (name.Length == 0 || name is "." or ".." || name.Any(IsSeparator) || Path.IsPathRooted(name))
        {
            throw new StoreException(AgentErrorCode.PathTraversal);
        }

        var path = Path.GetFullPath(Path.Combine(parent, name));
        if (!string.Equals(Path.GetDirectoryName(path), Path.TrimEndingDirectorySeparator(parent), StringComparison.Ordinal))
        {
            throw new StoreException(AgentErrorCode.PathTraversal);
        }

        if (GetAttributes(path) is { } attributes && (attributes & FileAttributes.ReparsePoint) != 0)
        {
            throw new StoreException(AgentErrorCode.PathTraversal);
        }

        return path;
    }

    private static FileAttributes? GetAttributes(string path)
    {
        try
        {
            return File.GetAttributes(path);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    private FileStream AcquireLock(string runDirectory)
    {
        var path = ChildPath(runDirectory, "run.lock");
        return RetryIo(() => new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None), sharingOnly: false);
    }

    private static AgentRunState? RecoverAndReadState(string runDirectory, Guid runId)
    {
        foreach (var path in Directory.EnumerateFiles(runDirectory, StateFileName + TempSuffix + "*"))
        {
            File.Delete(ChildPath(runDirectory, Path.GetFileName(path)));
        }

        var statePath = ChildPath(runDirectory, StateFileName);
        if (GetAttributes(statePath) is null)
        {
            return null;
        }

        using var document = JsonDocument.Parse(File.ReadAllBytes(statePath));
        var envelope = document.RootElement;
        if (envelope.ValueKind != JsonValueKind.Object
            || !envelope.TryGetProperty("sha256", out var hash)
            || hash.ValueKind != JsonValueKind.String
            || !envelope.TryGetProperty("payload", out var payload)
            || payload.ValueKind != JsonValueKind.Object
            || !string.Equals(hash.GetString(), Hash(Canonicalize(payload)), StringComparison.Ordinal))
        {
            throw new StoreException(AgentErrorCode.StateCorrupt);
        }

        var state = payload.Deserialize<AgentRunState>(JsonOptions);
        if (!IsValidState(state, runId))
        {
            throw new StoreException(AgentErrorCode.StateCorrupt);
        }

        VerifyReferences(runDirectory, state.BlobHashes);
        return state;
    }

    private static bool IsValidState([NotNullWhen(true)] AgentRunState? state, Guid runId) =>
        state is { SchemaVersion: 1, RunSpec: { SchemaVersion: 1 } spec, BlobHashes: { } hashes }
        && state.RunId == runId
        && spec.RunId == runId
        && state.CurrentRevisionId != Guid.Empty
        && state.Runtime?.ValueKind != JsonValueKind.Undefined
        && hashes.All(IsHash);

    private AgentRunStoreResult<AgentRunState> CommitState(
        string runDirectory,
        AgentRunState next,
        IReadOnlyList<JsonElement>? blobs,
        bool replace)
    {
        var hashes = new HashSet<string>(next.BlobHashes, StringComparer.Ordinal);
        if (blobs is not null)
        {
            foreach (var blob in blobs)
            {
                hashes.Add(WriteBlob(runDirectory, blob));
            }
        }

        var committed = next with { BlobHashes = hashes.Order(StringComparer.Ordinal).ToArray(), UpdatedAt = _timeProvider.GetUtcNow() };
        VerifyReferences(runDirectory, committed.BlobHashes);
        var payload = Canonicalize(JsonSerializer.SerializeToElement(committed, JsonOptions));
        using var envelope = new MemoryStream();
        using (var writer = new Utf8JsonWriter(envelope))
        {
            writer.WriteStartObject();
            writer.WriteString("sha256", Hash(payload));
            writer.WritePropertyName("payload");
            writer.WriteRawValue(payload);
            writer.WriteEndObject();
        }

        WriteAtomically(ChildPath(runDirectory, StateFileName), envelope.ToArray(), replace);
        return AgentRunStoreResult<AgentRunState>.Success(committed);
    }

    private string WriteBlob(string runDirectory, JsonElement blob)
    {
        var bytes = Canonicalize(blob);
        var hash = Hash(bytes);
        var path = BlobPath(runDirectory, hash);
        if (ReadVerifiedBlob(path, hash) is null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            WriteAtomically(path, bytes, replace: false);
        }

        return hash;
    }

    private static void VerifyReferences(string runDirectory, IReadOnlyList<string> hashes)
    {
        foreach (var hash in hashes)
        {
            if (ReadVerifiedBlob(BlobPath(runDirectory, hash), hash) is null)
            {
                throw new StoreException(AgentErrorCode.StateCorrupt);
            }
        }
    }

    private static string BlobPath(string runDirectory, string hash) =>
        ChildPath(ChildPath(runDirectory, "blobs"), hash + ".json");

    private static byte[]? ReadVerifiedBlob(string path, string hash)
    {
        if (GetAttributes(path) is null)
        {
            return null;
        }

        var bytes = File.ReadAllBytes(path);
        if (!string.Equals(hash, Hash(bytes), StringComparison.Ordinal))
        {
            throw new StoreException(AgentErrorCode.StateCorrupt);
        }

        return bytes;
    }

    private void WriteAtomically(string path, byte[] bytes, bool replace)
    {
        var temp = ChildPath(Path.GetDirectoryName(path)!, Path.GetFileName(path) + TempSuffix + Guid.NewGuid().ToString("D"));
        var created = false;
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }

            if (replace)
            {
                RetryIo(() =>
                {
                    File.Replace(temp, path, null);
                    return true;
                }, sharingOnly: true);
            }
            else
            {
                File.Move(temp, path);
            }

            created = false;
        }
        finally
        {
            if (created)
            {
                try
                {
                    File.Delete(temp);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    // Preserve the original error. An interrupted state write is removed on open.
                }
            }
        }
    }

    private T RetryIo<T>(Func<T> action, bool sharingOnly)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return action();
            }
            catch (IOException exception) when (IsSharingViolation(exception) || (!sharingOnly && !OperatingSystem.IsWindows()))
            {
                if (attempt == _retryCount)
                {
                    throw new StoreException(AgentErrorCode.RunLocked);
                }

                Thread.Sleep(_retryDelay);
            }
        }
    }

    private static bool IsSharingViolation(IOException exception) =>
        exception.HResult is unchecked((int)0x80070020) or unchecked((int)0x80070021);

    private static bool IsHash(string? hash) =>
        hash is { Length: 64 } && hash.All(character => character is >= '0' and <= '9' or >= 'a' and <= 'f');

    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    private static byte[] Canonicalize(JsonElement element)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            WriteCanonical(writer, element);
        }

        return buffer.ToArray();
    }

    private static void WriteCanonical(Utf8JsonWriter writer, JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (var property in element.EnumerateObject().OrderBy(property => property.Name, StringComparer.Ordinal))
                {
                    writer.WritePropertyName(property.Name);
                    WriteCanonical(writer, property.Value);
                }

                writer.WriteEndObject();
                break;

            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in element.EnumerateArray())
                {
                    WriteCanonical(writer, item);
                }

                writer.WriteEndArray();
                break;

            default:
                element.WriteTo(writer);
                break;
        }
    }

    private sealed class StoreException(AgentErrorCode error) : Exception
    {
        public AgentErrorCode Error { get; } = error;
    }
}
