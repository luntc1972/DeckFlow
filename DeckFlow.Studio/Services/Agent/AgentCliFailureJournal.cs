namespace DeckFlow.Studio.Services.Agent;

/// <summary>Keeps the latest CLI failures for a Studio circuit.</summary>
public sealed class AgentCliFailureJournal
{
    private const int Capacity = 32;
    private readonly Queue<AgentCliFailure> _failures = new(Capacity);

    /// <summary>Records a failure and evicts the oldest entry when the journal is full.</summary>
    public void Record(AgentCliFailure failure)
    {
        lock (_failures)
        {
            if (_failures.Count == Capacity)
            {
                _failures.Dequeue();
            }

            _failures.Enqueue(failure);
        }
    }

    /// <summary>Finds the most recent failure for the correlation identifier, if retained.</summary>
    public AgentCliFailure? Find(Guid correlationId)
    {
        lock (_failures)
        {
            return _failures.LastOrDefault(failure => failure.CorrelationId == correlationId);
        }
    }
}
