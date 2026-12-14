using Microsoft.AspNetCore.Http;

namespace DeckFlow.Web.Services.CategoryKnowledgeApi;

/// <summary>
/// Route strings for the keyed category knowledge API, shared by the controller and its client.
/// </summary>
public static class CategoryKnowledgeApiRoutes
{
    /// <summary>Controller route prefix, without a leading slash.</summary>
    public const string Prefix = "api/category-knowledge";

    /// <summary>Request path prefix for middleware matching, with the leading slash.</summary>
    public static readonly PathString PathPrefix = new("/" + Prefix);

    /// <summary>GET total processed deck count.</summary>
    public const string ProcessedDeckCount = "processed-deck-count";

    /// <summary>GET processed deck count for one commander.</summary>
    public const string CommanderDeckCount = "commander-deck-count";

    /// <summary>GET capped category rows for one commander.</summary>
    public const string CommanderRows = "commander-rows";

    /// <summary>GET per-category deck counts for one commander.</summary>
    public const string CommanderCategoryDeckCounts = "commander-category-deck-counts";

    /// <summary>GET cached category names for one card.</summary>
    public const string CardCategories = "card-categories";

    /// <summary>GET per-category deck counts for one card.</summary>
    public const string CardCategoryDeckCounts = "card-category-deck-counts";

    /// <summary>GET deck totals for one card, optionally narrowed to one board.</summary>
    public const string CardDeckTotals = "card-deck-totals";

    /// <summary>POST read-only batch category lookup for many card names.</summary>
    public const string CategoriesForNames = "categories-for-names";

    /// <summary>POST read-only batch role lookup for a single board.</summary>
    public const string BoardRolesForNames = "board-roles-for-names";
}
