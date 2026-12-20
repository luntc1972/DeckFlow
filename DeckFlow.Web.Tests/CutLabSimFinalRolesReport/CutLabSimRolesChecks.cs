using System.Text.Json;
using DeckFlow.Core.CutLab;
using DeckFlow.Core.Manabase;
using DeckFlow.Web.Models.CutLab;
using DeckFlow.Web.Services.CutLab;
using static DeckFlow.Web.Tests.CutLabSimFinalRolesReport.CutLabSimRolesCapture;

namespace DeckFlow.Web.Tests.CutLabSimFinalRolesReport;

internal static class CutLabSimRolesChecks
{
    private static readonly string[] RequestKinds = ["role-edit", "captureA", "decide", "pageB", "whatif"];

    internal static CutLabSimRolesTrace[] SelectCaptureTraces(
        IReadOnlyList<CutLabSimRolesTrace> traces, IReadOnlyList<Request> requests, out int ignoredGroups)
    {
        ignoredGroups = 0;
        if (requests.Count == 0)
        {
            return [];
        }

        // Why: Allow small clock differences at the capture boundaries. Request assignment still checks exact windows.
        TimeSpan tolerance = TimeSpan.FromMilliseconds(250);
        DateTimeOffset start = requests.Min(request => request.StartedUtc) - tolerance;
        DateTimeOffset end = requests.Max(request => request.EndedUtc) + tolerance;
        List<CutLabSimRolesTrace> selected = [];
        foreach (var group in traces.GroupBy(trace => trace.RequestId))
        {
            if (group.Max(trace => trace.LoggedUtc) < start || group.Min(trace => trace.LoggedUtc) > end)
            {
                ignoredGroups++;
                continue;
            }

            selected.AddRange(group);
        }

        return selected.ToArray();
    }

    internal static Dictionary<int, List<CutLabSimRolesTrace>> GroupRequests(
        IReadOnlyList<CutLabSimRolesTrace> traces, IReadOnlyList<Request> requests, Action<string> fail)
    {
        Request[] ordered = requests.OrderBy(request => request.StartedUtc).ToArray();
        Dictionary<int, List<CutLabSimRolesTrace>> result = [];
        for (int i = 0; i < ordered.Length; i++)
        {
            Request request = ordered[i];
            if (i >= RequestKinds.Length || request.Step != i + 1 || request.Kind != RequestKinds[i]
                || request.Status != 200 || request.EndedUtc < request.StartedUtc
                || (i > 0 && ordered[i - 1].EndedUtc > request.StartedUtc))
            {
                fail($"Invalid request window or status for step {request.Step} ({request.Kind}).");
            }

            result.TryAdd(request.Step, []);
        }

        if (ordered.Length != RequestKinds.Length)
        {
            fail($"Expected five capture requests, found {ordered.Length}.");
        }

        HashSet<int> assigned = [];
        foreach (IGrouping<string, CutLabSimRolesTrace> group in traces.OrderBy(trace => trace.LoggedUtc)
            .GroupBy(trace => trace.RequestId))
        {
            DateTimeOffset first = group.First().LoggedUtc;
            DateTimeOffset last = group.Last().LoggedUtc;
            Request[] windows = ordered.Where(request => request.StartedUtc <= first && last <= request.EndedUtc).ToArray();
            if (group.Key == "none" || windows.Length != 1)
            {
                fail($"Trace request {group.Key} ({first:O} to {last:O}) does not belong to a single request window.");
                continue;
            }

            int step = windows[0].Step;
            if (!assigned.Add(step))
            {
                fail($"Step {step} contains more than one trace request ID.");
            }

            result[step].AddRange(group);
        }

        return result;
    }

