using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using DeckFlow.Core.Diffing;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Loading;
using DeckFlow.Core.Models;
using DeckFlow.Core.Normalization;
using DeckFlow.Core.Parsing;
using DeckFlow.Web.Controllers.Api;
using DeckFlow.Web.Infrastructure;
using DeckFlow.Web.Models;
using DeckFlow.Web.Models.Api;
using DeckFlow.Web.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Polly.Registry;
using Xunit;

namespace DeckFlow.Web.Tests;

/// <summary>
/// Verifies the JSON deck-sync controller's validation, labeling, and error handling.
/// </summary>
public sealed class DeckSyncApiControllerTests
{
    [Fact]
    public void PostDiffAsync_UsesDeckSyncFeatureFlagGate()
    {
        var method = typeof(DeckSyncApiController).GetMethod(nameof(DeckSyncApiController.PostDiffAsync), BindingFlags.Public | BindingFlags.Instance);

        Assert.NotNull(method);
        var gate = method!.GetCustomAttribute<FeatureFlagGateAttribute>();
        Assert.NotNull(gate);
        Assert.Equal("tool.deck-sync.enabled", gate!.Key);
    }

    /// <summary>
    /// Rejects requests that omit the left-side deck input.
    /// </summary>
    [Fact]
    public async Task PostDiffAsync_ReturnsBadRequest_WhenMoxfieldInputMissing()
    {
        var controller = CreateController();

        var response = await controller.PostDiffAsync(new DeckSyncApiRequest
        {
            MoxfieldInputSource = DeckInputSource.PasteText,
            ArchidektInputSource = DeckInputSource.PasteText,
            ArchidektText = "1 Sol Ring"
        }, CancellationToken.None);

        var badRequest = Assert.IsType<BadRequestObjectResult>(response.Result);
        Assert.Equal(400, badRequest.StatusCode);
    }

    /// <summary>
    /// Returns a structured response when the compare service succeeds.
    /// </summary>
    [Fact]
    public async Task PostDiffAsync_ReturnsStructuredResponse()
    {
        var controller = CreateController();

        var response = await controller.PostDiffAsync(new DeckSyncApiRequest
        {
            Direction = SyncDirection.MoxfieldToArchidekt,
            Mode = MatchMode.Loose,
            CategorySyncMode = CategorySyncMode.TargetCategories,
            MoxfieldInputSource = DeckInputSource.PasteText,
            MoxfieldText = "1 Sol Ring",
            ArchidektInputSource = DeckInputSource.PasteText,
            ArchidektText = "1 Arcane Signet"
        }, CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(response.Result);
        var payload = Assert.IsType<DeckSyncApiResponse>(ok.Value);
        Assert.Equal("Moxfield", payload.SourceSystem);
        Assert.Equal("Archidekt", payload.TargetSystem);
        Assert.Contains("Cards to Add", payload.ReportText);
        Assert.Contains("Sol Ring", payload.DeltaText);
        Assert.Contains("Sol Ring", payload.FullImportText);
        Assert.False(string.IsNullOrWhiteSpace(payload.InstructionsText));
        Assert.Single(payload.PrintingConflicts);
    }

    /// <summary>
    /// Converts upstream HTTP failures into a user-facing site-specific message.
    /// </summary>
    [Fact]
    public async Task PostDiffAsync_ReturnsSiteSpecificMessage_WhenUpstreamRequestFails()
    {
        var controller = new DeckSyncApiController(
            new ThrowingDeckSyncService(new HttpRequestException("Archidekt returned HTTP 503.", null, System.Net.HttpStatusCode.ServiceUnavailable)),
            NullLogger<DeckSyncApiController>.Instance);
        SetSameOriginHeaders(controller);

        var response = await controller.PostDiffAsync(new DeckSyncApiRequest
        {
            Direction = SyncDirection.MoxfieldToArchidekt,
            MoxfieldInputSource = DeckInputSource.PasteText,
            MoxfieldText = "1 Sol Ring",
            ArchidektInputSource = DeckInputSource.PasteText,
            ArchidektText = "1 Arcane Signet"
        }, CancellationToken.None);

        var badRequest = Assert.IsType<BadRequestObjectResult>(response.Result);
        var message = badRequest.Value?.GetType().GetProperty("Message")?.GetValue(badRequest.Value) as string;
        Assert.Equal("Archidekt returned HTTP 503. Try again shortly.", message);
    }

    /// <summary>
    /// Preserves same-system labels when both the source and target decks come from Moxfield.
    /// </summary>
    [Fact]
    public async Task PostDiffAsync_ReturnsSameSystemLabels_ForMoxfieldToMoxfield()
    {
        var controller = CreateController();

        var response = await controller.PostDiffAsync(new DeckSyncApiRequest
        {
            Direction = SyncDirection.MoxfieldToMoxfield,
            MoxfieldInputSource = DeckInputSource.PasteText,
            MoxfieldText = "1 Sol Ring",
            ArchidektInputSource = DeckInputSource.PasteText,
            ArchidektText = "1 Arcane Signet"
        }, CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(response.Result);
        var payload = Assert.IsType<DeckSyncApiResponse>(ok.Value);
        Assert.Equal("Moxfield", payload.SourceSystem);
        Assert.Equal("Moxfield", payload.TargetSystem);
        Assert.Equal("Commander\n1 Kinnan, Bonder Prodigy\n\nDeck\n1 Sol Ring".Replace("\n", Environment.NewLine), payload.FullImportText);
    }

    /// <summary>
    /// Rejects cross-site browser POSTs before running the sync workflow.
    /// </summary>
    [Fact]
    public async Task PostDiffAsync_ReturnsForbidden_WhenOriginIsCrossSite()
    {
        var controller = new DeckSyncApiController(new FakeDeckSyncService(), NullLogger<DeckSyncApiController>.Instance)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext()
            }
        };
        controller.Request.Scheme = "https";
        controller.Request.Host = new HostString("deckflow.test");
        controller.Request.Headers.Origin = "https://evil.test";

        var response = await controller.PostDiffAsync(new DeckSyncApiRequest
        {
            MoxfieldInputSource = DeckInputSource.PasteText,
            MoxfieldText = "1 Sol Ring",
            ArchidektInputSource = DeckInputSource.PasteText,
            ArchidektText = "1 Arcane Signet"
        }, CancellationToken.None);

        var forbidden = Assert.IsType<ObjectResult>(response.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, forbidden.StatusCode);
    }

