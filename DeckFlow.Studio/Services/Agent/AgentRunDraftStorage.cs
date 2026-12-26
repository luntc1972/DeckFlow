using System.Text.Json;
using System.Text.RegularExpressions;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Studio.ViewModels.Agent;
using DeckFlow.Studio.Models.Agent;
using Microsoft.Extensions.Logging;

namespace DeckFlow.Studio.Services.Agent;

internal sealed class AgentRunDraftStorage(string directory, TimeProvider clock, ILogger<AgentRunDraftStorage> logger)
{
    internal const int MaxFileBytes = 5 * 1024 * 1024;

    internal const string DraftFolderName = "agent-run-drafts";

    private static readonly SemaphoreSlim FileOperations = new(1);

    // Why: File-system paths from this machine must not be written into a draft file.
    private static readonly Regex FileSystemPathInWarning = new(
        @"(?<![\p{L}\p{Nd}])(?:[A-Za-z]|(?i:file)):[\\/]|\\\\[\p{L}\p{Nd}_.-]|" +
        @"(?:^|[\s'""`‘’“”([{=,;:])~[\\/][\p{L}\p{Nd}_.-]|" +
        @"(?:^|[\s'""`‘’“”([{=,;])//[\p{L}\p{Nd}_.-]|" +
        @"(?:^|[\s'""`‘’“”([{=,;:])/[\p{L}\p{Nd}_.-]+/[\p{L}\p{Nd}_.-]",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static bool CanStoreImportWarning(string warning) => !FileSystemPathInWarning.IsMatch(warning);

    private string DraftFolder => Path.Combine(directory, DraftFolderName);

    private string PathFor(Guid id) => Path.Combine(DraftFolder, $"{id:D}.json");

    internal Task<(IReadOnlyList<AgentRunDraftSummary> Rows, int OlderCount, bool SkippedUnreadable)> ListAsync(CancellationToken token) =>
        RunAsync<(IReadOnlyList<AgentRunDraftSummary>, int, bool)>(async () =>
        {
            var rows = new List<AgentRunDraftSummary>();
            var skippedUnreadable = false;
            foreach (var id in EnumerateIds())
            {
                token.ThrowIfCancellationRequested();
                if (await ReadDraftAsync(id, token, onReadFailure: () => skippedUnreadable = true) is not { } draft)
                {
                    continue;
                }

                var spec = draft.Fields.Import?.Value?.Spec;
                var deckLabel = spec is null ? "No deck yet" : string.Join(" + ", spec.Commanders.Select(slot =>
                    spec.CanonicalCards.GetValueOrDefault(slot.CardId)?.Name ?? slot.CardId.ToString()))
                    + $" · {AgentDisplayText.Format(draft.Fields.Mode)}";
                rows.Add(new AgentRunDraftSummary(id, deckLabel, draft.SavedAtUtc));
            }

            return (rows.OrderByDescending(row => row.SavedAtUtc).ThenBy(row => row.Id).Take(20).ToArray(),
                Math.Max(0, rows.Count - 20), skippedUnreadable);
        }, token);

    private IEnumerable<Guid> EnumerateIds()
    {
        string[] paths;
        try
        {
            paths = Directory.GetFiles(DraftFolder);
        }
        catch (DirectoryNotFoundException)
        {
            yield break;
        }

        foreach (var path in paths)
        {
            if (Path.GetExtension(path) == ".json" && Guid.TryParseExact(Path.GetFileNameWithoutExtension(path), "D", out var id)
                && id != Guid.Empty && Path.GetFileName(path) == $"{id:D}.json")
            {
                yield return id;
            }
        }
    }

    internal Task<AgentRunDraftFile?> LoadAsync(Guid id, CancellationToken token, bool reportReadFailure = false) => id == Guid.Empty
        ? Task.FromResult<AgentRunDraftFile?>(null)
        : RunAsync(() => ReadDraftAsync(id, token, reportReadFailure), token);

    private async Task<AgentRunDraftFile?> ReadDraftAsync(Guid id, CancellationToken token,
        bool reportReadFailure = false, Action? onReadFailure = null)
    {
        try
        {
            var snapshot = await ReadSnapshotAsync(id, token);
            return snapshot is null ? null : new AgentRunDraftFile(id, snapshot.Restore(), snapshot.Step,
                snapshot.SavedAtUtc, snapshot.SaveCounter, snapshot.SavingSessionId);
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or ArgumentException
            or NullReferenceException or NotSupportedException or FormatException or OverflowException)
        {
            token.ThrowIfCancellationRequested();
            onReadFailure?.Invoke();
            try
            {
                File.Delete(PathFor(id));
                logger.LogWarning("Removed malformed wizard draft {DraftId} ({ExceptionType}).", id, exception.GetType().Name);
            }
            catch (Exception deleteError) when (!reportReadFailure && (deleteError is IOException or UnauthorizedAccessException))
            {
                logger.LogWarning("Could not remove malformed wizard draft {DraftId} ({ExceptionType}).", id, deleteError.GetType().Name);
            }

            return null;
        }
        catch (Exception exception) when (!reportReadFailure && (exception is InvalidDataException or IOException or UnauthorizedAccessException))
        {
            onReadFailure?.Invoke();
            logger.LogWarning("Could not read wizard draft {DraftId} ({ExceptionType}).", id, exception.GetType().Name);
            return null;
        }
    }

    private async Task<AgentRunDraftSnapshot?> ReadSnapshotAsync(Guid id, CancellationToken token)
    {
        try
        {
            await using var stream = new FileStream(PathFor(id), FileMode.Open, FileAccess.Read,
                FileShare.Read | FileShare.Delete, 4096, FileOptions.Asynchronous);
            if (stream.Length > MaxFileBytes)
            {
                throw new InvalidDataException("Wizard draft exceeds the file size limit.");
            }

            var bytes = new byte[checked((int)stream.Length)];
            await stream.ReadExactlyAsync(bytes, token);
            var snapshot = JsonSerializer.Deserialize<AgentRunDraftSnapshot>(bytes);
            if (snapshot is not { Version: 1 or 2, Step: >= 1 and <= 4 }
                || snapshot.SavedAtUtc == default || snapshot.SavedAtUtc.Offset != TimeSpan.Zero
                || (snapshot.Version == 2 && (snapshot.SaveCounter <= 0 || snapshot.SavingSessionId == Guid.Empty)))
            {
                throw new JsonException("Invalid wizard draft metadata.");
            }

            return snapshot;
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    internal Task<(long Counter, bool Removed, bool Changed)> SaveAsync(Guid id, Guid sessionId,
        (long Counter, Guid Writer) expected, bool allowMissing, bool overwrite, AgentRunDraftState draft,
        int step, CancellationToken token) => RunAsync<(long, bool, bool)>(async () =>
    {
        var current = await ReadSnapshotAsync(id, token);
        var conflict = CheckConflict(current, expected, allowMissing);
        if (conflict.Removed || (conflict.Changed && !overwrite))
        {
            return (expected.Counter, conflict.Removed, conflict.Changed);
        }

        var counter = Math.Max(current?.SaveCounter ?? 0, expected.Counter) + 1;
        var snapshot = AgentRunDraftSnapshot.Capture(draft, step) with
        {
            SavedAtUtc = clock.GetUtcNow(),
            SaveCounter = counter,
            SavingSessionId = sessionId
        };
        if (draft.Import is { Outcome: AgentWorkbenchOutcome.Succeeded, Value: { } imported })
        {
            if (!CanStoreImport(imported.Spec))
            {
                throw new InvalidDataException("Unsupported imported deck settings.");
            }

            using var spec = JsonDocument.Parse(AgentWorkbenchSpecJson.SerializeSpec(imported.Spec));
            snapshot = snapshot with
            {
                ImportedSpec = spec.RootElement.Clone(),
                LegalityWarnings = imported.LegalityWarnings.ToArray(),
                ImportWarnings = imported.Warnings.Where(CanStoreImportWarning).ToArray()
            };
        }


        await WriteAsync(PathFor(id), snapshot, token);
        return (counter, false, false);
    }, token);

    private static async Task WriteAsync(string path, AgentRunDraftSnapshot snapshot, CancellationToken token)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(snapshot);
        if (bytes.Length > MaxFileBytes)
        {
            throw new InvalidDataException("Wizard draft exceeds the file size limit.");
        }

        var folder = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(folder);
        var tempPath = Path.Combine(folder, $".{Guid.NewGuid():N}.tmp");
        var options = new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Options = FileOptions.Asynchronous
        };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        var stream = new FileStream(tempPath, options);
        try
        {
            await using (stream)
            {
                await stream.WriteAsync(bytes, token);
            }

            token.ThrowIfCancellationRequested();
            File.Move(tempPath, path, overwrite: true);
        }
        finally
        {
            File.Delete(tempPath);
        }
    }

    internal Task<(bool Removed, bool Changed)> ClearForInitializeAsync(Guid id,
        (long Counter, Guid Writer) expected, bool allowMissing, CancellationToken token) => RunAsync(async () =>
    {
        var conflict = CheckConflict(await ReadSnapshotAsync(id, token), expected, allowMissing);
        if (!conflict.Removed && !conflict.Changed)
        {
            Delete(id, token);
        }

        return conflict;
    }, token);

    private static (bool Removed, bool Changed) CheckConflict(AgentRunDraftSnapshot? current,
        (long Counter, Guid Writer) expected, bool allowMissing) => current is null
        ? (!allowMissing, false)
        : (false, (current.SaveCounter, current.SavingSessionId) != expected);

    internal Task ClearAsync(Guid id, CancellationToken token) => RunAsync(() =>
    {
        if (id != Guid.Empty)
        {
            Delete(id, token);
        }

        return Task.FromResult(true);
    }, token);

    private void Delete(Guid id, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        try
        {
            File.Delete(PathFor(id));
        }
        catch (DirectoryNotFoundException)
        {
            // An absent directory cannot contain a saved draft.
        }
    }

    private static Task<T> RunAsync<T>(Func<Task<T>> operation, CancellationToken token) => Task.Run(async () =>
    {
        await FileOperations.WaitAsync(token);
        try
        {
            return await operation();
        }
        finally
        {
            FileOperations.Release();
        }
    }, token);

    internal static bool CanStoreImport(AgentWorkbenchRunSpec spec) =>
        spec.Providers.All(provider => provider.ApprovedLocalPaths is { Count: 0 })
        && (spec.ToolSettings.Parameters.Count == 0
            || (spec.ToolSettings.Parameters.Count == 1 && spec.ToolSettings.TryGetAnalyzeLineageDepth(out _)));
}
