namespace DeckFlow.Core.CutLab;

/// <summary>Defines display roles independently of the roles that carry floors.</summary>
public static class CutLabRoleKeys
{
    /// <summary>Returns whether a role applies to the deck's active trigger families.</summary>
    public static bool IsApplicable(string roleKey, IReadOnlyList<string> activeTriggerFamilies) =>
        roleKey != Enablers || activeTriggerFamilies.Count > 0;

    /// <summary>Role key for lands.</summary>
    public const string Lands = "lands";

    /// <summary>Mana acceleration role key.</summary>
    public const string Ramp = "ramp";
    /// <summary>Repeatable value engines role key.</summary>
    public const string Engines = "engines";
    /// <summary>Synergy payoffs role key.</summary>
    public const string Payoffs = "payoffs";
    /// <summary>Win conditions role key.</summary>
    public const string Wincons = "wincons";

    /// <summary>Role key for graveyard recursion.</summary>
    public const string Recursion = "recursion";

    /// <summary>Role key for continuing opponent restrictions and taxes.</summary>
    public const string Stax = "stax";

    /// <summary>Role key for cards that search for other cards.</summary>
    public const string Tutor = "tutor";

    /// <summary>Role key for protecting cards.</summary>
    public const string Protection = "protection";

    /// <summary>Role key for targeted interaction.</summary>
    public const string InteractionTargeted = "interaction-targeted";

    /// <summary>Role key for mass interaction.</summary>
    public const string InteractionMass = "interaction-mass";

    /// <summary>Role key for card draw.</summary>
    public const string Draw = "draw";

    /// <summary>Cards that fire an active commander trigger family.</summary>
    public const string Enablers = "enablers";

    /// <summary>Display-only fallback role key.</summary>
    public const string Residual = "other";

    /// <summary>Stable serialized role keys in the fixed Cut Lab display and persistence order.</summary>
    internal static readonly IReadOnlyList<string> Floored =
    [
        "lands",
        "ramp",
        "draw",
        "interaction-targeted",
        "interaction-mass",
        "protection",
        "engines",
        "payoffs",
        "wincons",
        "tutor",
    ];

    /// <summary>
    /// Ordered floor-less roles and their default display labels. Adding a floor-less role requires
    /// one key/label entry here plus its assignment rule.
    /// </summary>
    internal static readonly IReadOnlyList<(string Key, string Label)> FloorlessRegistry = Array.AsReadOnly(new[]
    {
        (Key: Recursion, Label: "Recursion"),
        (Key: Stax, Label: "Stax"),
        (Key: Enablers, Label: "Enablers"),
    });

    /// <summary>Roles that may be displayed and assigned without a floor.</summary>
    public static readonly IReadOnlyList<string> Floorless = Array.AsReadOnly(FloorlessRegistry.Select(entry => entry.Key).ToArray());

    /// <summary>Floor roles followed by floor-less roles, excluding the display-only fallback.</summary>
    public static readonly IReadOnlyList<string> Scorable = Array.AsReadOnly(
        Floored.Concat(Floorless).ToArray());

    /// <summary>Floor roles followed by floor-less roles and the display-only fallback.</summary>
    public static readonly IReadOnlyList<string> Display = Array.AsReadOnly(
        Scorable.Append(Residual).ToArray());
}