    internal static Dictionary<CutLabSimRolesTrace, CutLabSimRolesTrace> IndexSpellSources(
        IReadOnlyList<CutLabSimRolesTrace> captureTraces, IReadOnlyList<CutLabSimRolesTrace> processTraces, Action<string> fail)
    {
        var inSpan = captureTraces.ToHashSet();
        var captureKeys = captureTraces.Select(trace => trace.CacheKey).ToHashSet(StringComparer.Ordinal);
        foreach (var group in captureTraces.GroupBy(trace => trace.CacheKey))
        {
            CutLabSimRolesTrace[] producers = group.Where(trace => trace.CacheHit is "miss" or "bypass").ToArray();
            if (producers.Length > 1 || (producers.Length == 1 && producers[0].Spells.Count == 0))
            {
                fail($"Cache key {group.Key} needs exactly one miss or bypass with spells; found {producers.Length} producers.");
            }
        }

        Dictionary<(string CacheKey, string ListFingerprint, string Mode, string Commanders, string Overrides), CutLabSimRolesTrace> lastMiss = [];
        Dictionary<CutLabSimRolesTrace, CutLabSimRolesTrace> sources = [];
        foreach (CutLabSimRolesTrace trace in processTraces.Where(trace => captureKeys.Contains(trace.CacheKey))
            .OrderBy(trace => trace.LoggedUtc))
        {
            if (trace.CacheHit == "miss")
            {
                lastMiss[SpellSourceKey(trace)] = trace;
            }
            else if (inSpan.Contains(trace))
            {
                if (trace.CacheHit is "hit" or "delta")
                {
                    if (!lastMiss.TryGetValue(SpellSourceKey(trace), out CutLabSimRolesTrace? source)
                        || source.Spells.Count == 0 || trace.Spells.Count != 0)
                    {
                        fail($"Cache key {trace.CacheKey} has a {trace.CacheHit} without a preceding cacheable spell source.");
                    }
                    else
                    {
                        sources[trace] = source;
                    }
                }
                else if (trace.CacheHit != "bypass")
                {
                    fail($"Cache key {trace.CacheKey} has unknown cache status '{trace.CacheHit}'.");
                }
            }
        }

        return sources;
    }

    private static (string CacheKey, string ListFingerprint, string Mode, string Commanders, string Overrides) SpellSourceKey(
        CutLabSimRolesTrace trace)
        // Why: The logged list key omits the override fingerprint included in the actual cache entry key.
        => (trace.CacheKey, trace.ListFingerprint, trace.Mode, trace.Commanders,
            CutLabRoleOverrideRules.Fingerprint(trace.Overrides?.Deserialize<CutLabRoleOverride[]>()));

    internal static bool OverridesEqual(JsonElement? actual, JsonElement? expected)
        => actual.HasValue == expected.HasValue
            && (!actual.HasValue || JsonElement.DeepEquals(actual.GetValueOrDefault(), expected.GetValueOrDefault()));

    internal static (RoleSource Source, bool OwnCapture) SelectRoleSource(
        string listFingerprint, string cardName, RoleSource a, RoleSource b)
    {
        if (listFingerprint == a.Fingerprint)
        {
            return (a, true);
        }

        if (listFingerprint == b.Fingerprint)
        {
            return (b, true);
        }

        return (b.WorkingNames.Contains(CutLabCardNames.Normalize(cardName)) ? b : a, false);
    }

    internal static string ClassifyParity(
        bool ownCapture, (PlanRole Roles, bool IsInteractionSpell) expected,
        (PlanRole Roles, bool IsInteractionSpell) actual,
        (PlanRole Roles, bool IsInteractionSpell) nearComboFlags)
    {
        if (expected == actual)
        {
            return "match";
        }

        return !ownCapture && ((expected.Roles ^ actual.Roles) & ~nearComboFlags.Roles) == 0
            && (expected.IsInteractionSpell == actual.IsInteractionSpell || nearComboFlags.IsInteractionSpell)
            ? "list-context drift"
            : "FAIL";
    }

