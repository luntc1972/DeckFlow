using RestSharp;

namespace DeckFlow.Core.Integration;

/// <summary>
/// Creates RestSharp <see cref="RestClient"/> instances configured for the public Scryfall REST API.
/// </summary>
public interface IScryfallRestClientFactory
{
    /// <summary>Returns a RestClient wrapping a factory-sourced HttpClient. Cheap to call repeatedly.</summary>
    RestClient Create();
}
