namespace DeckFlow.CLI.CategoryKnowledgeApi;

/// <summary>
/// Run-wide latch for remote category knowledge failures and warnings, so a consumer that swallows an
/// exception cannot hide missing data. Implementations are thread-safe.
/// </summary>
public interface ICategoryKnowledgeHealth
{
    /// <summary>True once any failure has been recorded.</summary>
    bool HasFailed { get; }

    /// <summary>Recorded failures, in order.</summary>
    IReadOnlyList<string> Failures { get; }

    /// <summary>Recorded warnings, in order.</summary>
    IReadOnlyList<string> Warnings { get; }

    /// <summary>Records a failure that makes this run's knowledge incomplete.</summary>
    /// <param name="message">Key-free description.</param>
    void RecordFailure(string message);

    /// <summary>Records a degradation that does not fail the run, such as truncated rows.</summary>
    /// <param name="message">Key-free description.</param>
    void RecordWarning(string message);
}
