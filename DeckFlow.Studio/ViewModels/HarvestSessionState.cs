using DeckFlow.Core.Orchestration;

namespace DeckFlow.Studio.ViewModels;

/// <summary>
/// Holds Harvest page inputs, rows, selections, and results for the current Studio circuit.
/// </summary>
public sealed class HarvestSessionState : IDisposable
{
    private HarvestJobRunner? _runner;
    private HarvestJobKind? _runningKind;
    private int _version;
    private int _lastCompletedVersion;

    internal int Version => Volatile.Read(ref _version);
    internal HarvestJobKind? LastCompletedKind { get; private set; }

    // Why: exclusion changes invalidate rows without replaying a completed runner log.
    internal int LastCompletedVersion => Volatile.Read(ref _lastCompletedVersion);
    internal int ObservedLogVersion { get; set; }

    internal void ObserveRunner(HarvestJobRunner runner)
    {
        if (_runner is not null)
        {
            return;
        }

        // Why: a job can finish between page instances, so completion tracking lives for the circuit.
        _runner = runner;
        runner.Changed += OnRunnerChanged;
        _runningKind = runner.CurrentKind;
    }

    private void OnRunnerChanged(string? line)
    {
        if (line is not null)
        {
            return;
        }

        if (_runner?.CurrentKind is { } runningKind)
        {
            _runningKind = runningKind;
        }
        else if (_runningKind is { } completedKind)
        {
            _runningKind = null;
            LastCompletedKind = completedKind;
            Volatile.Write(ref _lastCompletedVersion, Interlocked.Increment(ref _version));
        }
    }

    /// <summary>
    /// Unsubscribes from the singleton runner when the circuit scope ends, allowing the circuit state to be collected.
    /// </summary>
    public void Dispose()
    {
        if (_runner is not null)
        {
            _runner.Changed -= OnRunnerChanged;
        }
    }

    internal string SelectedCreatorRef { get; set; } = string.Empty;
    internal bool ShowAllVideos { get; set; }
    internal HashSet<string> SkippedVideoIds { get; set; } = new();
    internal string BrowsCreatorFilter { get; set; } = string.Empty;
    internal string ChannelInput { get; set; } = string.Empty;
    internal int BrowseLimit { get; set; } = 25;
    internal int BrowseSkip { get; set; }
    internal bool ChannelBrowseDone { get; set; }
    internal string ChannelBrowseError { get; set; } = string.Empty;
    internal List<VideoViewModel> ChannelVideos { get; set; } = new();
    internal bool AllChannelSelected { get; set; }
    internal string LastBrowsedChannel { get; set; } = string.Empty;
    internal string PasteQueueText { get; set; } = string.Empty;
    internal string QueueAddError { get; set; } = string.Empty;
    internal bool AddToQueueDone { get; set; }
    internal int LastAddCount { get; set; }
    internal string LastAddInput { get; set; } = string.Empty;
    internal List<VideoViewModel> QueueVideos { get; } = new();
    internal bool AllQueueSelected { get; set; }
    internal List<string> LogLines { get; set; } = new();
    internal string BlockError { get; set; } = string.Empty;
    internal bool PendingActionError { get; set; }
    internal HarvestResult? HarvestResult { get; set; }
    internal int SuppressedGroupCount { get; set; }
    internal bool HarvestCancelled { get; set; }
    internal bool ShowOutcomeCard { get; set; }
    internal int OutcomeHarvestReadyCount { get; set; }
    internal int OutcomeAutoApprovedCount { get; set; }
    internal DistillResult? OneClickDistillResult { get; set; }
    internal string OneClickMeteredMessage { get; set; } = string.Empty;
    internal List<string> DistillLogLines { get; set; } = new();
    internal DistillResult? DistillDryRunResult { get; set; }
    internal DistillResult? DistillLiveResult { get; set; }
    internal bool DistillCancelled { get; set; }
    internal TimeSpan? DistillTotalElapsed { get; set; }
    internal List<VideoViewModel> PendingDistillVideos { get; set; } = new();
    internal void NotifyExclusionsChanged()
    {
        // Why: open and reopened Harvest views use the session version to refresh stale eligibility.
        Interlocked.Increment(ref _version);
    }

    internal int PendingRowsVersion { get; set; }
    internal int BrowseVersion { get; set; }
    internal bool PendingLoaded { get; set; }
    internal bool PendingLoadSettled { get; set; }
    internal bool AllPendingSelected { get; set; }
    internal string PendingDistillMessage { get; set; } = string.Empty;
    internal bool ShowHiddenVideos { get; set; }
}
