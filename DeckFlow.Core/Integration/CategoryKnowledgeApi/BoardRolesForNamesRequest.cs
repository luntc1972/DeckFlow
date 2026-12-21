namespace DeckFlow.Core.Integration.CategoryKnowledgeApi;

/// <summary>Batch request for qualifying canonical card roles on a board.</summary>
/// <param name="Names">Card names to resolve.</param>
/// <param name="Board">Board whose deck appearances are counted.</param>
/// <param name="MinimumDistinctDecks">Optional minimum decks assigning each role.</param>
/// <param name="MinimumRoleShare">Optional minimum fraction of appearances assigning each role.</param>
/// <param name="MaximumRolesPerCard">Optional maximum roles returned per card.</param>
public sealed record BoardRolesForNamesRequest(
    IReadOnlyList<string> Names,
    string Board,
    int? MinimumDistinctDecks = null,
    double? MinimumRoleShare = null,
    int? MaximumRolesPerCard = null);
