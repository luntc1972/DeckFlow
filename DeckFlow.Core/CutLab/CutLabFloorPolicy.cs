using DeckFlow.Core.Commander;
using DeckFlow.Core.Manabase;

namespace DeckFlow.Core.CutLab;

/// <summary>
/// Host-neutral Cut Lab role-floor normalization: clamping untrusted persisted floors, migrating the
/// legacy single interaction floor, canonical role lookup, and bracket-derived default bands.
/// </summary>
public static class CutLabFloorPolicy
{
    /// <summary>Maximum supported role floor after clamping untrusted persisted values.</summary>
    // Why: Cut Lab accepts up to a 150-card non-commander pool, and the commander is the plus one.
    public const int MaxFloor = CutLabPoolRules.MaxPoolCards + 1;

    /// <summary>Clamps, canonicalizes, and de-duplicates untrusted persisted role-floor entries.</summary>
    /// <param name="state">Current Cut Lab working-session state.</param>
    /// <param name="bracketOverride">Optional bracket to use when migrating a legacy interaction floor.</param>
    /// <returns>The original state when already valid; otherwise a copy with corrected role floors.</returns>
    public static CutLabState ClampFloors(CutLabState state, int? bracketOverride = null)
    {
        ArgumentNullException.ThrowIfNull(state);

        IReadOnlyList<CutLabRoleFloor> sourceFloors = MigrateLegacyInteractionFloor(state, bracketOverride);
        List<CutLabRoleFloor> normalized = [];
        HashSet<string> seenRoles = new(StringComparer.OrdinalIgnoreCase);
        bool changed = !ReferenceEquals(sourceFloors, state.RoleFloors);

        foreach (CutLabRoleFloor roleFloor in sourceFloors)
        {
            if (!TryGetCanonicalRole(roleFloor.Role, out string canonicalRole))
            {
                changed = true;
                continue;
            }

            if (!seenRoles.Add(canonicalRole))
            {
                changed = true;
                continue;
            }

            int clampedFloor = Math.Clamp(roleFloor.Floor, 0, MaxFloor);
            bool entryChanged = clampedFloor != roleFloor.Floor
                || !string.Equals(roleFloor.Role, canonicalRole, StringComparison.Ordinal);
            changed |= entryChanged;
            normalized.Add(entryChanged ? roleFloor with { Role = canonicalRole, Floor = clampedFloor } : roleFloor);
        }

        if (!changed)
        {
            return state;
        }

        return state with
        {
            RoleFloors = normalized,
        };
    }

