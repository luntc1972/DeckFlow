using System.IO.Compression;
using System.Text;
using System.Text.Json;
using DeckFlow.Core.Manabase;
using DeckFlow.Web.Services.CutLab;
using Xunit;
using Xunit.Abstractions;
using static DeckFlow.Web.Tests.CutLabSimFinalRolesReport.CutLabSimRolesCapture;
using CutLabSimRolesCapture = DeckFlow.Web.Tests.CutLabSimFinalRolesReport.CutLabSimRolesCapture;
using CutLabSimRolesChecks = DeckFlow.Web.Tests.CutLabSimFinalRolesReport.CutLabSimRolesChecks;
using CutLabSimRolesTrace = DeckFlow.Web.Tests.CutLabSimFinalRolesReport.CutLabSimRolesTrace;

namespace DeckFlow.Web.Tests;

public sealed class CutLabSimFinalRolesReportTests(ITestOutputHelper output)
{
    private static readonly JsonSerializerOptions CaptureJson = new(JsonSerializerDefaults.Web)
    {
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
    };

    [CutLabMeasurementFact]
    public void Report_OptInCaptures_VerifiesFinalRoles()
    {
        string? manifestPath = Environment.GetEnvironmentVariable("CUTLAB_SIM_ROLES_CAPTURE");
        if (string.IsNullOrWhiteSpace(manifestPath))
        {
            output.WriteLine("Skipped: CUTLAB_SIM_ROLES_CAPTURE is unset.");
            return;
        }

        Manifest manifest = ReadJson<Manifest>(manifestPath);
        string manifestDirectory = Path.GetDirectoryName(Path.GetFullPath(manifestPath))!;
        List<string> failures = [];
        StringBuilder parity = new();
        StringBuilder changes = new();
        List<DeckRun> decks = [];
        foreach (DeckFiles files in manifest.Decks)
        {
            if (files.Deck is not ("niv" or "sarahjane") || decks.Any(deck => deck.Name == files.Deck))
            {
                failures.Add($"Invalid or duplicate deck '{files.Deck}'.");
                continue;
            }

            decks.Add(new DeckRun(files.Deck,
                ReadProcess(files.Deck, "off", Path.GetFullPath(files.Off, manifestDirectory), failures),
                ReadProcess(files.Deck, "on", Path.GetFullPath(files.On, manifestDirectory), failures)));
        }

        if (decks.Count == 0)
        {
            failures.Add("Manifest contains no deck captures.");
        }

        HashSet<string> missingTypes = decks.Where(deck => deck.On is not null)
            .SelectMany(deck => deck.On!.A.Rows.Values.Concat(deck.On.B.Rows.Values))
            .Where(row => string.IsNullOrWhiteSpace(row.TypeLine))
            .Select(row => CutLabCardNames.Normalize(row.Name))
            .ToHashSet(CutLabCardNames.Comparer);
        Dictionary<string, string> oracleTypes = new(CutLabCardNames.Comparer);
        if (missingTypes.Count > 0)
        {
            try
            {
                LoadOracleTypes(ResolveOraclePath(manifest.OracleCards, manifestDirectory), missingTypes, oracleTypes);
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
            {
                failures.Add($"Could not read oracle card types: {ex.Message}");
            }
        }

        foreach (DeckRun deck in decks)
        {
            if (deck.On is null)
            {
                continue;
            }

            CheckParity(deck.Name, deck.On, oracleTypes, parity, failures);
            if (deck.Off is not null)
            {
                CompareFlags(deck.Name, deck.Off, deck.On, oracleTypes, changes, failures);
            }
        }

        StringBuilder report = new("# Cut Lab simulator final roles acceptance\n\n");
        report.AppendLine("## Trace scope").AppendLine();
        foreach (DeckRun deck in decks)
        {
            if (deck.Off is { } off)
            {
                report.AppendLine($"- [{deck.Name}/off] out-of-span groups ignored: {off.IgnoredGroups}");
            }

            if (deck.On is { } on)
            {
                report.AppendLine($"- [{deck.Name}/on] out-of-span groups ignored: {on.IgnoredGroups}");
            }
        }

        report.AppendLine().AppendLine("## Flag-on parity").AppendLine()
            .AppendLine("| Deck | Step | Simulation call | List fingerprint | Card | Capture | Expected | Traced | Result |")
            .AppendLine("| --- | --- | --- | --- | --- | --- | --- | --- | --- |")
            .Append(parity).AppendLine()
            .AppendLine("## Flag-off to flag-on changes").AppendLine()
            .AppendLine("| Deck | Step | Simulation call | List fingerprint | Card | Flag off | Flag on | Displayed role keys explaining the change |")
            .AppendLine("| --- | --- | --- | --- | --- | --- | --- | --- |")
            .Append(changes);
        if (failures.Count > 0)
        {
            report.AppendLine().AppendLine("## Failures").AppendLine();
            foreach (string failure in failures)
            {
                report.Append("- ").AppendLine(failure);
            }
        }

        string markdown = report.ToString();
        output.WriteLine(markdown);
        try
        {
            string outPath = Path.GetFullPath(manifest.OutMarkdown, manifestDirectory);
            Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
            File.WriteAllText(outPath, markdown);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            failures.Add($"Could not write report: {ex.Message}");
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    private static ProcessRun? ReadProcess(string deck, string flagState, string path, List<string> failures)
    {
        void Fail(string message) => failures.Add($"[{deck}/{flagState}] {message}");

        try
        {
            CutLabSimRolesCapture capture = ReadJson<CutLabSimRolesCapture>(path);
            if (capture.Deck != deck || capture.FlagState != flagState)
            {
                Fail($"Expected capture {deck}/{flagState}, found {capture.Deck}/{capture.FlagState}.");
            }

            RoleSource a = RoleSource.FromPage(capture.Captures.Single(page => page.Capture == "A"));
            RoleSource b = RoleSource.FromPage(capture.Captures.Single(page => page.Capture == "B"));
            List<CutLabSimRolesTrace> traces = [];
            int lineNumber = 0;
            foreach (string line in File.ReadLines(capture.AppLog))
            {
                lineNumber++;
                try
                {
                    if (CutLabSimRolesTrace.Parse(line) is { } trace)
                    {
                        traces.Add(trace);
                    }
                }
                catch (Exception ex) when (ex is FormatException or JsonException)
                {
                    Fail($"App log line {lineNumber}: {ex.Message}");
                }
            }

            CutLabSimRolesTrace[] captureTraces = CutLabSimRolesChecks.SelectCaptureTraces(traces, capture.Requests, out int ignoredGroups);
            var sources = CutLabSimRolesChecks.IndexSpellSources(captureTraces, traces, Fail);
            var steps = CutLabSimRolesChecks.GroupRequests(captureTraces, capture.Requests, Fail);
            CutLabSimRolesChecks.CheckCalls(capture, a, b, steps, Fail);
            return new ProcessRun(a, b, capture, ignoredGroups, steps
                .SelectMany(step => step.Value.Select(trace => new TracedCall(step.Key, trace,
                    trace.CacheHit is "miss" or "bypass" ? trace.Spells : sources.GetValueOrDefault(trace)?.Spells)))
                .ToArray());
        }
        catch (Exception ex) when (ex is IOException or JsonException or ArgumentException
            or InvalidOperationException or UnauthorizedAccessException)
        {
            Fail($"Could not load capture or check its requests: {ex.Message}");
            return null;
        }
    }

    private static void CheckParity(string deck, ProcessRun run, Dictionary<string, string> oracleTypes,
        StringBuilder parity, List<string> failures)
    {
        foreach (TracedCall call in run.Calls)
        {
            if (call.Spells is null)
            {
                continue;
            }

            foreach ((string card, (PlanRole Roles, bool IsInteractionSpell) actual) in call.Spells)
            {
                (RoleSource source, bool ownCapture) = CutLabSimRolesChecks.SelectRoleSource(call.Trace.ListFingerprint, card, run.A, run.B);
                if (!TryGetRoleFacts(source, card, oracleTypes, out string[] roles, out string typeLine))
                {
                    failures.Add($"[{deck}/on] Step {call.Step} {call.Label} '{card}' is missing captured roles or an oracle type line.");
                    AppendRow(parity, deck, call.Step, call.Label, call.Trace.ListFingerprint, card,
                        source == run.A ? "A" : "B", "unavailable", FormatFlags(actual), "FAIL");
                    continue;
                }

                (PlanRole Roles, bool IsInteractionSpell) expected = CutLabSimPlanRoleMapper.Map(roles, typeLine);
                // FilterNearCombos affects near-combo membership and presentation. The mapped
                // wincons role reads qualifying complete combos in CutLabComboWinconPass.
                string verdict = CutLabSimRolesChecks.ClassifyParity(ownCapture, expected, actual, nearComboFlags: default);
                AppendRow(parity, deck, call.Step, call.Label, call.Trace.ListFingerprint, card,
                    source == run.A ? "A" : "B", FormatFlags(expected), FormatFlags(actual), verdict);
                if (verdict == "FAIL")
                {
                    failures.Add($"[{deck}/on] Step {call.Step} {call.Label} ({call.Trace.ListFingerprint}) '{card}': "
                        + $"expected {FormatFlags(expected)}, traced {FormatFlags(actual)}.");
                }
            }
        }
    }

    private static void CompareFlags(string deck, ProcessRun off, ProcessRun on, Dictionary<string, string> oracleTypes,
        StringBuilder changes, List<string> failures)
    {
        if (off.A.Fingerprint != on.A.Fingerprint || off.B.Fingerprint != on.B.Fingerprint
            || off.Capture.RoleEdit.Card != on.Capture.RoleEdit.Card
            || off.Capture.WhatIfRequestBody.CardOut != on.Capture.WhatIfRequestBody.CardOut
            || !CutLabSimRolesChecks.OverridesEqual(JsonSerializer.SerializeToElement(off.A.State.RoleOverrides),
                JsonSerializer.SerializeToElement(on.A.State.RoleOverrides)))
        {
            failures.Add($"[{deck}] Flag-off and flag-on captures do not exercise the same pool, cut, role edit, or what-if inputs.");
        }

        var offByCall = off.Calls.ToLookup(call => (call.Step, call.Label, call.Trace.ListFingerprint));
        foreach (var group in on.Calls.GroupBy(call => (call.Step, call.Label, call.Trace.ListFingerprint)))
        {
            // The same logical list can be consumed by multiple callers within a request.
            // Compare each distinct traced flag assignment once for that request/list.
            TracedCall[] offCalls = offByCall[group.Key].DistinctBy(call => call.Trace.CacheKey).ToArray();
            if (offCalls.Length == 0)
            {
                continue;
            }

            TracedCall[] onCalls = group.DistinctBy(call => call.Trace.CacheKey).ToArray();
            if (offCalls.Length != onCalls.Length)
            {
                failures.Add($"[{deck}] Step {group.Key.Step} {group.Key.Label} has different numbers of spell sources across flag states.");
            }

            foreach ((TracedCall offCall, TracedCall onCall) in offCalls.Zip(onCalls))
            {
                if (offCall.Spells is null || onCall.Spells is null)
                {
                    continue;
                }

                foreach (string card in offCall.Spells.Keys.Union(onCall.Spells.Keys, StringComparer.OrdinalIgnoreCase))
                {
                    if (!offCall.Spells.TryGetValue(card, out var oldFlags) || !onCall.Spells.TryGetValue(card, out var newFlags))
                    {
                        failures.Add($"[{deck}] Step {onCall.Step} {onCall.Label} '{card}' is missing from one flag state's spell trace.");
                        continue;
                    }

                    if (oldFlags == newFlags)
                    {
                        continue;
                    }

                    (RoleSource source, _) = CutLabSimRolesChecks.SelectRoleSource(onCall.Trace.ListFingerprint, card, on.A, on.B);
                    string explanation = "unavailable";
                    if (TryGetRoleFacts(source, card, oracleTypes, out string[] roles, out string typeLine))
                    {
                        explanation = ExplainChanges(roles, typeLine, oldFlags, newFlags);
                    }

                    AppendRow(changes, deck, onCall.Step, onCall.Label, onCall.Trace.ListFingerprint, card,
                        FormatFlags(oldFlags), FormatFlags(newFlags), explanation);
                }
            }
        }
    }

    private static string ExplainChanges(string[] roles, string typeLine,
        (PlanRole Roles, bool IsInteractionSpell) oldFlags, (PlanRole Roles, bool IsInteractionSpell) newFlags)
    {
        List<string> changes = [];
        foreach (PlanRole bit in Enum.GetValues<PlanRole>())
        {
            if (((oldFlags.Roles ^ newFlags.Roles) & bit) != 0)
            {
                AddChange(bit.ToString(), (newFlags.Roles & bit) != 0,
                    key => (CutLabSimPlanRoleMapper.Map([key], typeLine).Roles & bit) != 0);
            }
        }

        if (oldFlags.IsInteractionSpell != newFlags.IsInteractionSpell)
        {
            AddChange(nameof(newFlags.IsInteractionSpell), newFlags.IsInteractionSpell,
                key => CutLabSimPlanRoleMapper.Map([key], typeLine).IsInteractionSpell);
        }

        return string.Join("; ", changes);

        void AddChange(string flag, bool enabled, Func<string, bool> mapsToFlag)
        {
            string[] keys = roles.Where(mapsToFlag).ToArray();
            string reason = keys.Length == 0 ? "no displayed role maps to this flag" : string.Join(", ", keys);
            changes.Add($"{flag} {(enabled ? "added" : "removed")} ({reason})");
        }
    }

    private static bool TryGetRoleFacts(RoleSource source, string card, Dictionary<string, string> oracleTypes,
        out string[] roles, out string typeLine)
    {
        string name = CutLabCardNames.Normalize(card);
        Row? row = source.Rows.GetValueOrDefault(name);
        roles = row?.DisplayedRoles ?? [];
        typeLine = (string.IsNullOrWhiteSpace(row?.TypeLine) ? oracleTypes.GetValueOrDefault(name) : row.TypeLine) ?? string.Empty;
        return row is not null && !string.IsNullOrWhiteSpace(typeLine);
    }

    private static void LoadOracleTypes(string path, HashSet<string> wanted, Dictionary<string, string> types)
    {
        using FileStream file = File.OpenRead(path);
        using GZipStream gzip = new(file, CompressionMode.Decompress);
        using StreamReader reader = new(gzip);
        while (wanted.Count > 0 && reader.ReadLine() is { } line)
        {
            using JsonDocument record = JsonDocument.Parse(line);
            JsonElement card = record.RootElement;
            if (card.TryGetProperty("name", out JsonElement name)
                && card.TryGetProperty("type_line", out JsonElement type)
                && name.GetString() is { } cardName && type.GetString() is { Length: > 0 } typeLine
                && wanted.Remove(CutLabCardNames.Normalize(cardName)))
            {
                types.Add(CutLabCardNames.Normalize(cardName), typeLine);
            }
        }
    }

    private static string ResolveOraclePath(string path, string manifestDirectory)
    {
        string relativeToManifest = Path.GetFullPath(path, manifestDirectory);
        if (Path.IsPathRooted(path) || File.Exists(relativeToManifest))
        {
            return relativeToManifest;
        }

        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            string candidate = Path.Combine(directory.FullName, path);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return relativeToManifest;
    }

    private static T ReadJson<T>(string path)
        => JsonSerializer.Deserialize<T>(File.ReadAllText(path), CaptureJson)
            ?? throw new JsonException($"'{path}' contained null.");

    private static string FormatFlags((PlanRole Roles, bool IsInteractionSpell) flags)
        => $"{flags.Roles}, IsInteractionSpell={flags.IsInteractionSpell}";

    private static void AppendRow(StringBuilder table, params object[] cells)
        => table.Append("| ").AppendJoin(" | ", cells.Select(cell => cell.ToString()!
            .Replace("|", "\\|", StringComparison.Ordinal).ReplaceLineEndings(" "))).AppendLine(" |");

    private sealed record DeckRun(string Name, ProcessRun? Off, ProcessRun? On);

    private sealed record ProcessRun(RoleSource A, RoleSource B, CutLabSimRolesCapture Capture, int IgnoredGroups, TracedCall[] Calls);

    private sealed record TracedCall(int Step, CutLabSimRolesTrace Trace,
        IReadOnlyDictionary<string, (PlanRole Roles, bool IsInteractionSpell)>? Spells)
    {
        internal string Label => $"{Trace.Operation}/{Trace.ListRole}";
    }
}
