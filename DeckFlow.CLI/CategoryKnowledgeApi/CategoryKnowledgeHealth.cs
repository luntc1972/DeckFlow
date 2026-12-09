namespace DeckFlow.CLI.CategoryKnowledgeApi;

/// <summary>
/// Thread-safe <see cref="ICategoryKnowledgeHealth"/>; one instance per CLI run.
/// </summary>
public sealed class CategoryKnowledgeHealth : ICategoryKnowledgeHealth
{
    private readonly object _gate = new();
    private readonly List<string> _failures = new();
    private readonly List<string> _warnings = new();

    /// <inheritdoc />
    public bool HasFailed
    {
        get
        {
            lock (_gate)
            {
                return _failures.Count > 0;
            }
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<string> Failures
    {
        get
        {
            lock (_gate)
            {
                return _failures.ToArray();
            }
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<string> Warnings
    {
        get
        {
            lock (_gate)
            {
                return _warnings.ToArray();
            }
        }
    }

    /// <inheritdoc />
    public void RecordFailure(string message)
    {
        lock (_gate)
        {
            _failures.Add(message);
        }
    }

    /// <inheritdoc />
    public void RecordWarning(string message)
    {
        lock (_gate)
        {
            _warnings.Add(message);
        }
    }
}