    [Fact]
    public async Task PostDiffAsync_ReturnsCardCountMessage_WhenPastedMoxfieldDeckHasThreeCards()
    {
        var message = await GetPastedDeckErrorAsync("3 Island", "100x Island [Land]");

        Assert.Contains("must contain exactly 100 cards", message);
        Assert.Contains("Found 3", message);
        Assert.DoesNotContain("could not be reached", message);
    }

    [Fact]
    public async Task PostDiffAsync_ReturnsParserMessage_WhenPastedArchidektDeckIsUnparseable()
    {
        var message = await GetPastedDeckErrorAsync("100 Island", "invalid export");

        Assert.Equal("Unable to parse Archidekt line 1: \"invalid export\"", message);
    }

    [Theory]
    [InlineData("99 Island", "100 Island", "source")]
    [InlineData("100 Island", "99 Island", "target")]
    public async Task PostDiffAsync_NamesInvalidDeck_WhenSameSiteDeckHasWrongSize(
        string sourceText, string targetText, string invalidDeck)
    {
        var message = await GetPastedDeckErrorAsync(sourceText, targetText, SyncDirection.MoxfieldToMoxfield);

        Assert.Equal($"Moxfield ({invalidDeck}) deck must contain exactly 100 cards across commander and mainboard. Found 99.", message);
    }

    [Fact]
    public async Task PostDiffAsync_ReturnsImporterMessage_WhenMoxfieldUrlHasNoDeckId()
    {
        const string url = "https://www.moxfield.com/decks/";
        var services = new ServiceCollection();
        services.AddDeckFlowResiliencePipelines();
        using var serviceProvider = services.BuildServiceProvider();
        var importer = new MoxfieldApiDeckImporter(
            serviceProvider.GetRequiredService<ResiliencePipelineProvider<string>>(),
            executeAsync: (_, _) => throw new InvalidOperationException("The importer must reject this URL before making a request."));
        var loader = new DeckEntryLoader(importer, null!, new MoxfieldParser(), new ArchidektParser());

        var message = await GetDeckErrorAsync(loader, new DeckSyncApiRequest
        {
            MoxfieldInputSource = DeckInputSource.PublicUrl,
            MoxfieldUrl = url,
            ArchidektInputSource = DeckInputSource.PasteText,
            ArchidektText = "100x Island [Land]",
        });

        Assert.Equal($"Unable to determine Moxfield deck id from: {url}", message);
    }

