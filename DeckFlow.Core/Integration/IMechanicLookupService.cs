namespace DeckFlow.Core.Integration;

/// <summary>
/// Looks up official Magic mechanic rules from the current Wizards of the Coast Comprehensive Rules text.
/// </summary>
public interface IMechanicLookupService
{
    /// <summary>
    /// Finds official rules text for a mechanic or related rules term.
    /// </summary>
    /// <param name="mechanicName">Mechanic or rules term to search for.</param>
    /// <param name="cancellationToken">Cancellation token for the request.</param>
    Task<MechanicLookupResult> LookupAsync(string mechanicName, CancellationToken cancellationToken = default);
}
