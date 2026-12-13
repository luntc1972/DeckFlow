using System.Net;
using System.Text;
using System.Text.Json;
using System.Web;
using DeckFlow.CLI.CategoryKnowledgeApi;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Reporting;
using DeckFlow.Web.Infrastructure;
using DeckFlow.Web.Services;
using DeckFlow.Web.Services.CategoryKnowledgeApi;
using Microsoft.Extensions.Logging;
using Polly;
using RestSharp;
using Xunit;

namespace DeckFlow.Core.Tests.CategoryKnowledgeApi;

public sealed class CategoryKnowledgeHttpReaderTests
{
    private const string ApiKey = "test-agent-key-6f1c";
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    public static TheoryData<string, string> ReaderCalls => new()
    {
        { nameof(ICategoryKnowledgeReader.GetProcessedDeckCountAsync), CategoryKnowledgeApiRoutes.ProcessedDeckCount },
        { nameof(ICategoryKnowledgeReader.GetCommanderDeckCountAsync), CategoryKnowledgeApiRoutes.CommanderDeckCount },
        { "GetCategoryRowsForCommanderAsync(unbounded)", CategoryKnowledgeApiRoutes.CommanderRows },
        { "GetCategoryRowsForCommanderAsync(bounded)", CategoryKnowledgeApiRoutes.CommanderRows },
        { nameof(ICategoryKnowledgeReader.GetCategoryDeckCountsForCommanderAsync), CategoryKnowledgeApiRoutes.CommanderCategoryDeckCounts },
        { nameof(ICategoryKnowledgeReader.GetCategoriesAsync), CategoryKnowledgeApiRoutes.CardCategories },
        { nameof(ICategoryKnowledgeReader.GetCategoryDeckCountsAsync), CategoryKnowledgeApiRoutes.CardCategoryDeckCounts },
        { nameof(ICategoryKnowledgeReader.GetCardDeckTotalsAsync), CategoryKnowledgeApiRoutes.CardDeckTotals },
        { "GetCategoriesForNamesAsync(plain)", CategoryKnowledgeApiRoutes.CategoriesForNames },
        { "GetCategoriesForNamesAsync(options)", CategoryKnowledgeApiRoutes.CategoriesForNames },
        { nameof(ICategoryKnowledgeReader.GetBoardRolesForNamesAsync), CategoryKnowledgeApiRoutes.BoardRolesForNames },
    };

    [Theory]
    [MemberData(nameof(ReaderCalls))]
    public async Task EachReaderMethod_SendsKeyHeaderAndExpectedRoute(string call, string route)
    {
        var handler = new StubHandler(request => Json(BodyFor(request.RequestUri!.AbsolutePath)));
        var reader = CreateReader(handler, new CategoryKnowledgeHealth());

        await InvokeAsync(reader, call);

        var sent = Assert.Single(handler.Requests);
        Assert.Equal("/" + CategoryKnowledgeApiRoutes.Prefix + "/" + route, sent.Path);
        Assert.Equal(ApiKey, sent.AgentKey);
        Assert.Equal(route is CategoryKnowledgeApiRoutes.CategoriesForNames or CategoryKnowledgeApiRoutes.BoardRolesForNames
            ? "POST" : "GET", sent.Method);
    }

    [Theory]
    [InlineData("Fire // Ice")]
    [InlineData("Jötun Grunt")]
    [InlineData("Urza's Saga")]
    [InlineData("Atraxa, Praetors' Voice")]
    public async Task CategoryKnowledgeHttpReader_SplitAndDiacriticNames_RoundTrip(string name)
    {
        var handler = new StubHandler(_ => Json(new[] { "Ramp" }));
        var reader = CreateReader(handler, new CategoryKnowledgeHealth());

        await reader.GetCategoriesAsync(name);

        Assert.Equal(name, HttpUtility.ParseQueryString(Assert.Single(handler.Requests).Query)["card"]);
    }

