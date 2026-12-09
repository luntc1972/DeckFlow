using DeckFlow.Core.Orchestration;
using Microsoft.Extensions.Logging;

namespace DeckFlow.Core.Tests;

internal sealed class RecordingOrchestratorProgress : DeckFlow.Core.Orchestration.IOrchestratorProgress
{
    public List<string> Messages { get; } = [];

    public void Report(string message)
    {
        Messages.Add(message);
    }
}

internal sealed class RecordingLogger<T> : ILogger<T>
{
    public List<RecordedLogEntry> Entries { get; } = [];

    public IDisposable BeginScope<TState>(TState state)
        where TState : notnull
        => NullScope.Instance;

    public bool IsEnabled(LogLevel logLevel)
        => true;

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        ArgumentNullException.ThrowIfNull(formatter);
        Entries.Add(new RecordedLogEntry(logLevel, formatter(state, exception), exception));
    }

    internal sealed record RecordedLogEntry(LogLevel Level, string Message, Exception? Exception);

    private sealed class NullScope : IDisposable
    {
        public static NullScope Instance { get; } = new();

        public void Dispose()
        {
        }
    }
}

internal static class OrchestratorTestHelpers
{
    internal static async Task<IReadOnlyList<string>> CopyApprovedArtifactsAsync(
        ContentKbOrchestrator orchestrator, string dataRoot, string targetRoot)
    {
        var rows = await orchestrator.GetApprovedArtifactsAsync();
        return await orchestrator.CopyApprovedArtifactsToPrivateKbRootAsync(dataRoot, targetRoot, rows.Select(row => row.ArtifactPath).ToArray());
    }
}