    private static Task<string> GetPastedDeckErrorAsync(
        string moxfieldText, string archidektText, SyncDirection direction = SyncDirection.MoxfieldToArchidekt)
    {
        // Pasted decks use the parsers without calling either URL importer.
        var loader = new DeckEntryLoader(null!, null!, new MoxfieldParser(), new ArchidektParser());
        return GetDeckErrorAsync(loader, new DeckSyncApiRequest
        {
            Direction = direction,
            MoxfieldInputSource = DeckInputSource.PasteText,
            MoxfieldText = moxfieldText,
            ArchidektInputSource = DeckInputSource.PasteText,
            ArchidektText = archidektText
        });
    }

    private static async Task<string> GetDeckErrorAsync(DeckEntryLoader loader, DeckSyncApiRequest request)
    {
        var controller = new DeckSyncApiController(new DeckSyncService(loader), NullLogger<DeckSyncApiController>.Instance);
        SetSameOriginHeaders(controller);

        var response = await controller.PostDiffAsync(request, CancellationToken.None);

        var badRequest = Assert.IsType<BadRequestObjectResult>(response.Result);
        return Assert.IsType<string>(badRequest.Value?.GetType().GetProperty("Message")?.GetValue(badRequest.Value));
    }

    /// <summary>
    /// Creates a controller configured with same-origin headers for tests that exercise the happy path.
    /// </summary>
    /// <returns>Configured deck-sync API controller.</returns>
    private static DeckSyncApiController CreateController()
    {
        var controller = new DeckSyncApiController(new FakeDeckSyncService(), NullLogger<DeckSyncApiController>.Instance);
        SetSameOriginHeaders(controller);
        return controller;
    }

    /// <summary>
    /// Adds same-origin request headers to a controller test context.
    /// </summary>
    /// <param name="controller">Controller to configure.</param>
    private static void SetSameOriginHeaders(ControllerBase controller)
    {
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext()
        };
        controller.Request.Scheme = "https";
        controller.Request.Host = new HostString("deckflow.test");
        controller.Request.Headers.Origin = "https://deckflow.test";
    }

    private sealed class FakeDeckSyncService : IDeckSyncService
    {
        public Task<DeckSyncResult> CompareDecksAsync(DeckDiffRequest request, CancellationToken cancellationToken)
        {
            var diff = new DeckDiff(
                new List<DeckEntry>
                {
                    new()
                    {
                        Name = "Sol Ring",
                        NormalizedName = CardNormalizer.Normalize("Sol Ring"),
                        Quantity = 1,
                        Board = "mainboard"
                    }
                },
                Array.Empty<DeckEntry>(),
                Array.Empty<DeckEntry>(),
                new List<PrintingConflict>
                {
                    new()
                    {
                        CardName = "Guardian Project",
                        ArchidektVersion = new DeckEntry
                        {
                            Name = "Guardian Project",
                            NormalizedName = CardNormalizer.Normalize("Guardian Project"),
                            Quantity = 1,
                            Board = "mainboard",
                            SetCode = "rna",
                            CollectorNumber = "130",
                            Category = "Draw"
                        },
                        MoxfieldVersion = new DeckEntry
                        {
                            Name = "Guardian Project",
                            NormalizedName = CardNormalizer.Normalize("Guardian Project"),
                            Quantity = 1,
                            Board = "mainboard",
                            SetCode = "clb",
                            CollectorNumber = "777"
                        },
                        Resolution = PrintingChoice.KeepArchidekt
                    }
                });

            var loadedDecks = new LoadedDecks(
                new List<DeckEntry>
                {
                    new()
                    {
                        Name = "Sol Ring",
                        NormalizedName = CardNormalizer.Normalize("Sol Ring"),
                        Quantity = 1,
                        Board = "mainboard"
                    }
                },
                new List<DeckEntry>
                {
                    new()
                    {
                        Name = "Arcane Signet",
                        NormalizedName = CardNormalizer.Normalize("Arcane Signet"),
                        Quantity = 1,
                        Board = "mainboard",
                        Category = "Ramp"
                    }
                });

            if (request.Direction == SyncDirection.MoxfieldToMoxfield)
            {
                loadedDecks.MoxfieldEntries.Add(new DeckEntry
                {
                    Name = "Kinnan, Bonder Prodigy",
                    NormalizedName = CardNormalizer.Normalize("Kinnan, Bonder Prodigy"),
                    Quantity = 1,
                    Board = "commander"
                });
            }

            return Task.FromResult(new DeckSyncResult(diff, loadedDecks));
        }
    }

    private sealed class ThrowingDeckSyncService : IDeckSyncService
    {
        private readonly Exception _exception;

        public ThrowingDeckSyncService(Exception exception)
        {
            _exception = exception;
        }

        public Task<DeckSyncResult> CompareDecksAsync(DeckDiffRequest request, CancellationToken cancellationToken)
            => Task.FromException<DeckSyncResult>(_exception);
    }
}