    [Fact]
    public async Task GetCategoriesForNamesAsync_Options_SendsBothFieldsAndReturnsCaseInsensitiveMap()
    {
        var handler = new StubHandler(_ => Json(new Dictionary<string, string[]> { ["Sol Ring"] = new[] { "Ramp" } }));
        var reader = CreateReader(handler, new CategoryKnowledgeHealth());

        var result = await reader.GetCategoriesForNamesAsync(new[] { "Sol Ring" }, new CategoryLookupOptions(0.15, 3));

        var body = JsonSerializer.Deserialize<CategoriesForNamesRequest>(Assert.Single(handler.Requests).Body!, WebJson)!;
        Assert.Equal(new[] { "Sol Ring" }, body.Names);
        Assert.Equal(0.15, body.MinimumObservationShare);
        Assert.Equal(3, body.MaximumCategoriesPerCard);
        Assert.Equal(new[] { "Ramp" }, result["SOL RING"]);
    }

    [Fact]
    public async Task GetBoardRolesForNamesAsync_SendsBoardAndThresholdsAndRestoresCaseInsensitiveMap()
    {
        var role = new BoardCategoryRole("draw", 5, 20);
        var handler = new StubHandler(_ => Json(new Dictionary<string, BoardCategoryRole[]> { ["Sol Ring"] = [role] }));
        using var reader = CreateReader(handler, new CategoryKnowledgeHealth());
        var options = new CategoryLookupOptions(0.4, 8)
        {
            MinimumDistinctDecks = 4,
            MinimumRoleShare = 0.25,
            MaximumRolesPerCard = 2
        };

        var result = await reader.GetBoardRolesForNamesAsync(["Sol Ring"], "sideboard", options);

        var body = JsonSerializer.Deserialize<BoardRolesForNamesRequest>(Assert.Single(handler.Requests).Body!, WebJson)!;
        Assert.Equal(new[] { "Sol Ring" }, body.Names);
        Assert.Equal("sideboard", body.Board);
        Assert.Equal(4, body.MinimumDistinctDecks);
        Assert.Equal(0.25, body.MinimumRoleShare);
        Assert.Equal(2, body.MaximumRolesPerCard);
        Assert.Equal(role, Assert.Single(result["SOL RING"]));
        Assert.Equal(0.25, result["SOL RING"][0].Share);
    }

    [Fact]
    public async Task Response404_ThrowsKeyRejectedOrDark_AndRecordsFailure()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
        var health = new CategoryKnowledgeHealth();

        var ex = await Assert.ThrowsAsync<CategoryKnowledgeUnavailableException>(
            () => CreateReader(handler, health).GetProcessedDeckCountAsync());

