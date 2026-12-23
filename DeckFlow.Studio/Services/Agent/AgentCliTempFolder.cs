using Microsoft.Extensions.Logging;

namespace DeckFlow.Studio.Services.Agent;

/// <summary>Owns the temporary files passed to a CLI invocation.</summary>
internal sealed class AgentCliTempFolder : IDisposable
{
    private static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan RetryLimit = TimeSpan.FromSeconds(30);
    private readonly TimeProvider _timeProvider;
    private readonly ILogger _logger;
    private readonly string _path;
    private int _disposed;

    /// <summary>Creates an adapter-owned folder under the user's temporary directory.</summary>
    internal AgentCliTempFolder(TimeProvider timeProvider, ILogger logger)
    {
        _timeProvider = timeProvider;
        _logger = logger;
        var parent = Path.Combine(Path.GetTempPath(), "deckflow-studio-agent");
        var path = Path.Combine(parent, Guid.NewGuid().ToString("N"));
        if (OperatingSystem.IsWindows())
        {
            _path = Directory.CreateDirectory(path).FullName;
        }
        else
        {
            Directory.CreateDirectory(parent);
            _path = Directory.CreateDirectory(path,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute).FullName;
        }
    }

    /// <summary>Returns the absolute path for a file directly inside this folder.</summary>
    internal string GetPath(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName) || fileName is "." or ".." ||
            fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw new ArgumentException("Expected a temporary file name.", nameof(fileName));
        }

        return Path.Combine(_path, fileName);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0 || TryDelete())
        {
            return;
        }

        var started = _timeProvider.GetTimestamp();
        ITimer timer = null!;
        timer = _timeProvider.CreateTimer(Retry, null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        timer.Change(RetryInterval, Timeout.InfiniteTimeSpan);

        void Retry(object? state)
        {
            if (TryDelete())
            {
                timer.Dispose();
                return;
            }

            var remaining = RetryLimit - _timeProvider.GetElapsedTime(started);
            if (remaining <= TimeSpan.Zero)
            {
                timer.Dispose();
                _logger.LogWarning("Studio could not remove agent CLI temporary folder {TempFolder}.", _path);
                return;
            }

            timer.Change(remaining < RetryInterval ? remaining : RetryInterval, Timeout.InfiniteTimeSpan);
        }
    }

    private bool TryDelete()
    {
        try
        {
            Directory.Delete(_path, recursive: true);
            return true;
        }
        catch (DirectoryNotFoundException)
        {
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
