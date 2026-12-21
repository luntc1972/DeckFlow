using DeckFlow.Core.CutLab;
using DeckFlow.Web.Models.CutLab;

namespace DeckFlow.Web.Services.CutLab;

/// <summary>Applies user-requested role-override edits to Cut Lab session state.</summary>
public static class CutLabRoleOverrideEditor
{
    /// <summary>Applies a requested edit to session state.</summary>
    public static bool TryApplyEdit(
        CutLabState state,
        string cardName,
        string? role,
        CutLabRoleOverrideOperation operation,
        out CutLabState updated,
        out string? error)
    {
        updated = state;
        error = null;
        CutLabPoolCard? card = state.Pool.FirstOrDefault(candidate =>
            CutLabCardNames.Normalize(candidate.Name) == CutLabCardNames.Normalize(cardName));

        if (card is null)
        {
            return Refuse(CutLabMessages.RoleOverrideCardNotInPoolMessage, out error);
        }

        if (card.IsCommander || CutLabCommanderNames.Resolve(state)
            .Select(CutLabCardNames.Normalize)
            .Contains(CutLabCardNames.Normalize(card.Name)))
        {
            return Refuse(CutLabMessages.RoleOverrideCommanderMessage, out error);
        }

        if (operation == CutLabRoleOverrideOperation.Unspecified)
        {
            return Refuse(CutLabMessages.RoleOverrideRefusedMessage, out error);
        }

        List<CutLabRoleOverride> entries = (state.RoleOverrides ?? []).ToList();
        if (operation == CutLabRoleOverrideOperation.Reset)
        {
            entries.RemoveAll(item => CutLabCardNames.Normalize(item.Name) == CutLabCardNames.Normalize(card.Name));
        }
        else
        {
            string? key = CutLabRoleOverrideRules.EditableRoleKeys.FirstOrDefault(candidate =>
                string.Equals(candidate, role, StringComparison.OrdinalIgnoreCase));

            if (string.Equals(role, CutLabRoleKeys.Lands, StringComparison.OrdinalIgnoreCase))
            {
                return Refuse(CutLabMessages.RoleOverrideLandsLockedMessage, out error);
            }

            if (key is null)
            {
                return Refuse(CutLabMessages.RoleOverrideRefusedMessage, out error);
            }

            if (operation == CutLabRoleOverrideOperation.Add && key == "ramp" && CutLabRoleOverrideRules.IsLand(card))
            {
                return Refuse(CutLabMessages.RoleOverrideRampOnLandMessage, out error);
            }

            if (CutLabRoleOverrideRules.Find(entries, card.Name) is null && entries.Count >= CutLabRoleOverrideRules.MaxRoleOverrides)
            {
                return Refuse(CutLabMessages.RoleOverrideLimitMessage, out error);
            }

            CutLabRoleOverride current = CutLabRoleOverrideRules.Find(entries, card.Name) ?? new CutLabRoleOverride { Name = card.Name };
            entries.RemoveAll(item => CutLabCardNames.Normalize(item.Name) == CutLabCardNames.Normalize(card.Name));
            List<string> added = (current.Added ?? []).ToList();
            List<string> removed = (current.Removed ?? []).ToList();

            if (operation == CutLabRoleOverrideOperation.Add)
            {
                removed.RemoveAll(item => string.Equals(item, key, StringComparison.OrdinalIgnoreCase));
                added.Add(key);

                if (key == "interaction-targeted")
                {
                    added.RemoveAll(item => string.Equals(item, "interaction-mass", StringComparison.OrdinalIgnoreCase));
                    removed.Add("interaction-mass");
                }
                else if (key == "interaction-mass")
                {
                    added.RemoveAll(item => string.Equals(item, "interaction-targeted", StringComparison.OrdinalIgnoreCase));
                    removed.Add("interaction-targeted");
                }
            }
            else
            {
                added.RemoveAll(item => string.Equals(item, key, StringComparison.OrdinalIgnoreCase));
                removed.Add(key);
            }

            entries.Add(new CutLabRoleOverride { Name = card.Name, Added = added, Removed = removed });
        }

        IReadOnlyList<CutLabRoleOverride> sanitized = CutLabRoleOverrideRules.Sanitize(entries, state.Pool, CutLabCommanderNames.Resolve(state));
        if (CutLabRoleOverrideRules.Fingerprint(sanitized) == CutLabRoleOverrideRules.Fingerprint(state.RoleOverrides))
        {
            return true;
        }

        updated = state with
        {
            RoleOverrides = sanitized,
            BaselineSnapshot = null,
            BaselineActualLands = null,
            BaselineTargetLands = null,
            BaselineRoleSource = null,
        };
        return true;
    }

    private static bool Refuse(string message, out string? error)
    {
        error = message;
        return false;
    }
}
