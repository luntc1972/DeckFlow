using DeckFlow.Core.Diffing;
using DeckFlow.Core.Exporting;
using DeckFlow.Core.Models;
using DeckFlow.Core.Reporting;
using DeckFlow.Web.Controllers;
using DeckFlow.Web.Controllers.Api;
using DeckFlow.Web.Models;
using DeckFlow.Web.Models.Api;
using DeckFlow.Web.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DeckFlow.Web.Tests.Services;

public sealed class DeckSyncOutputBuilderTests
{
    public static IEnumerable<object[]> OutputCases()
    {
        foreach (var direction in Enum.GetValues<SyncDirection>())
        {
            foreach (var categoryMode in Enum.GetValues<CategorySyncMode>())
            {
                foreach (var mode in Enum.GetValues<MatchMode>())
                {
                    foreach (var empty in new[] { false, true })
                    {
                        yield return new object[] { direction, categoryMode, mode, empty };
                    }
                }
            }
        }
    }

    [Theory]
    [MemberData(nameof(OutputCases))]
    public async Task Controllers_FixedResult_PreserveOutputTexts(
        SyncDirection direction, CategorySyncMode categoryMode, MatchMode mode, bool empty)
    {
        var moxfield = Entry("Sol Ring", "Source tag", "cmm", "396");
        var archidekt = Entry("Sol Ring", "Target category", "cmd", "261");
        var added = Entry("Arcane Signet", "Ramp", "cmm", "372");
        var loaded = new LoadedDecks(new() { moxfield, added }, new() { archidekt });
        var diff = empty
            ? new DeckDiff(Array.Empty<DeckEntry>(), Array.Empty<DeckEntry>(), Array.Empty<DeckEntry>(), Array.Empty<PrintingConflict>())
            : new DeckDiff(new[] { added }, new[] { moxfield }, new[] { archidekt }, new[]
            {
                new PrintingConflict { CardName = "Sol Ring", MoxfieldVersion = moxfield, ArchidektVersion = archidekt },
            });
        var result = new DeckSyncResult(diff, loaded);
        var request = new DeckDiffRequest
        {
            Direction = direction,
            Mode = mode,
            CategorySyncMode = categoryMode,
            MoxfieldText = "1 Sol Ring",
            ArchidektText = "1 Sol Ring",
        };
        var fromMoxfield = direction is SyncDirection.MoxfieldToArchidekt or SyncDirection.MoxfieldToMoxfield;
        var sourceSystem = fromMoxfield ? "Moxfield" : "Archidekt";
        var targetSystem = direction is SyncDirection.MoxfieldToArchidekt or SyncDirection.ArchidektToArchidekt
            ? "Archidekt" : "Moxfield";
        // Keep the original controller argument mapping as the characterization oracle.
        var delta = DeltaExporter.ToText(diff.ToAdd.ToList(), targetSystem);
        var fullImport = FullImportExporter.ToText(
            fromMoxfield ? loaded.MoxfieldEntries : loaded.ArchidektEntries,
            fromMoxfield ? loaded.ArchidektEntries : loaded.MoxfieldEntries,
            mode, targetSystem, diff.PrintingConflicts, categoryMode);
        var report = ReconciliationReporter.ToText(diff, sourceSystem, targetSystem);
        var instructions = ReconciliationReporter.GetInstructions(targetSystem);
        var outputs = DeckSyncOutputBuilder.Build(request, result);
        Assert.Equal(delta, outputs.DeltaText);
        Assert.Equal(fullImport, outputs.FullImportText);
        Assert.Equal(report, outputs.ReportText);
        Assert.Equal(instructions, outputs.InstructionsText);
        var service = new FixedDeckSyncService(result);
        var web = new DeckSyncController(service, NullLogger<DeckSyncController>.Instance);
        SetContext(web);
        var view = Assert.IsType<ViewResult>(await web.Index(request));
        var model = Assert.IsType<DeckDiffViewModel>(view.Model);
        Assert.Null(model.ErrorMessage);
        Assert.Equal(delta, model.DeltaText);
        Assert.Equal(fullImport, model.FullImportText);
        Assert.Equal(report, model.ReportText);
        Assert.Equal(instructions, model.InstructionsText);
        var api = new DeckSyncApiController(service, NullLogger<DeckSyncApiController>.Instance);
        SetContext(api);
        var response = await api.PostDiffAsync(new DeckSyncApiRequest
        {
            Direction = direction,
            Mode = mode,
            CategorySyncMode = categoryMode,
            MoxfieldText = request.MoxfieldText,
            ArchidektText = request.ArchidektText,
        }, CancellationToken.None);
        var payload = Assert.IsType<DeckSyncApiResponse>(Assert.IsType<OkObjectResult>(response.Result).Value);
        Assert.Equal(delta, payload.DeltaText);
        Assert.Equal(fullImport, payload.FullImportText);
        Assert.Equal(report, payload.ReportText);
        Assert.Equal(instructions, payload.InstructionsText);
    }

    private static DeckEntry Entry(string name, string category, string set, string number) => new()
    {
        Name = name,
        NormalizedName = name.ToLowerInvariant(),
        Quantity = 1,
        Board = "mainboard",
        Category = category,
        SetCode = set,
        CollectorNumber = number,
    };

    private static void SetContext(ControllerBase controller)
    {
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };
        controller.Request.Scheme = "http";
        controller.Request.Host = new HostString("deckflow.test");
        controller.Request.Headers.Origin = "http://deckflow.test";
    }

    private sealed class FixedDeckSyncService(DeckSyncResult result) : IDeckSyncService
    {
        public Task<DeckSyncResult> CompareDecksAsync(DeckDiffRequest request, CancellationToken cancellationToken)
            => Task.FromResult(result);
    }
}