    internal static IReadOnlyList<CutLabRoleFloor> MigrateLegacyInteractionFloor(CutLabState state, int? bracketOverride = null)
    {
        ArgumentNullException.ThrowIfNull(state);

        IReadOnlyList<CutLabRoleFloor> roleFloors = state.RoleFloors;

        CutLabRoleFloor? legacyInteraction = null;
        bool hasUserSetTargeted = false;
        bool hasUserSetMass = false;
        bool hasNonUserSetTargeted = false;
        bool hasNonUserSetMass = false;

        foreach (CutLabRoleFloor floor in roleFloors)
        {
            if (string.Equals(floor.Role, "interaction", StringComparison.OrdinalIgnoreCase))
            {
                legacyInteraction ??= floor;
                continue;
            }

            if (string.Equals(floor.Role, "interaction-targeted", StringComparison.OrdinalIgnoreCase))
            {
                hasUserSetTargeted |= floor.IsUserSet;
                hasNonUserSetTargeted |= !floor.IsUserSet;
                continue;
            }

            if (string.Equals(floor.Role, "interaction-mass", StringComparison.OrdinalIgnoreCase))
            {
                hasUserSetMass |= floor.IsUserSet;
                hasNonUserSetMass |= !floor.IsUserSet;
            }
        }

        if (legacyInteraction is null)
        {
            return roleFloors;
        }

        if (!legacyInteraction.IsUserSet)
        {
            List<CutLabRoleFloor> dropped = [];
            bool changed = false;
            foreach (CutLabRoleFloor floor in roleFloors)
            {
                if (string.Equals(floor.Role, "interaction", StringComparison.OrdinalIgnoreCase))
                {
                    changed = true;
                    continue;
                }

                dropped.Add(floor);
            }

            return changed ? dropped : roleFloors;
        }

        if (hasUserSetTargeted || hasUserSetMass)
        {
            List<CutLabRoleFloor> explicitWins = [];
            bool changed = false;
            foreach (CutLabRoleFloor floor in roleFloors)
            {
                if (string.Equals(floor.Role, "interaction", StringComparison.OrdinalIgnoreCase))
                {
                    changed = true;
                    continue;
                }

                explicitWins.Add(floor);
            }

            return changed ? explicitWins : roleFloors;
        }

        int? declaredBracket = bracketOverride ?? state.Intent.Bracket;
        var (tier, cedhIntent, _) = ResolveBracket(declaredBracket, state.Intent.PlayExperience);
        var (oldBandRow, _) = ManabaseBaselineRowMapper.Map(tier, cedhIntent, ManabaseBaselineScale.Old);
        int targetedDefault = GetDefaultInteractionTargetedFloor(oldBandRow);
        int massDefault = GetDefaultInteractionMassFloor(oldBandRow);
        int totalDefault = targetedDefault + massDefault;
        int migratedTargeted = (int)Math.Round((double)legacyInteraction.Floor * targetedDefault / totalDefault, MidpointRounding.AwayFromZero);
        int migratedMass = legacyInteraction.Floor - migratedTargeted;

        List<CutLabRoleFloor> migrated = [];
        bool inserted = false;

        foreach (CutLabRoleFloor floor in roleFloors)
        {
            if (string.Equals(floor.Role, "interaction", StringComparison.OrdinalIgnoreCase))
            {
                if (!inserted)
                {
                    migrated.Add(new CutLabRoleFloor
                    {
                        Role = "interaction-targeted",
                        Floor = migratedTargeted,
                        IsUserSet = true,
                    });
                    migrated.Add(new CutLabRoleFloor
                    {
                        Role = "interaction-mass",
                        Floor = migratedMass,
                        IsUserSet = true,
                    });
                    inserted = true;
                }

                continue;
            }

            if ((hasNonUserSetTargeted && string.Equals(floor.Role, "interaction-targeted", StringComparison.OrdinalIgnoreCase))
                || (hasNonUserSetMass && string.Equals(floor.Role, "interaction-mass", StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            migrated.Add(floor);
        }

        return migrated;
    }

    internal static bool TryGetCanonicalRole(string? role, out string canonicalRole)
    {
        foreach (string candidate in CutLabRoleKeys.Floored)
        {
            if (string.Equals(candidate, role, StringComparison.OrdinalIgnoreCase))
            {
                canonicalRole = candidate;
                return true;
            }
        }

        canonicalRole = string.Empty;
        return false;
    }

    /// <summary>Resolves the tier and cEDH intent independently from the declared bracket and play experience.</summary>
    /// <param name="declaredBracket">The deck's declared tier, if present.</param>
    /// <param name="playExperience">The selected play experience, which can supply a fallback tier and cEDH intent.</param>
    /// <returns>The resolved tier, explicit cEDH intent, and whether a fallback label is needed.</returns>
    public static (int Tier, bool CedhIntent, bool WasFallback) ResolveBracket(int? declaredBracket, string playExperience)
    {
        ArgumentNullException.ThrowIfNull(playExperience);

        var mode = CutLabRoleAssigner.ResolveMode(playExperience);
        bool cedhIntent = mode == ManabaseMode.Cedh;
        if (declaredBracket is >= 1 and <= CommanderRuleset.CedhTierNumber)
        {
            return (declaredBracket.Value, cedhIntent, false);
        }

        return (ManabaseModeDefaults.GetFallbackTier(mode), cedhIntent, true);
    }

    /// <summary>Returns the default targeted-interaction floor for the mapped old-scale row.</summary>
    internal static int GetDefaultInteractionTargetedFloor(int oldBandRow)
    {
        return oldBandRow switch
        {
            2 => 4,
            3 => 5,
            4 => 7,
            _ => 9,
        };
    }

    internal static int GetDefaultInteractionMassFloor(int oldBandRow)
    {
        return oldBandRow switch
        {
            2 => 2,
            3 => 3,
            4 => 3,
            _ => 3,
        };
    }
}
