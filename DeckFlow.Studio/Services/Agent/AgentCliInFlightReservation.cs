namespace DeckFlow.Studio.Services.Agent;

/// <summary>Owns one admission to the in-flight registry.</summary>
/// <param name="registry">The registry that admitted the call.</param>
/// <param name="call">The admitted call.</param>
internal sealed class AgentCliInFlightReservation(AgentCliInFlightRegistry registry, AgentCliInFlightCall call) : IDisposable
{
    /// <summary>Gets the admitted call.</summary>
    public AgentCliInFlightCall Call { get; } = call;

    /// <summary>Releases this admission. Repeated calls have no effect.</summary>
    public void Dispose() => registry.Release(this);
}
