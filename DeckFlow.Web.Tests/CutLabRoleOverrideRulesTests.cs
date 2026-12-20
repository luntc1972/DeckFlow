using DeckFlow.Core.CutLab;
using DeckFlow.Web.Models.CutLab;
using DeckFlow.Web.Services.CutLab;
using Xunit;

namespace DeckFlow.Web.Tests;

public sealed class CutLabRoleOverrideRulesTests
{
    /// <summary>Unsanitized names do not prevent lookup of real card overrides.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void BuildLookup_InvalidNameAndValidOverride_ReturnsOnlyValidOverride(string? invalidName)
    {
        var valid = new CutLabRoleOverride { Name = "Arcane Signet", Added = ["ramp"] };

        var lookup = CutLabRoleOverrideRules.BuildLookup(
            [new CutLabRoleOverride { Name = invalidName! }, valid]);

        var entry = Assert.Single(lookup);
        Assert.Equal(CutLabCardNames.Normalize(valid.Name), entry.Key);
        Assert.Same(valid, entry.Value);
    }

    [Theory]
    [InlineData("enablers", false, false)]
    [InlineData("enablers", true, true)]
    [InlineData("recursion", false, true)]
    [InlineData("recursion", true, true)]
    [InlineData("other", false, true)]
    [InlineData("unknown", false, true)]
    public void IsApplicable_RoleAndActiveFamilies_PreservesDeckApplicability(string roleKey, bool active, bool expected)
    {
        IReadOnlyList<string> families = active ? ["lifegain"] : [];

        Assert.Equal(expected, CutLabRoleKeys.IsApplicable(roleKey, families));
    }

    [Fact]
    public void ApplyToRoles_BaseHasBoth_EditKeepsBoth()
    {
        Assert.Equal(["draw", "interaction-targeted", "interaction-mass"], CutLabRoleOverrideRules.ApplyToRoles(
            ["interaction-targeted", "interaction-mass"], new CutLabRoleOverride { Added = ["draw"] }));
    }

    [Theory]
    [InlineData("interaction-targeted", "interaction-mass")]
    [InlineData("interaction-mass", "interaction-targeted")]
    public void ApplyToRoles_BaseHasOne_UserAddsOther_SwapsAsToday(string handRole, string addedRole)
    {
        Assert.Equal([addedRole], CutLabRoleOverrideRules.ApplyToRoles(
            [handRole], new CutLabRoleOverride { Added = [addedRole] }));
    }

    [Theory]
    [InlineData("interaction-targeted", "interaction-mass")]
    [InlineData("interaction-mass", "interaction-targeted")]
    public void RoundTrip_SingleRoleBase_AddThenRemoveOther_MatchesToday(string handRole, string addedRole)
    {
        CutLabState state = new() { Pool = Pool() };
        Assert.True(CutLabRoleOverrideEditor.TryApplyEdit(
            state, "Card", addedRole, CutLabRoleOverrideOperation.Add, out CutLabState added, out _));
        CutLabRoleOverride addedOverride = Assert.Single(added.RoleOverrides);
        Assert.Equal([addedRole], addedOverride.Added);
        Assert.Equal([handRole], addedOverride.Removed);
        Assert.Equal([addedRole], CutLabRoleOverrideRules.ApplyToRoles([handRole], addedOverride));

        Assert.True(CutLabRoleOverrideEditor.TryApplyEdit(
            added, "Card", addedRole, CutLabRoleOverrideOperation.Remove, out CutLabState removed, out _));
        CutLabRoleOverride removedOverride = Assert.Single(removed.RoleOverrides);
        Assert.Empty(removedOverride.Added);
        Assert.Equal(["interaction-targeted", "interaction-mass"], removedOverride.Removed);
        Assert.Equal(["other"], CutLabRoleOverrideRules.ApplyToRoles([handRole], removedOverride));
    }

