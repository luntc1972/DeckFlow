using System.Diagnostics;
using System.Reflection;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Reporting;
using DeckFlow.Web.Controllers.Api;
using DeckFlow.Web.Infrastructure;
using DeckFlow.Web.Services.CategoryKnowledgeApi;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DeckFlow.Web.Tests.Controllers.Api;

public sealed class CategoryKnowledgeApiControllerTests
{
    private static readonly IServiceProvider Services = new ServiceCollection()
        .AddLogging()
        .AddMvcCore()
        .Services
        .BuildServiceProvider();

    [Fact]
    public async Task GetCommanderRowsAsync_UnderCap_ReturnsAllNotTruncated()
    {
        var reader = new FakeCategoryKnowledgeReader { CommanderRows = Rows(3) };

        var result = await CreateController(reader).GetCommanderRowsAsync("Atraxa, Praetors' Voice");

        var body = OkBody<CommanderRowsResponse>(result.Result);
        Assert.Equal(3, body.Rows.Count);
        Assert.False(body.Truncated);
        Assert.Equal(CategoryKnowledgeApiLimits.MaxCommanderRows, reader.LastMaxRows);
    }

    [Fact]
    public async Task GetCommanderRowsAsync_OverCap_ReturnsCapAndTruncatedTrue()
    {
        var reader = new FakeCategoryKnowledgeReader { CommanderRows = Rows(CategoryKnowledgeApiLimits.MaxCommanderRows + 1) };

        var result = await CreateController(reader).GetCommanderRowsAsync("Atraxa, Praetors' Voice");

        var body = OkBody<CommanderRowsResponse>(result.Result);
        Assert.Equal(CategoryKnowledgeApiLimits.MaxCommanderRows, body.Rows.Count);
        Assert.True(body.Truncated);
    }

