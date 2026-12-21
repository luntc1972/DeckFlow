namespace DeckFlow.Core.Integration;

/// <summary>
/// Represents a mechanic lookup result from the official rules source.
/// </summary>
/// <param name="Query">Original user query.</param>
/// <param name="Found">Whether a matching mechanic entry was found.</param>
/// <param name="MechanicName">Matched mechanic or rules term name.</param>
/// <param name="RuleReference">Primary rule reference for the result.</param>
/// <param name="MatchType">Explains how the match was found.</param>
/// <param name="RulesText">Official rules text snippet returned for the match.</param>
/// <param name="SummaryText">Short explanatory summary when available.</param>
/// <param name="RulesPageUrl">Official Wizards rules page URL.</param>
/// <param name="RulesTextUrl">Direct URL to the current Comprehensive Rules text file.</param>
public sealed record MechanicLookupResult(
    string Query,
    bool Found,
    string? MechanicName,
    string? RuleReference,
    string? MatchType,
    string? RulesText,
    string? SummaryText,
    string RulesPageUrl,
    string? RulesTextUrl)
{
    /// <summary>
    /// Creates an empty mechanic lookup result.
    /// </summary>
    public static MechanicLookupResult NotFound(string query, string rulesPageUrl, string? rulesTextUrl)
        => new(query, false, null, null, null, null, null, rulesPageUrl, rulesTextUrl);
}