    internal static void CheckCalls(
        CutLabSimRolesCapture capture, RoleSource a, RoleSource b,
        Dictionary<int, List<CutLabSimRolesTrace>> steps, Action<string> fail)
    {
        const string result = nameof(CutLabSimulationService.BuildSnapshotResult);
        const string snapshot = nameof(CutLabSimulationService.BuildSnapshot);
        const string delta = nameof(CutLabSimulationService.ComputeProposalDeltas);

        string cutName = CutLabCardNames.Normalize(capture.CutCard);
        if (a.State.Decisions.Count != 0 || b.State.Decisions.Count != 1
            || b.State.Decisions[0].Kind != CutLabDecisionKind.Accepted
            || CutLabCardNames.Normalize(b.State.Decisions[0].CardName) != cutName
            || a.Fingerprint == b.Fingerprint || b.WorkingNames.Contains(cutName))
        {
            fail("Capture A must be uncut and capture B must retain the accepted cut.");
        }

        JsonElement overrides = JsonSerializer.SerializeToElement(a.State.RoleOverrides);
        if (!OverridesEqual(JsonSerializer.SerializeToElement(b.State.RoleOverrides), overrides))
        {
            fail("Captures A and B disagree on final role overrides.");
        }

        if (!capture.RoleEdit.RequestBody.TryGetProperty("cutLabStateJson", out JsonElement preEditJson)
            || CutLabRoleOverrideRules.Fingerprint(CutLabStateSerializer.Deserialize(preEditJson.GetString()).RoleOverrides)
                == CutLabRoleOverrideRules.Fingerprint(a.State.RoleOverrides))
        {
            fail("The role edit must change the captured override fingerprint.");
        }

        string mode = capture.FlagState == "on" ? "final" : "legacy";
        foreach ((int step, List<CutLabSimRolesTrace> traces) in steps.Where(entry => entry.Key != 2))
        {
            foreach (CutLabSimRolesTrace trace in traces)
            {
                if (trace.Mode != mode || !OverridesEqual(trace.Overrides, overrides))
                {
                    fail($"Step {step} {trace.Operation}/{trace.ListRole} ({trace.CacheKey}) did not use {mode} mode and the captured overrides.");
                }
            }
        }

        IEnumerable<CutLabSimRolesTrace> At(int step) => steps.GetValueOrDefault(step) ?? [];
        void Expect(int step, string operation, string listRole, string? fingerprint, int count = 1)
        {
            int found = At(step).Count(trace => trace.Operation == operation && trace.ListRole == listRole
                && (fingerprint is null || trace.ListFingerprint == fingerprint));
            if (found != count)
            {
                fail($"Step {step} expected {count} {operation}/{listRole} trace(s) for {fingerprint ?? "the proposal after list"}; found {found}.");
            }
        }

        Expect(1, result, "single", a.Fingerprint, 2);
        Expect(3, result, "single", b.Fingerprint);
        Expect(4, result, "single", b.Fingerprint);

        // The fixture has zero or one decisions, and the accepted card is already out of
        // the working list. BuildQueue ranks every eligible card into a proposal round.
        bool HasProposal(RoleSource source)
        {
            int remaining = source.WorkingList.Sum(card => card.Quantity) - CutLabCutRoundEngine.TargetDeckSize;
            return remaining > 0 && source.WorkingList.Any(card => !card.IsLocked && !card.IsCommander && card.Quantity <= remaining);
        }

        foreach (int step in new[] { 1, 3, 4 })
        {
            RoleSource source = step == 1 ? a : b;
            bool expectProposal = HasProposal(source);
            Expect(step, delta, "before", source.Fingerprint, expectProposal ? 1 : 0);
            Expect(step, delta, "after", null, expectProposal ? 1 : 0);
        }

        // A baseline rebuild can leave a new snapshot or stamp in the page state.
        bool changedBaseline = a.State.BaselineSnapshot is null || a.State.BaselineRoleSource != b.State.BaselineRoleSource
            || !JsonElement.DeepEquals(JsonSerializer.SerializeToElement(a.State.BaselineSnapshot),
                JsonSerializer.SerializeToElement(b.State.BaselineSnapshot));
        if (changedBaseline)
        {
            Expect(4, result, "single", a.Fingerprint);
        }

        Swap swap = capture.WhatIfRequestBody;
        CutLabState swapState = CutLabStateSerializer.Deserialize(swap.CutLabStateJson);
        IReadOnlyList<CutLabPoolCard> before = CutLabWorkingList.Derive(swapState.Pool, swapState.Decisions, swapState.QuantityAdjustments);
        string beforeKey = CutLabResolvedCardCache.ComputePoolKey(before);
        if (beforeKey != b.Fingerprint || swapState.QuantityAdjustments.Count != 0
            || !OverridesEqual(JsonSerializer.SerializeToElement(swapState.RoleOverrides), overrides)
            || CutLabCardNames.Normalize(swap.CardIn) != cutName)
        {
            fail("The what-if request must start from capture B and swap the accepted cut back in with no quantity adjustments.");
        }

        CutLabPoolCard? cardIn = swapState.Pool.FirstOrDefault(card => string.Equals(card.Name, swap.CardIn, StringComparison.OrdinalIgnoreCase));
        if (cardIn is null || !before.Any(card => string.Equals(card.Name, swap.CardOut, StringComparison.OrdinalIgnoreCase)))
        {
            fail("The what-if request is missing cardIn in the pool or cardOut in the working list.");
            return;
        }

        CutLabPoolCard[] after = before
            .Where(card => !string.Equals(card.Name, swap.CardOut, StringComparison.OrdinalIgnoreCase))
            .Append(cardIn)
            .ToArray();
        string afterKey = CutLabResolvedCardCache.ComputePoolKey(after);
        CutLabSimRolesTrace[] whatIfTraces = At(5).ToArray();
        if (whatIfTraces.Length != 2 || whatIfTraces.Any(trace => trace.Operation != snapshot || trace.ListRole != "single")
            || whatIfTraces[0].ListFingerprint != beforeKey || whatIfTraces[1].ListFingerprint != afterKey)
        {
            fail($"Step 5 expected ordered {snapshot}/single traces for before {beforeKey} and after {afterKey}; found "
                + $"[{string.Join(", ", whatIfTraces.Select(trace => $"{trace.Operation}/{trace.ListRole} {trace.ListFingerprint}"))}].");
        }
    }
}