        Assert.Equal(CategoryKnowledgeUnavailableReason.KeyRejectedOrDark, ex.Reason);
        Assert.Single(handler.Requests);
        Assert.True(health.HasFailed);
    }

    [Fact]
    public async Task Response500_RetriesThenThrowsServerError()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));
        var health = new CategoryKnowledgeHealth();

        var ex = await Assert.ThrowsAsync<CategoryKnowledgeUnavailableException>(
            () => CreateReader(handler, health).GetProcessedDeckCountAsync());

        Assert.Equal(CategoryKnowledgeUnavailableReason.ServerError, ex.Reason);
        Assert.Equal(1 + CategoryKnowledgeApiPipeline.MaxRetryAttempts, handler.Requests.Count);
        Assert.True(health.HasFailed);
    }

    [Fact]
    public async Task Response400_NoRetry()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.BadRequest));
        var health = new CategoryKnowledgeHealth();

        var ex = await Assert.ThrowsAsync<CategoryKnowledgeUnavailableException>(
            () => CreateReader(handler, health).GetCategoriesAsync("Sol Ring"));

        Assert.Equal(CategoryKnowledgeUnavailableReason.BadResponse, ex.Reason);
        Assert.Single(handler.Requests);
        Assert.True(health.HasFailed);
    }

    [Fact]
    public async Task Response429WithRetryAfter_RetriesThenSucceeds()
    {
        var calls = 0;
        var handler = new StubHandler(_ =>
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                var limited = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
                limited.Headers.TryAddWithoutValidation("Retry-After", "1");
                return limited;
            }

            return Json(new CountResponse(42));
        });
        var health = new CategoryKnowledgeHealth();
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();

        // Why: the total budget must exceed Retry-After, or the outer timeout would mask whether the header is honoured.
        var count = await CreateReader(handler, health, totalTimeout: TimeSpan.FromSeconds(5)).GetProcessedDeckCountAsync();

        Assert.Equal(42, count);
        Assert.True(stopwatch.Elapsed >= TimeSpan.FromMilliseconds(900), $"retried after {stopwatch.Elapsed}, expected Retry-After 1 s");
        Assert.Equal(2, handler.Requests.Count);
        Assert.False(health.HasFailed);
    }

    [Fact]
    public async Task Unreachable_ThrowsUnreachable_AndRecordsFailure()
    {
        var handler = new StubHandler(_ => throw new HttpRequestException("connection refused"));
        var health = new CategoryKnowledgeHealth();

        var ex = await Assert.ThrowsAsync<CategoryKnowledgeUnavailableException>(
            () => CreateReader(handler, health).GetProcessedDeckCountAsync());

        Assert.Equal(CategoryKnowledgeUnavailableReason.Unreachable, ex.Reason);
        Assert.Equal(1 + CategoryKnowledgeApiPipeline.MaxRetryAttempts, handler.Requests.Count);
        Assert.True(health.HasFailed);
    }

    [Fact]
    public async Task NeverResponds_ThrowsTimeout_AndRecordsFailure()
    {
        var handler = new StubHandler(async (_, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        var health = new CategoryKnowledgeHealth();

        var ex = await Assert.ThrowsAsync<CategoryKnowledgeUnavailableException>(
            () => CreateReader(handler, health).GetProcessedDeckCountAsync());

        Assert.Equal(CategoryKnowledgeUnavailableReason.Timeout, ex.Reason);
        // Why: at least one retry proves attempt timeouts are retried; the exact count depends on the total budget.
        Assert.True(handler.Requests.Count >= 2, $"expected a retry after the attempt timeout, saw {handler.Requests.Count} request(s)");
        Assert.True(health.HasFailed);
    }

    [Fact]
    public async Task GetProcessedDeckCountAsync_EmptyObjectBody_ThrowsBadResponse()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("{}", Encoding.UTF8, "application/json"),
        });
        var health = new CategoryKnowledgeHealth();

        var ex = await Assert.ThrowsAsync<CategoryKnowledgeUnavailableException>(
            () => CreateReader(handler, health).GetProcessedDeckCountAsync());

        Assert.Equal(CategoryKnowledgeUnavailableReason.BadResponse, ex.Reason);
        Assert.True(health.HasFailed);
    }

    [Fact]
    public async Task GetCategoryRowsForCommanderAsync_NullRows_ThrowsBadResponse()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"rows":null,"truncated":false}""", Encoding.UTF8, "application/json"),
        });
        var health = new CategoryKnowledgeHealth();

        var ex = await Assert.ThrowsAsync<CategoryKnowledgeUnavailableException>(
            () => CreateReader(handler, health).GetCategoryRowsForCommanderAsync("Atraxa", 10));

        Assert.Equal(CategoryKnowledgeUnavailableReason.BadResponse, ex.Reason);
        Assert.True(health.HasFailed);
    }

    [Fact]
    public async Task MalformedJson_ThrowsBadResponse()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("<html>not json</html>", Encoding.UTF8, "application/json"),
        });
        var health = new CategoryKnowledgeHealth();

        var ex = await Assert.ThrowsAsync<CategoryKnowledgeUnavailableException>(
            () => CreateReader(handler, health).GetProcessedDeckCountAsync());

        Assert.Equal(CategoryKnowledgeUnavailableReason.BadResponse, ex.Reason);
        Assert.True(health.HasFailed);
    }

    [Fact]
    public async Task CallerCancelled_RecordsCallerTimeoutFailure()
    {
        var handler = new StubHandler(async (_, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        var health = new CategoryKnowledgeHealth();
        using var caller = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => CreateReader(handler, health).GetProcessedDeckCountAsync(caller.Token));

        var failure = Assert.Single(health.Failures);
        Assert.Contains(nameof(CategoryKnowledgeUnavailableReason.CallerTimeout), failure);
    }

    [Fact]
    public async Task CancelAfterResponseCompleted_DoesNotRecord()
    {
        var handler = new StubHandler(_ => Json(new CountResponse(5)));
        var health = new CategoryKnowledgeHealth();
        using var caller = new CancellationTokenSource();

        var count = await CreateReader(handler, health).GetProcessedDeckCountAsync(caller.Token);
        caller.Cancel();

        Assert.Equal(5, count);
        Assert.False(health.HasFailed);
        Assert.Empty(health.Warnings);
    }

    [Fact]
    public async Task TruncatedRows_RecordsWarning_ReturnsRows()
    {
        var rows = new[] { new CategoryKnowledgeRow("Ramp", "Sol Ring", 3, 3) };
        var handler = new StubHandler(_ => Json(new CommanderRowsResponse(rows, Truncated: true)));
        var health = new CategoryKnowledgeHealth();

        var result = await CreateReader(handler, health).GetCategoryRowsForCommanderAsync("Atraxa, Praetors' Voice");

        Assert.Equal(rows, result);
        Assert.False(health.HasFailed);
        Assert.Contains("Atraxa, Praetors' Voice", Assert.Single(health.Warnings));
    }

    [Fact]
    public async Task GetCategoryRowsForCommanderAsync_MaxRowsIntMax_ReturnsAllRows()
    {
        var rows = new[] { new CategoryKnowledgeRow("Ramp", "Sol Ring", 3, 2), new CategoryKnowledgeRow("Draw", "Rhystic Study", 2, 2) };
        var handler = new StubHandler(_ => Json(new CommanderRowsResponse(rows, false)));

        var result = await CreateReader(handler, new CategoryKnowledgeHealth()).GetCategoryRowsForCommanderAsync("Atraxa", int.MaxValue);

        Assert.Equal(rows, result);
    }

    [Fact]
    public async Task GetCategoryRowsForCommanderAsync_NegativeMaxRows_ThrowsBeforeRequest()
    {
        var handler = new StubHandler(_ => Json(new CommanderRowsResponse(Array.Empty<CategoryKnowledgeRow>(), false)));

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => CreateReader(handler, new CategoryKnowledgeHealth()).GetCategoryRowsForCommanderAsync("Atraxa", -1));

        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task GetCardDeckTotalsAsync_BoardKeys_LookUpCaseInsensitively()
    {
        var handler = new StubHandler(_ => Json(new CardDeckTotals(3, new Dictionary<string, int> { ["mainboard"] = 2 })));

        var totals = await CreateReader(handler, new CategoryKnowledgeHealth()).GetCardDeckTotalsAsync("Sol Ring");

        // Why: the local repository builds this map with OrdinalIgnoreCase; JSON drops the comparer.
        Assert.True(totals.BoardDeckCounts.TryGetValue("Mainboard", out var count));
        Assert.Equal(2, count);
    }

    [Fact]
    public async Task GetCategoryRowsAsync_ThrowsNotSupported()
    {
        var handler = new StubHandler(_ => Json(Array.Empty<CategoryKnowledgeRow>()));

        await Assert.ThrowsAsync<NotSupportedException>(
            () => CreateReader(handler, new CategoryKnowledgeHealth()).GetCategoryRowsAsync("Sol Ring"));

        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Logs_NeverContainApiKey()
    {
        var logger = new TextLogger();
        var notFound = CreateReader(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound)), new CategoryKnowledgeHealth(), logger);
        var serverError = CreateReader(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError)), new CategoryKnowledgeHealth(), logger);

        await Assert.ThrowsAsync<CategoryKnowledgeUnavailableException>(() => notFound.GetProcessedDeckCountAsync());
        await Assert.ThrowsAsync<CategoryKnowledgeUnavailableException>(() => serverError.GetProcessedDeckCountAsync());

        Assert.NotEmpty(logger.Text);
        Assert.DoesNotContain(ApiKey, logger.Text);
    }

    private static CategoryKnowledgeHttpReader CreateReader(
        StubHandler handler,
        ICategoryKnowledgeHealth health,
        ILogger<CategoryKnowledgeHttpReader>? logger = null,
        TimeSpan? totalTimeout = null)
    {
        var builder = new ResiliencePipelineBuilder<RestResponse>();
        CategoryKnowledgeApiPipeline.Build(
            builder,
            totalTimeout: totalTimeout ?? TimeSpan.FromSeconds(1),
            attemptTimeout: TimeSpan.FromMilliseconds(300),
            retryDelay: TimeSpan.FromMilliseconds(10));
        var options = new CategoryKnowledgeApiClientOptions { BaseUrl = new Uri("http://deckflow.test"), ApiKey = ApiKey };
        return new CategoryKnowledgeHttpReader(options, new TestPipelineProvider((CategoryKnowledgeApiPipeline.Name, builder.Build())), health, logger, handler);
    }

    private static async Task InvokeAsync(CategoryKnowledgeHttpReader reader, string call)
    {
        switch (call)
        {
            case nameof(ICategoryKnowledgeReader.GetProcessedDeckCountAsync): await reader.GetProcessedDeckCountAsync(); break;
            case nameof(ICategoryKnowledgeReader.GetCommanderDeckCountAsync): await reader.GetCommanderDeckCountAsync("Atraxa"); break;
            case "GetCategoryRowsForCommanderAsync(unbounded)": await reader.GetCategoryRowsForCommanderAsync("Atraxa"); break;
            case "GetCategoryRowsForCommanderAsync(bounded)": await reader.GetCategoryRowsForCommanderAsync("Atraxa", 10); break;
            case nameof(ICategoryKnowledgeReader.GetCategoryDeckCountsForCommanderAsync): await reader.GetCategoryDeckCountsForCommanderAsync("Atraxa"); break;
            case nameof(ICategoryKnowledgeReader.GetCategoriesAsync): await reader.GetCategoriesAsync("Sol Ring"); break;
            case nameof(ICategoryKnowledgeReader.GetCategoryDeckCountsAsync): await reader.GetCategoryDeckCountsAsync("Sol Ring"); break;
            case nameof(ICategoryKnowledgeReader.GetCardDeckTotalsAsync): await reader.GetCardDeckTotalsAsync("Sol Ring", "mainboard"); break;
            case "GetCategoriesForNamesAsync(plain)": await reader.GetCategoriesForNamesAsync(new[] { "Sol Ring" }); break;
            case nameof(ICategoryKnowledgeReader.GetBoardRolesForNamesAsync):
                await reader.GetBoardRolesForNamesAsync(["Sol Ring"], "mainboard");
                break;
            case "GetCategoriesForNamesAsync(options)": await reader.GetCategoriesForNamesAsync(new[] { "Sol Ring" }, CategoryLookupOptions.CutLabMeaningful); break;
            default: throw new ArgumentOutOfRangeException(nameof(call), call, null);
        }
    }

    private static object BodyFor(string path) => path[(path.LastIndexOf('/') + 1)..] switch
    {
        CategoryKnowledgeApiRoutes.ProcessedDeckCount or CategoryKnowledgeApiRoutes.CommanderDeckCount => new CountResponse(1),
        CategoryKnowledgeApiRoutes.CommanderRows => new CommanderRowsResponse(Array.Empty<CategoryKnowledgeRow>(), false),
        CategoryKnowledgeApiRoutes.CardCategories => Array.Empty<string>(),
        CategoryKnowledgeApiRoutes.CardDeckTotals => new CardDeckTotals(0, new Dictionary<string, int>()),
        CategoryKnowledgeApiRoutes.CategoriesForNames => new Dictionary<string, string[]>(),
        CategoryKnowledgeApiRoutes.BoardRolesForNames => new Dictionary<string, BoardCategoryRole[]>(),
        _ => new Dictionary<string, int>(),
    };

    private static HttpResponseMessage Json(object body) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(JsonSerializer.Serialize(body, WebJson), Encoding.UTF8, "application/json"),
    };

    private sealed class TextLogger : ILogger<CategoryKnowledgeHttpReader>
    {
        private readonly StringBuilder _text = new();

        public string Text
        {
            get
            {
                lock (_text)
                {
                    return _text.ToString();
                }
            }
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (_text)
            {
                _text.AppendLine(formatter(state, exception));
                if (exception is not null)
                {
                    _text.AppendLine(exception.ToString());
                }
            }
        }
    }
}
