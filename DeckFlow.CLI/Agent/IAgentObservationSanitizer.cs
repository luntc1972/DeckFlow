namespace DeckFlow.CLI.Agent;

/// <summary>Transforms typed provider data at the session boundary before evidence is stored or returned.</summary>
internal interface IAgentObservationSanitizer
{
    /// <summary>Projects an allowlisted tool payload into the session contract.</summary>
    /// <remarks>The session uses object when the raw and observed contracts have different types.</remarks>
    T Sanitize<T>(string tool, T data) where T : class;
}
