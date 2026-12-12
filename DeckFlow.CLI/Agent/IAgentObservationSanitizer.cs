namespace DeckFlow.CLI.Agent;

/// <summary>Transforms typed provider data at the session boundary before evidence is stored or returned.</summary>
internal interface IAgentObservationSanitizer
{
    T Sanitize<T>(string tool, T data) where T : class;
}