    [Fact]
    public async Task CommanderEndpoints_UnknownCommander_Returns200Empty()
    {
        var controller = CreateController(new FakeCategoryKnowledgeReader());

        var rows = OkBody<CommanderRowsResponse>((await controller.GetCommanderRowsAsync("Nobody")).Result);
        var count = OkBody<CountResponse>((await controller.GetCommanderDeckCountAsync("Nobody")).Result);
        var categoryCounts = OkBody<IReadOnlyDictionary<string, int>>((await controller.GetCommanderCategoryDeckCountsAsync("Nobody")).Result);

        Assert.Empty(rows.Rows);
        Assert.False(rows.Truncated);
        Assert.Equal(0, count.Count);
        Assert.Empty(categoryCounts);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task GetCommanderRowsAsync_BlankCommander_Returns400(string? commander)
    {
        var reader = new FakeCategoryKnowledgeReader();

        var result = await CreateController(reader).GetCommanderRowsAsync(commander);

        AssertValidationProblem(result.Result);
        Assert.Equal(0, reader.CommanderQueriesEntered);
    }

    [Fact]
    public async Task GetCardCategoriesAsync_NameTooLong_Returns400()
    {
        var result = await CreateController(new FakeCategoryKnowledgeReader())
            .GetCardCategoriesAsync(new string('x', CategoryKnowledgeApiLimits.MaxNameLength + 1));

        AssertValidationProblem(result.Result);
    }

    [Fact]
    public async Task GetCardDeckTotalsAsync_WithBoard_PassesBoardFilter()
    {
        var reader = new FakeCategoryKnowledgeReader { CardTotals = new CardDeckTotals(7, new Dictionary<string, int> { ["mainboard"] = 7 }) };

        var result = await CreateController(reader).GetCardDeckTotalsAsync("Sol Ring", "mainboard");

        var body = OkBody<CardDeckTotals>(result.Result);
        Assert.Equal(7, body.TotalDeckCount);
        Assert.Equal("mainboard", reader.LastBoardFilter);
    }

    [Fact]
    public async Task PostCategoriesForNamesAsync_OverMaxNames_Returns400()
    {
        var reader = new FakeCategoryKnowledgeReader();
        var names = Enumerable.Range(0, CategoryKnowledgeApiLimits.MaxNames + 1).Select(i => $"Card {i}").ToArray();

        var result = await CreateController(reader).PostCategoriesForNamesAsync(new CategoriesForNamesRequest(names, null, null));

        AssertValidationProblem(result.Result);
        Assert.Equal(0, reader.NamesLookupCalls);
    }

    [Fact]
    public async Task PostCategoriesForNamesAsync_NameTooLong_Returns400()
    {
        var reader = new FakeCategoryKnowledgeReader();
        var names = new[] { "Sol Ring", new string('x', CategoryKnowledgeApiLimits.MaxNameLength + 1) };

        var result = await CreateController(reader).PostCategoriesForNamesAsync(new CategoriesForNamesRequest(names, null, null));

        AssertValidationProblem(result.Result);
        Assert.Equal(0, reader.NamesLookupCalls);
    }

    [Theory]
    [InlineData(0.15, null)]
    [InlineData(null, 3)]
    public async Task PostCategoriesForNamesAsync_OneOptionFieldOnly_Returns400(double? share, int? maxPerCard)
    {
        var reader = new FakeCategoryKnowledgeReader();

        var result = await CreateController(reader).PostCategoriesForNamesAsync(new CategoriesForNamesRequest(new[] { "Sol Ring" }, share, maxPerCard));

        AssertValidationProblem(result.Result);
        Assert.Equal(0, reader.NamesLookupCalls);
    }

    [Theory]
    [InlineData(1.5, 3)]
    [InlineData(-0.1, 3)]
    [InlineData(double.NaN, 3)]
    [InlineData(0.15, 0)]
    public async Task PostCategoriesForNamesAsync_OptionOutOfRange_Returns400(double share, int maxPerCard)
    {
        var reader = new FakeCategoryKnowledgeReader();

        var result = await CreateController(reader).PostCategoriesForNamesAsync(new CategoriesForNamesRequest(new[] { "Sol Ring" }, share, maxPerCard));

        AssertValidationProblem(result.Result);
        Assert.Equal(0, reader.NamesLookupCalls);
    }

    [Fact]
    public async Task CommanderEndpoints_ReaderThrows_ReleasesSlot()
    {
        var reader = new FakeCategoryKnowledgeReader { CommanderQueryException = new InvalidOperationException("store down") };
        var throttle = new CommanderQueryThrottle(1, TimeSpan.FromMilliseconds(100));

        await Assert.ThrowsAsync<InvalidOperationException>(() => CreateController(reader, throttle).GetCommanderRowsAsync("Atraxa, Praetors' Voice"));
        reader.CommanderQueryException = null;
        var afterFailure = await CreateController(reader, throttle).GetCommanderCategoryDeckCountsAsync("Atraxa, Praetors' Voice");

        OkBody<IReadOnlyDictionary<string, int>>(afterFailure.Result);
    }

    [Fact]
    public async Task PostCategoriesForNamesAsync_BothOptions_UsesOptionsOverload()
    {
        var reader = new FakeCategoryKnowledgeReader();

        var result = await CreateController(reader).PostCategoriesForNamesAsync(new CategoriesForNamesRequest(new[] { "Sol Ring", "Arcane Signet" }, 0.2, 4));

        var body = OkBody<IReadOnlyDictionary<string, IReadOnlyList<string>>>(result.Result);
        Assert.Equal(2, body.Count);
        Assert.Equal("options", reader.NamesOverloadUsed);
        Assert.Equal(new CategoryLookupOptions(0.2, 4), reader.LastLookupOptions);
    }

    [Fact]
    public async Task PostCategoriesForNamesAsync_NoOptions_UsesPlainOverload()
    {
        var reader = new FakeCategoryKnowledgeReader();

        var result = await CreateController(reader).PostCategoriesForNamesAsync(new CategoriesForNamesRequest(new[] { "Sol Ring" }, null, null));

        OkBody<IReadOnlyDictionary<string, IReadOnlyList<string>>>(result.Result);
        Assert.Equal("plain", reader.NamesOverloadUsed);
    }

    [Fact]
    public void Controller_HasGateIgnoreApiAndRateLimitAttributes()
    {
        var type = typeof(CategoryKnowledgeApiController);

        Assert.NotNull(type.GetCustomAttribute<ApiControllerAttribute>());
        Assert.Equal("api/category-knowledge", type.GetCustomAttribute<RouteAttribute>()?.Template);
        Assert.NotNull(type.GetCustomAttribute<AgentApiKeyGateAttribute>());
        Assert.True(type.GetCustomAttribute<ApiExplorerSettingsAttribute>()?.IgnoreApi);
        Assert.Equal("category-knowledge-agent", type.GetCustomAttribute<EnableRateLimitingAttribute>()?.PolicyName);
    }

    [Fact]
    public void Controller_OnlyNonGetActionIsCategoriesForNamesLookup()
    {
        var nonGet = typeof(CategoryKnowledgeApiController)
            .GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly)
            .Select(method => method.GetCustomAttribute<HttpMethodAttribute>())
            .Where(attribute => attribute is not null && !attribute.HttpMethods.SequenceEqual(new[] { "GET" }))
            .ToList();

        var post = Assert.Single(nonGet);
        Assert.Equal(new[] { "POST" }, post!.HttpMethods);
        Assert.Equal(CategoryKnowledgeApiRoutes.CategoriesForNames, post.Template);
    }

