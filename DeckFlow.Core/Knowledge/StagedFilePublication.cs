namespace DeckFlow.Core.Knowledge;

internal sealed class StagedFilePublication(
    IReadOnlyList<(string Path, string Text)> files,
    Func<Task> commit,
    Action<Exception, string> reportRollbackFailure)
{
    internal async Task PublishAsync(CancellationToken cancellationToken = default)
    {
        var stagedFiles = new List<(string Path, string Stage)>();
        var installedFiles = new List<(string Path, byte[]? PreviousBytes)>();
        try
        {
            foreach (var (path, text) in files)
            {
                Stage(path, text, stagedFiles, cancellationToken);
            }

            foreach (var (path, stage) in stagedFiles)
            {
                Install(path, stage, installedFiles, cancellationToken);
            }

            await commit().ConfigureAwait(false);
        }
        catch
        {
            Restore(installedFiles);
            throw;
        }
        finally
        {
            Cleanup(stagedFiles);
        }
    }

    private static void Stage(
        string path,
        string text,
        List<(string Path, string Stage)> stagedFiles,
        CancellationToken cancellationToken)
    {
        // Why: Unique non-Markdown siblings avoid collisions with stale stages and artifact scans.
        cancellationToken.ThrowIfCancellationRequested();
        var stage = Path.Combine(Path.GetDirectoryName(path)!, $".redistill-{Guid.NewGuid():N}.tmp");
        stagedFiles.Add((path, stage));
        File.WriteAllText(stage, text);
    }

    private static void Install(
        string path,
        string stage,
        List<(string Path, byte[]? PreviousBytes)> installedFiles,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        byte[]? previousBytes;
        try
        {
            previousBytes = File.ReadAllBytes(path);
        }
        catch (FileNotFoundException)
        {
            previousBytes = null;
        }

        // Why: Sibling rename avoids exposing a partially written document.
        File.Move(stage, path, overwrite: true);
        installedFiles.Add((path, previousBytes));
    }

    private void Restore(List<(string Path, byte[]? PreviousBytes)> installedFiles)
    {
        // Why: Undo successful installs in reverse order, even when the request was cancelled.
        for (var i = installedFiles.Count - 1; i >= 0; i--)
        {
            var (path, previousBytes) = installedFiles[i];
            var step = $"restore {Path.GetFileName(path)}";
            try
            {
                if (previousBytes is null)
                {
                    File.Delete(path);
                }
                else
                {
                    // Why: Stage cleanup must leave the previous bytes available if the restore move fails.
                    var backup = $"{path}.redistill-{Guid.NewGuid():N}.bak";
                    step = $"write rollback backup {backup}";
                    File.WriteAllBytes(backup, previousBytes);
                    step = $"restore {Path.GetFileName(path)} from {backup}";
                    File.Move(backup, path, overwrite: true);
                }
            }
            catch (Exception exception)
            {
                ReportFailure(exception, step);
            }
        }
    }

    private void Cleanup(List<(string Path, string Stage)> stagedFiles)
    {
        foreach (var (_, stage) in stagedFiles)
        {
            try
            {
                File.Delete(stage);
            }
            catch (Exception exception)
            {
                ReportFailure(exception, $"delete {Path.GetFileName(stage)}");
            }
        }
    }

    private void ReportFailure(Exception exception, string step)
    {
        try
        {
            reportRollbackFailure(exception, step);
        }
        catch (Exception)
        {
            // Why: A reporting failure must never replace the publication exception.
        }
    }
}