    [Fact]
    public void TryApplyEdit_BaseHasBoth_ReAddMass_AppliesLegacySwap()
    {
        IReadOnlyList<string> baseRoles = ["interaction-targeted", "interaction-mass"];
        CutLabState state = new() { Pool = Pool() };
        Assert.True(CutLabRoleOverrideEditor.TryApplyEdit(
            state, "Card", "interaction-mass", CutLabRoleOverrideOperation.Remove, out CutLabState removed, out _));
        Assert.Equal(["interaction-targeted"], CutLabRoleOverrideRules.ApplyToRoles(
            baseRoles, Assert.Single(removed.RoleOverrides)));

        Assert.True(CutLabRoleOverrideEditor.TryApplyEdit(
            removed, "Card", "interaction-mass", CutLabRoleOverrideOperation.Add, out CutLabState reAdded, out _));
        CutLabRoleOverride reAddedOverride = Assert.Single(reAdded.RoleOverrides);
        Assert.Equal(["interaction-mass"], reAddedOverride.Added);
        Assert.Equal(["interaction-targeted"], reAddedOverride.Removed);
        Assert.Equal(["interaction-mass"], CutLabRoleOverrideRules.ApplyToRoles(baseRoles, reAddedOverride));
    }

    [Fact]
    public void RoleOverrideSanitize_NormalizedDuplicatePoolNames_PreservesLastCardSpelling()
    {
        var result = CutLabRoleOverrideRules.Sanitize(
            [new CutLabRoleOverride { Name = "Card's Name", Added = ["draw"] }],
            [new() { Name = "Card's Name", IsCommander = true }, new() { Name = "CARD S NAME" }], []);

        Assert.Equal("CARD S NAME", Assert.Single(result).Name);
    }