    [Fact]
    public async Task CommanderEndpoints_ThirdConcurrentRequest_WaitsThen503()
    {
        var blocker = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reader = new FakeCategoryKnowledgeReader { CommanderQueryBlocker = blocker.Task };
        var wait = TimeSpan.FromMilliseconds(300);
        var throttle = new CommanderQueryThrottle(CategoryKnowledgeApiLimits.MaxConcurrentCommanderQueries, wait);

        var first = CreateController(reader, throttle).GetCommanderRowsAsync("Atraxa, Praetors' Voice");
        var second = CreateController(reader, throttle).GetCommanderRowsAsync("Atraxa, Praetors' Voice");
        await WaitUntilAsync(() => reader.CommanderQueriesEntered == 2);

        var stopwatch = Stopwatch.StartNew();
        var third = await CreateController(reader, throttle).GetCommanderCategoryDeckCountsAsync("Atraxa, Praetors' Voice");
        stopwatch.Stop();

        var status = Assert.IsType<StatusCodeResult>(third.Result);
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, status.StatusCode);
        Assert.True(stopwatch.Elapsed >= wait - TimeSpan.FromMilliseconds(50), $"returned after {stopwatch.Elapsed}");
        Assert.Equal(2, reader.CommanderQueriesEntered);

        blocker.SetResult();
        OkBody<CommanderRowsResponse>((await first).Result);
        OkBody<CommanderRowsResponse>((await second).Result);

        var afterRelease = await CreateController(reader, throttle).GetCommanderCategoryDeckCountsAsync("Atraxa, Praetors' Voice");
        OkBody<IReadOnlyDictionary<string, int>>(afterRelease.Result);
    }

    [Fact]
    public void PublicConstructor_EveryInstanceSharesProcessWideThrottle()
    {
        // Why: controllers are created per request; a per-instance throttle would never limit concurrent commander queries.
        var first = new CategoryKnowledgeApiController(new FakeCategoryKnowledgeReader(), NullLogger<CategoryKnowledgeApiController>.Instance);
        var second = new CategoryKnowledgeApiController(new FakeCategoryKnowledgeReader(), NullLogger<CategoryKnowledgeApiController>.Instance);

        Assert.Same(CommanderQueryThrottle.Shared, first.CommanderThrottle);
        Assert.Same(first.CommanderThrottle, second.CommanderThrottle);
    }

    private static CategoryKnowledgeApiController CreateController(FakeCategoryKnowledgeReader reader, CommanderQueryThrottle? throttle = null)
    {
        var controller = new CategoryKnowledgeApiController(
            reader,
            NullLogger<CategoryKnowledgeApiController>.Instance,
            throttle ?? new CommanderQueryThrottle(CategoryKnowledgeApiLimits.MaxConcurrentCommanderQueries, CategoryKnowledgeApiLimits.CommanderQueryWait));
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { RequestServices = Services },
        };
        return controller;
    }

    private static IReadOnlyList<CategoryKnowledgeRow> Rows(int count)
        => Enumerable.Range(0, count).Select(i => new CategoryKnowledgeRow("Ramp", $"Card {i}", 1, 1)).ToArray();

    private static T OkBody<T>(IActionResult? result)
    {
        var ok = Assert.IsType<OkObjectResult>(result);
        return Assert.IsAssignableFrom<T>(ok.Value);
    }

    private static void AssertValidationProblem(IActionResult? result)
    {
        var objectResult = Assert.IsAssignableFrom<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status400BadRequest, objectResult.StatusCode);
        Assert.IsType<ValidationProblemDetails>(objectResult.Value);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "condition not reached within 5 s");
            await Task.Delay(10);
        }
    }
}
