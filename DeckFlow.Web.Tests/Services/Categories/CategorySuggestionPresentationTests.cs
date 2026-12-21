using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Reporting;
using DeckFlow.Web.Controllers;
using DeckFlow.Web.Controllers.Api;
using DeckFlow.Web.Models;
using DeckFlow.Web.Models.Api;
using DeckFlow.Web.Services;
using DeckFlow.Web.Services.Categories;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DeckFlow.Web.Tests.Services.Categories;

public sealed class CategorySuggestionPresentationTests
{
    [Theory]
    [InlineData(false, -1)]
    [InlineData(true, -1)]
    [InlineData(false, 0)]
    [InlineData(true, 0)]
    [InlineData(false, 7)]
    [InlineData(true, 7)]
    public async Task Controllers_FixedSuggestionResult_PreservesPresentation(bool api, int emptyDeckCount)
    {
        var result = CreateResult(emptyDeckCount);
        var service = new StubCategorySuggestionService(result);
        var context = new ControllerContext { HttpContext = new DefaultHttpContext() };
        var request = new CategorySuggestionRequest { CardName = result.CardName };
        IReadOnlyList<CategoryWeightRow> rows;
        string? mergedText;
        string? message;
        bool nothingFound;
        if (api)
        {
            var controller = new SuggestionsApiController(service, null!, null!, NullLogger<SuggestionsApiController>.Instance)
            {
                ControllerContext = context
            };
            controller.Request.Scheme = "https";
            controller.Request.Host = new HostString("deckflow.test");
            controller.Request.Headers.Origin = "https://deckflow.test";
            var response = await controller.PostCardSuggestionAsync(request, CancellationToken.None);
            var payload = Assert.IsType<CategorySuggestionApiResponse>(Assert.IsType<OkObjectResult>(response.Result).Value);
            rows = payload.WeightedCategories;
            mergedText = payload.MergedCategoriesText;
            message = payload.NoSuggestionsMessage;
            nothingFound = payload.NoSuggestionsFound;
        }
        else
        {
            var controller = new DeckCategoriesController(service, new StubCardSearchService(), NullLogger<DeckCategoriesController>.Instance)
            {
                ControllerContext = context
            };
            var response = Assert.IsType<ViewResult>(await controller.SuggestCategories(request));
            var model = Assert.IsType<DeckDiffViewModel>(response.Model);
            rows = model.WeightedCategories;
            mergedText = model.MergedCategoriesText;
            message = model.NoSuggestionsMessage;
            nothingFound = model.NoSuggestionsFound;
        }

        AssertPresentation(emptyDeckCount, rows, mergedText, message);
        Assert.Equal(emptyDeckCount >= 0, nothingFound);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(7)]
    public void Build_FixedSuggestionResult_MatchesControllerCharacterization(int emptyDeckCount)
    {
        var presentation = CategorySuggestionPresentation.Build(CreateResult(emptyDeckCount));

        AssertPresentation(emptyDeckCount, presentation.RankedRows, presentation.MergedCategoriesText, presentation.NoSuggestionsMessage);
    }

    private static CategorySuggestionResult CreateResult(int emptyDeckCount)
        => emptyDeckCount >= 0
            ? CategorySuggestionResult.Empty("Guardian Project") with
            {
                CardDeckTotals = new CardDeckTotals(emptyDeckCount, new Dictionary<string, int>())
            }
            : new CategorySuggestionResult(
                "Guardian Project",
                ["Card Draw", "Ramp"],
                ["Draw", "Protection"],
                ["Protection"],
                ["Protection", "Tutor"],
                new Dictionary<string, int>(StringComparer.Ordinal)
                {
                    ["draw"] = 70,
                    ["protection"] = 120,
                    ["ramp"] = 30
                },
                new CardDeckTotals(60, new Dictionary<string, int> { ["mainboard"] = 60 }),
                ["reference deck", "cached store", "EDHREC", "Scryfall Tagger"],
                false);

    private static void AssertPresentation(int emptyDeckCount, IReadOnlyList<CategoryWeightRow> rows, string? mergedText, string? message)
    {
        if (emptyDeckCount >= 0)
        {
            Assert.Empty(rows);
            Assert.Equal("No deck-local category suggestion found for Guardian Project.", mergedText);
            Assert.Equal(emptyDeckCount == 0
                ? "No card categories for Guardian Project have been observed in the cached data yet."
                : "No category suggestions were found for Guardian Project in the selected sources.", message);
            return;
        }

        Assert.Equal(new[]
        {
            new CategoryWeightRow("Protection", 120, 100, 3, 4),
            new CategoryWeightRow("Draw", 70, 100, 2, 4),
            new CategoryWeightRow("Ramp", 30, 50, 1, 4),
            new CategoryWeightRow("Tutor", null, null, 1, 4)
        }, rows);
        Assert.Equal(string.Join(Environment.NewLine, "- Protection", "- Draw", "- Ramp", "- Tutor"), mergedText);
        Assert.Null(message);
    }

    private sealed class StubCategorySuggestionService(CategorySuggestionResult result) : ICategorySuggestionService
    {
        public Task<CategorySuggestionResult> SuggestAsync(CategorySuggestionRequest request, CancellationToken cancellationToken = default)
            => Task.FromResult(result);
    }

    private sealed class StubCardSearchService : ICardSearchService
    {
        public Task<IReadOnlyList<string>> SearchAsync(string query, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<string>>(Array.Empty<string>());

        public Task<IReadOnlyList<string>> SearchCommandersAsync(string query, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<string>>(Array.Empty<string>());
    }
}
