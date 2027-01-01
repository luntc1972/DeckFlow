using DeckFlow.Core.Agent;
using DeckFlow.Core.CutLab;

namespace DeckFlow.CLI.AgentTools.Rulings;

internal static class RulingRules
{
    /// <summary>Maximum number of rulings that can be applied to a deck.</summary>
    internal const int MaxRulingsPerDeck = CutLabRoleOverrideRules.MaxRoleOverrides;

    /// <summary>Suffix for a failed save.</summary>
    internal const string SaveFailed = "Nothing was saved.";

    /// <summary>Suffix for a failed change.</summary>
    internal const string ChangeFailed = "Nothing was changed.";

    /// <summary>Error for an unsupported ruling scope.</summary>
    internal const string InvalidScope = "The scope must be deck or all.";

    /// <summary>Error for a deck ruling with no deck name.</summary>
    internal const string DeckNameRequired = "A deck name is required for a deck ruling.";

    /// <summary>Error for a ruling with no name.</summary>
    internal const string NameRequired = "The ruling name must not be empty.";

    /// <summary>Returns every rule broken by a proposed ruling.</summary>
    public static IReadOnlyList<string> Check(string? name, IReadOnlyList<string>? add, IReadOnlyList<string>? remove, string? reason)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(name))
        {
            errors.Add(NameRequired);
        }

        CheckRolesAndReason(add, remove, reason, errors);
        return errors;
    }

    private static void CheckRolesAndReason(IReadOnlyList<string>? add, IReadOnlyList<string>? remove,
        string? reason, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            errors.Add("The ruling reason must not be empty.");
        }

        if (reason != null && (reason.Trim().Length > 300 || reason.Any(character => character is '\r' or '\n' or '\v' or '\f' or '\u0085' or '\u2028' or '\u2029')))
        {
            errors.Add("The ruling reason must be one line of at most 300 characters.");
        }

        if (add is null || remove is null)
        {
            errors.Add("The add and remove role lists are required.");
            return;
        }

        if (add.Count == 0 && remove.Count == 0)
        {
            errors.Add("The ruling must add or remove at least one role.");
        }

        foreach (string role in add.Concat(remove).Distinct(StringComparer.Ordinal))
        {
            if (!CutLabRoleOverrideRules.EditableRoleKeys.Contains(role, StringComparer.Ordinal))
            {
                errors.Add($"The role '{role}' is not editable.");
            }
        }

        if (add.Intersect(remove, StringComparer.Ordinal).Any())
        {
            errors.Add("The same role cannot appear in both add and remove.");
        }
    }

    /// <summary>Rejects a ruling that breaks any validation rules.</summary>
    internal static void RequireValidRuling(string? name, IReadOnlyList<string>? add, IReadOnlyList<string>? remove,
        string? reason) =>
        RequireNoErrors(Check(name, add, remove, reason));

    /// <summary>Rejects invalid roles or reason before the ruling name is known.</summary>
    internal static void RequireValidRolesAndReason(IReadOnlyList<string>? add, IReadOnlyList<string>? remove, string? reason)
    {
        var errors = new List<string>();
        CheckRolesAndReason(add, remove, reason, errors);
        RequireNoErrors(errors);
    }

    private static void RequireNoErrors(IReadOnlyList<string> errors)
    {
        if (errors.Count > 0)
        {
            throw new AgentToolInputException($"{string.Join(" ", errors)} {SaveFailed}");
        }
    }

    /// <summary>Resolves the deck name required by the save scope.</summary>
    internal static string? DeckNameForSave(string? deckName, bool saveToWaitingList)
    {
        if (deckName is not null)
        {
            return NormalizeDeckName(deckName, SaveFailed);
        }

        if (!saveToWaitingList)
        {
            throw new AgentToolInputException($"{DeckNameRequired} {SaveFailed}");
        }

        return null;
    }

    /// <summary>Trims ruling text and removes duplicate roles.</summary>
    internal static RulingException NormalizeRuling(RulingException ruling) => ruling with
    {
        Name = ruling.Name.Trim(),
        Reason = ruling.Reason.Trim(),
        Add = ruling.Add.Distinct(StringComparer.Ordinal).ToArray(),
        Remove = ruling.Remove.Distinct(StringComparer.Ordinal).ToArray()
    };

    /// <summary>Returns whether Cut Lab can restore a role affected by the ruling.</summary>
    internal static bool CanRestoreRole(IReadOnlyList<string> add, IReadOnlyList<string> remove) =>
        // Why: The live Cut Lab rules can restore these roles after applying the ruling.
        // The tag merge can restore recursion, protection, and draw when enabled.
        remove.Any(role => role is CutLabRoleKeys.Wincons or CutLabRoleKeys.Ramp or CutLabRoleKeys.Enablers
            or CutLabRoleKeys.Recursion or CutLabRoleKeys.Protection or CutLabRoleKeys.Draw) ||
        add.Concat(remove).Any(role => role is CutLabRoleKeys.InteractionTargeted or CutLabRoleKeys.InteractionMass);

    /// <summary>Lowercases a deck name and checks its length and slug format.</summary>
    public static string NormalizeDeckName(string deckName, string failureSuffix)
    {
        string normalized = AgentDeckName.Normalize(deckName);
        if (!IsDeckName(normalized))
        {
            throw new AgentToolInputException($"The deck name must match ^[a-z0-9]+(-[a-z0-9]+)*$ and be at most 64 characters. {failureSuffix}");
        }

        return normalized;
    }

    internal static bool IsDeckName(string deckName) =>
        AgentDeckName.IsValid(deckName);
}
