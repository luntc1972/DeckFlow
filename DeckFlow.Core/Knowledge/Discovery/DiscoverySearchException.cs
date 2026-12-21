using System.Net;

namespace DeckFlow.Core.Knowledge.Discovery;

/// <summary>Identifies a failure of the Scryfall card discovery search.</summary>
public sealed class DiscoverySearchException : HttpRequestException
{
    /// <summary>Creates a search failure with its underlying exception and HTTP status, if available.</summary>
    public DiscoverySearchException(string message, Exception? innerException, HttpStatusCode? statusCode)
        : base(message, innerException, statusCode)
    {
    }
}
