using System.Text.Json;
using DeckFlow.Core.CutLab;
using DeckFlow.Web.Models.CutLab;
using DeckFlow.Web.Services.CutLab;

namespace DeckFlow.Web.Tests.CutLabSimFinalRolesReport;

internal sealed record CutLabSimRolesCapture(
    string Deck,
    string FlagState,
    string AppLog,
    CutLabSimRolesCapture.Request[] Requests,
    CutLabSimRolesCapture.Page[] Captures,
    CutLabSimRolesCapture.Edit RoleEdit,
    string CutCard,
    CutLabSimRolesCapture.Swap WhatIfRequestBody)
{
    internal sealed record Manifest(string OracleCards, string OutMarkdown, DeckFiles[] Decks);

    internal sealed record DeckFiles(string Deck, string Off, string On);

    internal sealed record Request(int Step, string Kind, DateTimeOffset StartedUtc, DateTimeOffset EndedUtc, int Status, double ElapsedMs);

    internal sealed record Page(string Capture, string StateJson, Row[] Rows);

    internal sealed record Row(string Name, string? TypeLine, string[] DisplayedRoles, string[] TagSourcedRoles);

    internal sealed record Edit(string Card, JsonElement RequestBody);

    internal sealed record Swap(string CutLabStateJson, string CardOut, string CardIn);

    internal sealed record RoleSource(
        CutLabState State,
        IReadOnlyList<CutLabPoolCard> WorkingList,
        string Fingerprint,
        HashSet<string> WorkingNames,
        Dictionary<string, Row> Rows)
    {
        internal static RoleSource FromPage(Page page)
        {
            CutLabState state = CutLabStateSerializer.Deserialize(page.StateJson);
            IReadOnlyList<CutLabPoolCard> working = CutLabWorkingList.Derive(state.Pool, state.Decisions, state.QuantityAdjustments);
            return new RoleSource(state, working, CutLabResolvedCardCache.ComputePoolKey(working),
                working.Select(card => CutLabCardNames.Normalize(card.Name)).ToHashSet(CutLabCardNames.Comparer),
                page.Rows.ToDictionary(row => CutLabCardNames.Normalize(row.Name), CutLabCardNames.Comparer));
        }
    }
}