    [Fact]
    public void FloorlessRegistry_Keys_AreDisjointFromFloorKeysAndResidual()
    {
        string[] keys = CutLabRoleKeys.FloorlessRegistry.Select(entry => entry.Key).ToArray();

        Assert.Empty(keys.Intersect(CutLabFloorRules.RoleKeys, StringComparer.OrdinalIgnoreCase));
        Assert.DoesNotContain(CutLabRoleKeys.Residual, keys, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(keys.Length, keys.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void FloorlessRegistry_Entries_HaveDistinctLabelsUsedByAssigner()
    {
        foreach (var entry in CutLabRoleKeys.FloorlessRegistry)
        {
            Assert.False(string.IsNullOrWhiteSpace(entry.Label));
            Assert.NotEqual(entry.Key, entry.Label);
            Assert.Equal(entry.Label, CutLabRoleAssigner.DisplayLabelFor(entry.Key));
        }
    }

    [Fact]
    public void FloorlessRegistry_Keys_PreserveLiteralOrder()
    {
        Assert.Equal(new[] { "recursion", "stax", "enablers" }, CutLabRoleKeys.FloorlessRegistry.Select(entry => entry.Key));
        Assert.Equal(CutLabRoleKeys.FloorlessRegistry.Select(entry => entry.Key), CutLabRoleKeys.Floorless);
    }

    [Theory]
    [InlineData("recursion", "Recursion")]
    [InlineData("stax", "Stax")]
    [InlineData("enablers", "Enablers")]
    public void FloorlessRegistry_KnownRole_PreservesLiteralLabel(string key, string label)
    {
        Assert.Equal(label, Assert.Single(CutLabRoleKeys.FloorlessRegistry, entry => entry.Key == key).Label);
        Assert.Equal(label, CutLabRoleAssigner.DisplayLabelFor(key));
    }

    [Fact]
    public void RoleKeys_FloorRoles_PreserveLiteralOrder()
    {
        Assert.Equal(new[] { "lands", "ramp", "draw", "interaction-targeted", "interaction-mass",
            "protection", "engines", "payoffs", "wincons", "tutor" }, CutLabFloorRules.RoleKeys);
    }

    [Fact]
    public void RoleKeys_DisplayAndCanonicalOrder_PreserveExistingOrderAndSingleFloorlessSet()
    {
        Assert.Equal(CutLabFloorRules.RoleKeys.Concat(CutLabRoleKeys.Floorless).Append("other"), CutLabRoleKeys.Display);
        Assert.Equal(new[] { "lands", "ramp", "draw", "tutor", "interaction-targeted", "interaction-mass", "protection", "engines", "payoffs", "wincons", "other" },
            CutLabRoleOverrideRules.CanonicalOrder.Where(key => !CutLabRoleKeys.Floorless.Contains(key)));
        Assert.Equal(CutLabRoleKeys.Floorless, CutLabRoleOverrideRules.CanonicalOrder.Skip(CutLabFloorRules.RoleKeys.Count).SkipLast(1));
        foreach (string key in CutLabRoleKeys.Display)
        {
            Assert.NotEqual(key, CutLabRoleAssigner.DisplayLabelFor(key));
        }
    }

    [Fact]
    public void Sanitize_RecursionOverride_PreservesLoadAndFingerprint()
    {
        var state = new CutLabState
        {
            Pool = Pool(),
            RoleOverrides = [new CutLabRoleOverride { Name = "Card", Added = ["recursion", "unknown"] }],
        };
        var sanitized = CutLabRoleOverrideRules.Sanitize(state);
        Assert.Equal(["recursion"], Assert.Single(sanitized.RoleOverrides!).Added);
        Assert.Equal(CutLabRoleOverrideRules.Fingerprint(state.RoleOverrides), CutLabRoleOverrideRules.Fingerprint(sanitized.RoleOverrides));
        Assert.NotEqual(CutLabRoleOverrideRules.Fingerprint([]), CutLabRoleOverrideRules.Fingerprint(sanitized.RoleOverrides));
        Assert.Contains("recursion", CutLabRoleOverrideRules.EditableRoleKeys);
        Assert.DoesNotContain("lands", CutLabRoleOverrideRules.EditableRoleKeys);
        Assert.DoesNotContain("other", CutLabRoleOverrideRules.EditableRoleKeys);
    }

    [Fact]
    public void Sanitize_StaxOverride_PreservesLoadAndFingerprint()
    {
        var state = new CutLabState
        {
            Pool = Pool(),
            RoleOverrides = [new CutLabRoleOverride { Name = "Card", Added = ["stax", "unknown"] }],
        };
        var sanitized = CutLabRoleOverrideRules.Sanitize(state);
        Assert.Equal(["stax"], Assert.Single(sanitized.RoleOverrides!).Added);
        Assert.Equal(CutLabRoleOverrideRules.Fingerprint(state.RoleOverrides), CutLabRoleOverrideRules.Fingerprint(sanitized.RoleOverrides));
        Assert.NotEqual(CutLabRoleOverrideRules.Fingerprint([]), CutLabRoleOverrideRules.Fingerprint(sanitized.RoleOverrides));
        Assert.Contains("stax", CutLabRoleOverrideRules.EditableRoleKeys);
        Assert.DoesNotContain("lands", CutLabRoleOverrideRules.EditableRoleKeys);
        Assert.DoesNotContain("other", CutLabRoleOverrideRules.EditableRoleKeys);
    }

    [Fact]
    public void Deserialize_RecursionOverride_PreservesNormalizedSavedOverride()
    {
        var saved = new CutLabState
        {
            Pool = Pool(),
            RoleOverrides = [new CutLabRoleOverride { Name = "Card", Added = ["recursion", "unknown"] }],
        };

        var loaded = CutLabStateSerializer.Deserialize(CutLabStateSerializer.Serialize(saved));

        var roleOverride = Assert.Single(loaded.RoleOverrides!);
        Assert.Equal("Card", roleOverride.Name);
        Assert.Equal(["recursion"], roleOverride.Added);
    }

    [Fact]
    public void Deserialize_StaxOverride_PreservesNormalizedSavedOverride()
    {
        var saved = new CutLabState
        {
            Pool = Pool(),
            RoleOverrides = [new CutLabRoleOverride { Name = "Card", Added = ["stax", "unknown"] }],
        };

        var loaded = CutLabStateSerializer.Deserialize(CutLabStateSerializer.Serialize(saved));

        var roleOverride = Assert.Single(loaded.RoleOverrides!);
        Assert.Equal("Card", roleOverride.Name);
        Assert.Equal(["stax"], roleOverride.Added);
    }

    [Fact]
    public void Fingerprint_ExistingRoles_PreservesLiteralSavedValue()
    {
        CutLabRoleOverride[] overrides =
        [
            new() { Name = "Card", Added = ["tutor", "draw"], Removed = ["wincons", "ramp"] },
        ];

        Assert.Equal("card:draw,tutor:ramp,wincons", CutLabRoleOverrideRules.Fingerprint(overrides));
    }

    [Fact]
    public void RoleOverrideSanitize_ExcessInput_IgnoresEntriesAfterCap()
    {
        var overrides = Enumerable.Range(0, 5000)
            .Select(index => new CutLabRoleOverride { Name = "Card", Added = [index < CutLabRoleOverrideRules.MaxRoleOverrides ? "draw" : "tutor"] })
            .ToArray();

        var result = CutLabRoleOverrideRules.Sanitize(overrides, Pool(), []);

        Assert.True(result.Count <= CutLabRoleOverrideRules.MaxRoleOverrides);
        Assert.Equal(["draw"], Assert.Single(result).Added);
    }

    [Fact]
    public void RoleOverrideSanitize_DuplicatePoolNames_UsesLastCard()
    {
        var result = CutLabRoleOverrideRules.Sanitize(
            [new CutLabRoleOverride { Name = "Card", Added = ["draw"] }],
            [new() { Name = "CARD", IsCommander = true }, new() { Name = "Card" }], []);

        Assert.Equal("Card", Assert.Single(result).Name);
    }

    [Fact]
    public void RoleOverrideSanitize_NullList_ReturnsEmpty()
    {
        Assert.Empty(CutLabRoleOverrideRules.Sanitize(null, Pool(), []));
    }

    [Fact]
    public void RoleOverrideSanitize_BlankNameDropped_AbsentCardKept()
    {
        IReadOnlyList<CutLabRoleOverride> result = CutLabRoleOverrideRules.Sanitize(
            [new CutLabRoleOverride { Name = " " }, new CutLabRoleOverride { Name = "Missing", Added = ["draw"] }], Pool(), []);

        Assert.Equal("Missing", Assert.Single(result).Name);
    }

    [Fact]
    public void RoleOverrideSanitize_Commander_DropsEntry()
    {
        Assert.Empty(CutLabRoleOverrideRules.Sanitize([new CutLabRoleOverride { Name = "Commander", Added = ["draw"] }], Pool(), []));
    }

    [Fact]
    public void RoleOverrideSanitize_InvalidAndDuplicateKeys_Canonicalizes()
    {
        IReadOnlyList<CutLabRoleOverride> result = CutLabRoleOverrideRules.Sanitize(
            [new CutLabRoleOverride { Name = "Card", Added = ["DRAW", "draw", "lands", "other", "unknown"] }], Pool(), []);

        Assert.Equal(["draw"], Assert.Single(result).Added);
    }

    [Fact]
    public void RoleOverrideSanitize_KeyInAddedAndRemoved_DropsFromBoth()
    {
        IReadOnlyList<CutLabRoleOverride> result = CutLabRoleOverrideRules.Sanitize(
            [new CutLabRoleOverride { Name = "Card", Added = ["draw"], Removed = ["draw"] }], Pool(), []);

        Assert.Empty(result);
    }

    [Fact]
    public void RoleOverrideSanitize_BothInteractionKeys_DropsBoth()
    {
        IReadOnlyList<CutLabRoleOverride> result = CutLabRoleOverrideRules.Sanitize(
            [new CutLabRoleOverride { Name = "Card", Added = ["interaction-targeted", "interaction-mass"] }], Pool(), []);

        Assert.Empty(result);
    }

    [Fact]
    public void RoleOverrideSanitize_RampOnLand_DropsRamp()
    {
        Assert.Empty(CutLabRoleOverrideRules.Sanitize(
            [new CutLabRoleOverride { Name = "Land", Added = ["ramp"] }], Pool(), []));
    }

    [Fact]
    public void RoleOverrideSanitize_EmptyEntry_DropsEntry()
    {
        Assert.Empty(CutLabRoleOverrideRules.Sanitize([new CutLabRoleOverride { Name = "Card" }], Pool(), []));
    }

    [Fact]
    public void RoleOverrideSanitize_DuplicateName_KeepsLastOccurrencePosition()
    {
        IReadOnlyList<CutLabRoleOverride> result = CutLabRoleOverrideRules.Sanitize(
            [new CutLabRoleOverride { Name = "Card", Added = ["draw"] }, new CutLabRoleOverride { Name = "Other", Added = ["ramp"] }, new CutLabRoleOverride { Name = "Card", Added = ["tutor"] }],
            [new CutLabPoolCard { Name = "Card" }, new CutLabPoolCard { Name = "Other" }], []);

        Assert.Equal(["Other", "Card"], result.Select(item => item.Name));
        Assert.Equal(["tutor"], result[1].Added);
    }

    [Fact]
    public void RoleOverrideApplyToRoles_NullOverride_ReturnsSameInstance()
    {
        IReadOnlyList<string> roles = ["draw"];

        Assert.Same(roles, CutLabRoleOverrideRules.ApplyToRoles(roles, null));
    }

    [Fact]
    public void RoleOverrideApplyToRoles_RemovingOnlyRole_ReturnsOther()
    {
        Assert.Equal(["other"], CutLabRoleOverrideRules.ApplyToRoles(["ramp"], new CutLabRoleOverride { Removed = ["ramp"] }));
    }

    [Fact]
    public void RoleOverrideApplyToRoles_LandCannotBeChanged()
    {
        Assert.Equal(["lands"], CutLabRoleOverrideRules.ApplyToRoles(["lands"], new CutLabRoleOverride { Added = ["ramp", "lands"], Removed = ["lands"] }));
    }

    [Fact]
    public void RoleOverrideApplyToRoles_AddedInteractionWins()
    {
        Assert.Equal(["interaction-mass"], CutLabRoleOverrideRules.ApplyToRoles(
            ["interaction-targeted"], new CutLabRoleOverride { Added = ["interaction-mass"] }));
    }

    [Fact]
    public void RoleOverrideApplyToRoles_UsesAssignRolesOrder()
    {
        Assert.Equal(["ramp", "draw", "tutor", "wincons"], CutLabRoleOverrideRules.ApplyToRoles(
            ["wincons", "tutor", "draw"], new CutLabRoleOverride { Added = ["ramp"] }));
    }

    [Theory]
    [InlineData(CutLabRoleOverrideOperation.Unspecified, "draw", CutLabMessages.RoleOverrideRefusedMessage)]
    [InlineData(CutLabRoleOverrideOperation.Add, "lands", CutLabMessages.RoleOverrideLandsLockedMessage)]
    [InlineData(CutLabRoleOverrideOperation.Add, "other", CutLabMessages.RoleOverrideRefusedMessage)]
    public void RoleOverrideTryApplyEdit_InvalidOperationOrRole_Refuses(CutLabRoleOverrideOperation operation, string role, string expected)
    {
        bool changed = CutLabRoleOverrideEditor.TryApplyEdit(new CutLabState { Pool = Pool() }, "Card", role, operation, out CutLabState updated, out string? error);

        Assert.False(changed);
        Assert.Equal(expected, error);
        Assert.Empty(updated.RoleOverrides);
    }

    [Fact]
    public void RoleOverrideTryApplyEdit_UnknownCard_Refuses()
    {
        AssertRefusal(new CutLabState { Pool = Pool() }, "Missing", "draw", CutLabRoleOverrideOperation.Add, CutLabMessages.RoleOverrideCardNotInPoolMessage);
    }

    [Fact]
    public void RoleOverrideTryApplyEdit_Commander_Refuses()
    {
        AssertRefusal(new CutLabState { Pool = Pool() }, "Commander", "draw", CutLabRoleOverrideOperation.Add, CutLabMessages.RoleOverrideCommanderMessage);
    }

    [Fact]
    public void RoleOverrideTryApplyEdit_RampOnLand_Refuses()
    {
        AssertRefusal(new CutLabState { Pool = Pool() }, "Land", "ramp", CutLabRoleOverrideOperation.Add, CutLabMessages.RoleOverrideRampOnLandMessage);
    }

    [Fact]
    public void RoleOverrideTryApplyEdit_AddInteraction_ExchangesCounterpart()
    {
        CutLabState state = new() { Pool = Pool(), RoleOverrides = [new CutLabRoleOverride { Name = "Card", Added = ["interaction-targeted"] }] };

        bool changed = CutLabRoleOverrideEditor.TryApplyEdit(state, "Card", "interaction-mass", CutLabRoleOverrideOperation.Add, out CutLabState updated, out _);

        CutLabRoleOverride roleOverride = Assert.Single(updated.RoleOverrides);
        Assert.True(changed);
        Assert.Equal(["interaction-mass"], roleOverride.Added);
        Assert.Equal(["interaction-targeted"], roleOverride.Removed);
    }

    [Fact]
    public void RoleOverrideTryApplyEdit_Reset_RemovesEntry()
    {
        CutLabState state = new() { Pool = Pool(), RoleOverrides = [new CutLabRoleOverride { Name = "Card", Added = ["draw"] }] };

        Assert.True(CutLabRoleOverrideEditor.TryApplyEdit(state, "Card", "", CutLabRoleOverrideOperation.Reset, out CutLabState updated, out _));
        Assert.Empty(updated.RoleOverrides);
    }

    [Fact]
    public void RoleOverrideTryApplyEdit_ChangedEdit_NullsBaselines()
    {
        CutLabState state = new()
        {
            Pool = Pool(),
            BaselineSnapshot = new(),
            BaselineActualLands = 1,
            BaselineTargetLands = 2,
            BaselineRoleSource = "old",
        };

        Assert.True(CutLabRoleOverrideEditor.TryApplyEdit(state, "Card", "draw", CutLabRoleOverrideOperation.Add, out CutLabState updated, out _));
        Assert.Null(updated.BaselineSnapshot);
        Assert.Null(updated.BaselineActualLands);
        Assert.Null(updated.BaselineTargetLands);
        Assert.Null(updated.BaselineRoleSource);
    }

    [Fact]
    public void RoleOverrideTryApplyEdit_NoChange_ReturnsSameState()
    {
        CutLabState state = new() { Pool = Pool(), RoleOverrides = [new CutLabRoleOverride { Name = "Card", Added = ["draw"] }] };

        Assert.True(CutLabRoleOverrideEditor.TryApplyEdit(state, "Card", "draw", CutLabRoleOverrideOperation.Add, out CutLabState updated, out _));
        Assert.Same(state, updated);
    }

    [Fact]
    public void RoleOverrideFingerprint_PermutedInputs_AreEqual()
    {
        Assert.Equal(CutLabRoleOverrideRules.Fingerprint([new CutLabRoleOverride { Name = "Card", Added = ["draw", "ramp"] }]), CutLabRoleOverrideRules.Fingerprint([new CutLabRoleOverride { Name = "card", Added = ["ramp", "draw"] }]));
    }

    [Theory]
    [InlineData(CutLabRoleOverrideOperation.Add)]
    [InlineData(CutLabRoleOverrideOperation.Remove)]
    public void RoleOverrideTryApplyEdit_AtCapNewCard_RefusesWithLimitMessage(CutLabRoleOverrideOperation operation)
    {
        CutLabState state = AtCapState();

        AssertRefusal(state, "Card 201", "draw", operation, "Role edits are limited to 200 cards.");
    }

    [Fact]
    public void RoleOverrideTryApplyEdit_AtCapExistingCard_Applies()
    {
        CutLabState state = AtCapState();

        Assert.True(CutLabRoleOverrideEditor.TryApplyEdit(state, "Card 1", "tutor", CutLabRoleOverrideOperation.Add, out CutLabState updated, out string? error));
        Assert.Null(error);
        Assert.Contains("tutor", CutLabRoleOverrideRules.Find(updated.RoleOverrides, "Card 1")!.Added);
        Assert.Equal(200, updated.RoleOverrides.Count);
        Assert.True(CutLabRoleOverrideEditor.TryApplyEdit(updated, "Card 1", "", CutLabRoleOverrideOperation.Reset, out CutLabState reset, out error));
        Assert.Null(error);
        Assert.Equal(199, reset.RoleOverrides.Count);
        Assert.Null(CutLabRoleOverrideRules.Find(reset.RoleOverrides, "Card 1"));
    }

    [Fact]
    public void RoleOverrideTryApplyEdit_RepeatedAdd_KeepsStateAndBaseline()
    {
        CutLabState state = new()
        {
            Pool = [new CutLabPoolCard { Name = "A" }, new CutLabPoolCard { Name = "B" }],
            RoleOverrides = [new CutLabRoleOverride { Name = "A", Added = ["draw"] }, new CutLabRoleOverride { Name = "B", Added = ["ramp"] }],
            BaselineSnapshot = new CutLabMetricSnapshot(),
            BaselineActualLands = 1,
            BaselineTargetLands = 2
        };

        Assert.True(CutLabRoleOverrideEditor.TryApplyEdit(state, "A", "draw", CutLabRoleOverrideOperation.Add, out CutLabState updated, out string? error));
        Assert.Null(error);
        Assert.Same(state, updated);
        Assert.Same(state.BaselineSnapshot, updated.BaselineSnapshot);
        Assert.Equal(state.BaselineActualLands, updated.BaselineActualLands);
        Assert.Equal(state.BaselineTargetLands, updated.BaselineTargetLands);
    }

    [Fact]
    public void RoleOverrideTryApplyEdit_RepeatedRemove_KeepsStateAndBaseline()
    {
        CutLabState state = new()
        {
            Pool = [new CutLabPoolCard { Name = "A" }, new CutLabPoolCard { Name = "B" }],
            RoleOverrides = [new CutLabRoleOverride { Name = "A", Removed = ["tutor"] }, new CutLabRoleOverride { Name = "B", Added = ["ramp"] }],
            BaselineSnapshot = new CutLabMetricSnapshot(),
            BaselineActualLands = 1,
            BaselineTargetLands = 2
        };

        Assert.True(CutLabRoleOverrideEditor.TryApplyEdit(state, "A", "tutor", CutLabRoleOverrideOperation.Remove, out CutLabState updated, out string? error));
        Assert.Null(error);
        Assert.Same(state, updated);
        Assert.Same(state.BaselineSnapshot, updated.BaselineSnapshot);
        Assert.Equal(state.BaselineActualLands, updated.BaselineActualLands);
        Assert.Equal(state.BaselineTargetLands, updated.BaselineTargetLands);
    }

    [Fact]
    public void RoleOverrideSanitize_AbsentCard_CanonicalizesKeys()
    {
        IReadOnlyList<CutLabRoleOverride> result = CutLabRoleOverrideRules.Sanitize(
            [new CutLabRoleOverride { Name = " Missing ", Added = ["Draw", "lands", "bogus", "other", "tutor", "interaction-targeted", "interaction-mass"], Removed = ["tutor"] }], Pool(), []);

        CutLabRoleOverride entry = Assert.Single(result);
        Assert.Equal("Missing", entry.Name);
        Assert.Equal(["draw"], entry.Added);
        Assert.Empty(entry.Removed);
    }

    [Fact]
    public void RoleOverrideSanitize_AbsentCardOnlyInvalidKeys_DropsEntry()
    {
        Assert.Empty(CutLabRoleOverrideRules.Sanitize(
            [new CutLabRoleOverride { Name = "Missing", Added = ["lands", "other", "bogus"] }], Pool(), []));
    }

    [Fact]
    public void RoleOverrideSanitize_AbsentCommanderName_DropsEntry()
    {
        Assert.Empty(CutLabRoleOverrideRules.Sanitize(
            [new CutLabRoleOverride { Name = "Missing", Added = ["draw"] }], Pool(), ["missing"]));
    }

    [Fact]
    public void RoleOverrideSanitize_CardLeavesAndReturns_KeepsKeys()
    {
        IReadOnlyList<CutLabRoleOverride> initial = CutLabRoleOverrideRules.Sanitize(
            [new CutLabRoleOverride { Name = "Card", Added = ["draw"], Removed = ["tutor"] }], Pool(), []);
        IReadOnlyList<CutLabRoleOverride> absent = CutLabRoleOverrideRules.Sanitize(initial, [], []);
        CutLabRoleOverride retained = Assert.Single(absent);
        Assert.Equal("Card", retained.Name);
        Assert.Equal(["draw"], retained.Added);
        Assert.Equal(["tutor"], retained.Removed);

        CutLabRoleOverride restored = Assert.Single(CutLabRoleOverrideRules.Sanitize(absent, Pool(), []));
        Assert.Equal(retained.Name, restored.Name);
        Assert.Equal(retained.Added, restored.Added);
        Assert.Equal(retained.Removed, restored.Removed);
    }

    [Fact]
    public void RoleOverrideSanitize_AbsentLandReturns_ReappliesRampRule()
    {
        IReadOnlyList<CutLabRoleOverride> absent = CutLabRoleOverrideRules.Sanitize(
            [new CutLabRoleOverride { Name = "Land", Added = ["ramp", "draw"] }], [], []);
        Assert.Equal(["ramp", "draw"], Assert.Single(absent).Added);

        CutLabRoleOverride restored = Assert.Single(CutLabRoleOverrideRules.Sanitize(absent, Pool(), []));
        Assert.Equal(["draw"], restored.Added);
    }

    private static CutLabState AtCapState()
        => new()
        {
            Pool = Enumerable.Range(1, 201).Select(index => new CutLabPoolCard { Name = $"Card {index}" }).ToArray(),
            RoleOverrides = Enumerable.Range(1, 200).Select(index => new CutLabRoleOverride { Name = $"Card {index}", Added = ["draw"] }).ToArray()
        };

    private static IReadOnlyList<CutLabPoolCard> Pool()
        => [new CutLabPoolCard { Name = "Card" }, new CutLabPoolCard { Name = "Land", TypeLine = "Basic Land — Forest" }, new CutLabPoolCard { Name = "Commander", IsCommander = true }];

    private static void AssertRefusal(CutLabState state, string cardName, string role, CutLabRoleOverrideOperation operation, string expected)
    {
        Assert.False(CutLabRoleOverrideEditor.TryApplyEdit(state, cardName, role, operation, out CutLabState updated, out string? error));
        Assert.Same(state, updated);
        Assert.Equal(expected, error);
    }
}
