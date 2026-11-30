using System.Net;
using System.Text.Json;
using System.Net.Http.Headers;
using DeckFlow.Web.Models.CutLab;
using DeckFlow.Web.Services.CutLab;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.FileProviders;
using Xunit;

namespace DeckFlow.Web.Tests;

/// <summary>Tests the fail-open EDHREC commander theme source.</summary>
public sealed class EdhrecCommanderThemeServiceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "deckflow-edhrec-tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task GetThemeCardNamesAsync_DisposeBeforeTokenAccess_FailsOpen()
    {
        EdhrecCommanderThemeService? service = null;
        var clock = new TestDoubles.ManualFlightTimeProvider { OnCreateTimer = () => service!.Dispose() };
        using var ownedService = service = CreateService(new RecordingHandler(), timeProvider: clock);

        var result = await service.GetThemeCardNamesAsync("Atraxa", "counters");

        Assert.False(result.Succeeded);
        Assert.Empty(result.Names);
        AssertFlightCapacityReleased(service);
    }

    [Fact]
    public async Task GetThemeCardNamesAsync_FlightTimeout_ReleasesCapacityAndAllowsRetryWithoutCacheWrite()
    {
        var clock = new TestDoubles.ManualFlightTimeProvider();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new RecordingHandler(Response(HttpStatusCode.OK, """{"container":{"json_dict":{"cardlists":[]}}}""")) { BeforeResponse = release.Task };
        var service = CreateService(handler, timeProvider: clock);
        var first = service.GetThemeCardNamesAsync("Atraxa", "counters");
        await handler.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(TimeSpan.FromSeconds(30), clock.LastDueTime);
        clock.Advance(TimeSpan.FromSeconds(29));
        Assert.False(first.IsCompleted);
        clock.Advance(TimeSpan.FromSeconds(1));
        var result = await first.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(result.Succeeded);
        Assert.Empty(result.Names);
        AssertFlightCapacityReleased(service);
        Assert.False(Directory.Exists(Path.Combine(_root, "artifacts", "edhrec-themes")));
        release.SetResult();
        Assert.True((await service.GetThemeCardNamesAsync("Atraxa", "counters")).Succeeded);
        Assert.Equal(2, handler.CallCount);
        AssertFlightCapacityReleased(service);
    }

    [Fact]
    public async Task GetThemeCardNamesAsync_LateWaiterWithLiveToken_FailsOpenWhenFlightTimesOut()
    {
        var clock = new TestDoubles.ManualFlightTimeProvider();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new RecordingHandler(Response(HttpStatusCode.OK, """{"container":{"json_dict":{"cardlists":[]}}}""")) { BeforeResponse = release.Task };
        using var service = CreateService(handler, timeProvider: clock);
        using var cancellation = new CancellationTokenSource();
        var first = service.GetThemeCardNamesAsync("Atraxa", "counters");
        await handler.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        clock.Advance(TimeSpan.FromSeconds(29));
        var lateWaiter = service.GetThemeCardNamesAsync("Atraxa", "counters", cancellation.Token);
        Assert.False(lateWaiter.IsCompleted);
        Assert.Equal(1, handler.CallCount);

        clock.Advance(TimeSpan.FromSeconds(1));

        var result = await lateWaiter.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(cancellation.IsCancellationRequested);
        Assert.False(result.Succeeded);
        Assert.Empty(result.Names);
        Assert.False((await first.WaitAsync(TimeSpan.FromSeconds(5))).Succeeded);
        AssertFlightCapacityReleased(service);
        Assert.False(Directory.Exists(Path.Combine(_root, "artifacts", "edhrec-themes")));
        release.SetResult();
        Assert.True((await service.GetThemeCardNamesAsync("Atraxa", "counters")).Succeeded);
        Assert.Equal(2, handler.CallCount);
    }

    [Fact]
    public async Task GetThemeCardNamesAsync_Dispose_FailsOpenAndReleasesCapacityWithoutCacheWrite()
    {
        var handler = new RecordingHandler { BeforeResponse = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously).Task };
        var service = CreateService(handler);
        var lifetime = Assert.IsAssignableFrom<IDisposable>(service);
        var flight = service.GetThemeCardNamesAsync("Atraxa", "counters");
        await handler.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        lifetime.Dispose();
        lifetime.Dispose();
        var result = await flight.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(result.Succeeded);
        Assert.Empty(result.Names);
        AssertFlightCapacityReleased(service);
        Assert.False(Directory.Exists(Path.Combine(_root, "artifacts", "edhrec-themes")));
    }

    [Fact]
    public void EdhrecRegistration_PrimaryHandler_RotatesConnectionsAfterFiveMinutes()
    {
        var services = new Microsoft.Extensions.DependencyInjection.ServiceCollection();
        DeckFlow.Web.Extensions.HttpClientServiceCollectionExtensions.AddDeckFlowHttpClients(services);
        using var provider = Microsoft.Extensions.DependencyInjection.ServiceCollectionContainerBuilderExtensions.BuildServiceProvider(services);
        var options = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<Microsoft.Extensions.Options.IOptionsMonitor<Microsoft.Extensions.Http.HttpClientFactoryOptions>>(provider).Get("edhrec");
        var builder = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<Microsoft.Extensions.Http.HttpMessageHandlerBuilder>(provider);
        builder.Name = "edhrec";
        foreach (var configure in options.HttpMessageHandlerBuilderActions) configure(builder);
        using var handler = Assert.IsType<SocketsHttpHandler>(builder.PrimaryHandler);
        Assert.Equal(TimeSpan.FromMinutes(5), handler.PooledConnectionLifetime);
    }

    private static void AssertFlightCapacityReleased(EdhrecCommanderThemeService service)
    {
        var capacity = (SemaphoreSlim)typeof(EdhrecCommanderThemeService)
            .GetField("_themeFlightCapacity", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(service)!;
        Assert.Equal(32, capacity.CurrentCount);
        var flights = (System.Collections.IDictionary)typeof(EdhrecCommanderThemeService)
            .GetField("_themeFlights", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(service)!;
        Assert.Empty(flights);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task GetThemeCardNamesAsync_InvalidCommander_PreservesExceptionAndCapacity(string? commander)
    {
        var service = CreateService(new RecordingHandler());
        var expected = Assert.ThrowsAny<ArgumentException>(() => DeckFlow.Core.Integration.EdhrecCardLookup.Slugify(commander!));
        var actual = await Assert.ThrowsAnyAsync<ArgumentException>(() => service.GetThemeCardNamesAsync(commander!, "counters"));
        Assert.Equal(expected.GetType(), actual.GetType());
        Assert.Equal(expected.Message, actual.Message);
        var capacity = (SemaphoreSlim)typeof(EdhrecCommanderThemeService)
            .GetField("_themeFlightCapacity", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(service)!;
        Assert.Equal(32, capacity.CurrentCount);
    }

    [Fact]
    public async Task GetThemeCardNamesAsync_ConcurrentSameTheme_SharesFetchAndIsolatesWaiterCancellation()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new RecordingHandler(Response(HttpStatusCode.OK, """{"container":{"json_dict":{"cardlists":[]}}}"""))
        {
            BeforeResponse = release.Task,
        };
        var service = CreateService(handler);
        using var cancellation = new CancellationTokenSource();
        var first = service.GetThemeCardNamesAsync("Atraxa", "counters", cancellation.Token);
        await handler.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var second = service.GetThemeCardNamesAsync("Atraxa", "counters");
        try
        {
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
            Assert.Equal(1, handler.CallCount);
        }
        finally
        {
            release.TrySetResult();
        }

        Assert.True((await second).Succeeded);
        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public async Task GetCommanderThemesAsync_SuccessfulFetch_ParsesTaglinksOrderedByDeckCount()
    {
        var handler = new RecordingHandler(Response(HttpStatusCode.OK, Taglinks(("zeta", "Zeta", 4), ("alpha", "Alpha", 9))));
        var result = await CreateService(handler).GetCommanderThemesAsync("Atraxa, Praetors' Voice");
        Assert.False(result.IsUnavailable);
        Assert.Equal(["alpha", "zeta"], result.Themes.Select(theme => theme.Slug));
        Assert.Equal(9, result.Themes[0].DeckCount);
    }

    [Fact]
    public async Task GetCommanderThemesAsync_TiedDeckCounts_OrdersBySlugOrdinal()
    {
        var handler = new RecordingHandler(Response(HttpStatusCode.OK, Taglinks(("zeta", "Zeta", 9), ("alpha", "Alpha", 9))));
        var result = await CreateService(handler).GetCommanderThemesAsync("Atraxa");
        Assert.Equal(["alpha", "zeta"], result.Themes.Select(theme => theme.Slug));
    }

    [Fact]
    public async Task GetCommanderThemesAsync_403AccessDenied_ReturnsEmptyUnavailable_AndDoesNotRetry()
    {
        var handler = new RecordingHandler(Response(HttpStatusCode.Forbidden, "<Error><Code>AccessDenied</Code></Error>"));
        var result = await CreateService(handler).GetCommanderThemesAsync("Atraxa");
        Assert.True(result.IsUnavailable);
        Assert.Empty(result.Themes);
        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public async Task GetCommanderThemesAsync_500_ReturnsEmptyUnavailable()
    {
        var result = await CreateService(new RecordingHandler(Response(HttpStatusCode.InternalServerError, "nope"))).GetCommanderThemesAsync("Atraxa");
        Assert.True(result.IsUnavailable);
        Assert.Empty(result.Themes);
    }

    [Fact]
    public async Task GetCommanderThemesAsync_MalformedJson_ReturnsEmptyUnavailable_DoesNotThrow()
    {
        var result = await CreateService(new RecordingHandler(Response(HttpStatusCode.OK, "{"))).GetCommanderThemesAsync("Atraxa");
        Assert.True(result.IsUnavailable);
        Assert.Empty(result.Themes);
    }

    [Fact]
    public async Task GetCommanderThemesAsync_OversizeBody_RejectedWithoutParsing()
    {
        var body = new string('x', EdhrecCommanderThemeService.MaxResponseCharacters + 1);
        var result = await CreateService(new RecordingHandler(Response(HttpStatusCode.OK, body))).GetCommanderThemesAsync("Atraxa");
        Assert.True(result.IsUnavailable);
        Assert.Empty(result.Themes);
    }

    [Fact]
    public async Task GetCommanderThemesAsync_SlugFailingPattern_NeverIssuesRequest()
    {
        var handler = new RecordingHandler();
        var result = await CreateService(handler).GetCommanderThemesAsync("☠");
        Assert.True(result.IsUnavailable);
        Assert.Empty(result.Themes);
        Assert.Equal(0, handler.CallCount);
    }

    [Fact]
    public async Task GetThemeCardNamesAsync_ThemeSlugFailingPattern_NeverIssuesRequest()
    {
        var handler = new RecordingHandler();
        var result = await CreateService(handler).GetThemeCardNamesAsync("Atraxa", "../counters");
        Assert.Empty(result.Names);
        Assert.Equal(0, handler.CallCount);
    }

    [Fact]
    public async Task GetThemeCardNamesAsync_UnexpectedShape_ReturnsFailedResult_DoesNotThrow()
    {
        var body = "{\"container\":{\"json_dict\":{\"cardlists\":{}}}}";
        var result = await CreateService(new RecordingHandler(Response(HttpStatusCode.OK, body))).GetThemeCardNamesAsync("Atraxa", "counters");
        Assert.Empty(result.Names);
        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task GetThemeCardNamesAsync_HttpFailure_ReturnsFailedResult()
    {
        var result = await CreateService(new RecordingHandler(Response(HttpStatusCode.InternalServerError, "nope"))).GetThemeCardNamesAsync("Atraxa", "counters");

        Assert.False(result.Succeeded);
        Assert.Empty(result.Names);
    }

    [Fact]
    public async Task GetThemeCardNamesAsync_403AccessDenied_ReturnsSuccessfulEmptyResult()
    {
        var result = await CreateService(new RecordingHandler(Response(HttpStatusCode.Forbidden, "<Error><Code>AccessDenied</Code></Error>"))).GetThemeCardNamesAsync("Atraxa", "counters");

        Assert.True(result.Succeeded);
        Assert.Empty(result.Names);
    }

    [Fact]
    public async Task GetThemeCardNamesAsync_403AccessDeniedTwice_FetchesThemePageOnce()
    {
        var handler = new RecordingHandler(
            Response(HttpStatusCode.Forbidden, "<Error><Code>AccessDenied</Code></Error>"),
            Response(HttpStatusCode.Forbidden, "<Error><Code>AccessDenied</Code></Error>"));
        var service = CreateService(handler);

        var first = await service.GetThemeCardNamesAsync("Atraxa", "counters");
        var second = await service.GetThemeCardNamesAsync("Atraxa", "counters");

        Assert.True(first.Succeeded);
        Assert.True(second.Succeeded);
        Assert.Empty(first.Names);
        Assert.Empty(second.Names);
        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public async Task GetThemeCardNamesAsync_500Twice_FetchesThemePageTwice()
    {
        var handler = new RecordingHandler(
            Response(HttpStatusCode.InternalServerError, "nope"),
            Response(HttpStatusCode.InternalServerError, "nope"));
        var service = CreateService(handler);

        var first = await service.GetThemeCardNamesAsync("Atraxa", "counters");
        var second = await service.GetThemeCardNamesAsync("Atraxa", "counters");

        Assert.False(first.Succeeded);
        Assert.False(second.Succeeded);
        Assert.Empty(first.Names);
        Assert.Empty(second.Names);
        Assert.Equal(2, handler.CallCount);
    }

    [Fact]
    public async Task GetThemeCardNamesAsync_RealEdhrecCardviewsShape_ReturnsCardNames()
    {
        const string body = """{"container":{"json_dict":{"cardlists":[{"header":"Game Changers","tag":"gamechangers","cardviews":[{"name":"Rhystic Study"},{"name":"Sol Ring"}]},{"header":"Creatures","tag":"creatures","cardviews":[{"name":"sol ring"},{"name":"Zur the Enchanter"}]}]}}}""";
        var result = await CreateService(new RecordingHandler(Response(HttpStatusCode.OK, body))).GetThemeCardNamesAsync("Zur the Enchanter", "auras");

        Assert.True(result.Succeeded);
        Assert.Equal(["Rhystic Study", "Sol Ring", "Zur the Enchanter"], result.Names);
    }

    [Fact]
    public async Task GetThemeCardNamesAsync_NonEmptyCardlistsWithNoNames_ReportsNotSucceeded()
    {
        const string body = """{"container":{"json_dict":{"cardlists":[{"header":"Empty","tag":"empty","cardviews":[{"other":"value"}]}]}}}""";
        var result = await CreateService(new RecordingHandler(Response(HttpStatusCode.OK, body))).GetThemeCardNamesAsync("Atraxa", "counters");

        Assert.Empty(result.Names);
        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task GetThemeCardNamesAsync_Duplicates_DeduplicatedPreservingFirstSeenOrder()
    {
        const string body = """{"container":{"json_dict":{"cardlists":[{"header":"First","tag":"first","cardviews":[{"name":"Sol Ring"},{"name":"Arcane Signet"}]},{"header":"Second","tag":"second","cardviews":[{"name":"sol ring"},{"name":"Fellwar Stone"}]}]}}}""";
        var result = await CreateService(new RecordingHandler(Response(HttpStatusCode.OK, body))).GetThemeCardNamesAsync("Atraxa", "counters");
        Assert.Equal(["Sol Ring", "Arcane Signet", "Fellwar Stone"], result.Names);
    }

    [Fact]
    public async Task GetThemeCardNamesAsync_SameCommanderAndTheme_UsesMemoryCache()
    {
        const string body = """{"container":{"json_dict":{"cardlists":[{"header":"First","tag":"first","cardviews":[{"name":"Sol Ring"},{"name":"Arcane Signet"}]}]}}}""";
        var handler = new RecordingHandler(Response(HttpStatusCode.OK, body));
        var service = CreateService(handler);

        var first = await service.GetThemeCardNamesAsync("Atraxa", "counters");
        var second = await service.GetThemeCardNamesAsync("Atraxa", "counters");

        Assert.Equal(["Sol Ring", "Arcane Signet"], first.Names);
        Assert.Equal(first, second);
        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public async Task GetThemeCardNamesAsync_EmptyValidResult_UsesShortMemoryCache()
    {
        const string body = """{"container":{"json_dict":{"cardlists":[]}}}""";
        var handler = new RecordingHandler(Response(HttpStatusCode.OK, body));
        var service = CreateService(handler);

        var first = await service.GetThemeCardNamesAsync("Atraxa", "counters");
        var second = await service.GetThemeCardNamesAsync("Atraxa", "counters");

        Assert.Empty(first.Names);
        Assert.Empty(second.Names);
        Assert.True(first.Succeeded);
        Assert.True(second.Succeeded);
        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public async Task GetThemeCardNamesAsync_SuccessThenTimeout_DoesNotWriteEitherCache()
    {
        var clock = new TestDoubles.ManualFlightTimeProvider();
        using var memory = new MemoryCache(new MemoryCacheOptions());
        bool responseCompleted = false;
        var handler = new RecordingHandler(Response(HttpStatusCode.OK,
            """{"container":{"json_dict":{"cardlists":[{"cardviews":[{"name":"Sol Ring"}]}]}}}"""));
        var pipeline = new TestDoubles.AfterResponsePipelineProvider(() =>
        {
            responseCompleted = true;
            clock.Advance(TimeSpan.FromSeconds(30));
        });
        using var service = new EdhrecCommanderThemeService(new TestHttpClientFactory(handler), pipeline,
            memory, new TestWebHostEnvironment(Path.Combine(_root, "content")), clock);

        var result = await service.GetThemeCardNamesAsync("Atraxa", "counters");

        Assert.True(responseCompleted);
        Assert.Equal(1, handler.CallCount);
        Assert.False(result.Succeeded);
        Assert.Empty(result.Names);
        Assert.False(memory.TryGetValue("cutlab:edhrec:themecards:atraxa:counters", out _));
        Assert.False(Directory.Exists(Path.Combine(_root, "artifacts", "edhrec-themes")));
        AssertFlightCapacityReleased(service);
    }

    [Fact]
    public async Task DiskCache_NotModified_PreservesBytesAndExtendsFallbackAndSweepLifetime()
    {
        string directory = Path.Combine(_root, "artifacts", "edhrec-themes");
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, "atraxa.json");
        byte[] original = JsonSerializer.SerializeToUtf8Bytes(new
        {
            Body = Taglinks(("counters", "Counters", 12)),
            ETag = "etag-1",
            WrittenAtUtc = DateTimeOffset.UtcNow - EdhrecCommanderThemeService.DiskCacheFallbackMaxAge - TimeSpan.FromDays(1)
        });
        await File.WriteAllBytesAsync(path, original);
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow - TimeSpan.FromDays(8));
        using var revalidator = CreateService(new RecordingHandler(new HttpResponseMessage(HttpStatusCode.NotModified)));

        var revalidated = await revalidator.GetCommanderThemesAsync("Atraxa");

        Assert.Single(revalidated.Themes);
        Assert.Equal(original, await File.ReadAllBytesAsync(path));
        using var offline = CreateService(new RecordingHandler(Response(HttpStatusCode.InternalServerError, "offline")));
        Assert.Single((await offline.GetCommanderThemesAsync("Atraxa")).Themes);
        using var writer = CreateService(new RecordingHandler(Response(HttpStatusCode.OK, Taglinks(("tokens", "Tokens", 1)))));
        await writer.GetCommanderThemesAsync("Krenko");
        Assert.True(File.Exists(path));
        Assert.Equal(original, await File.ReadAllBytesAsync(path));

        File.SetLastWriteTimeUtc(path, DateTime.UtcNow - TimeSpan.FromDays(8));
        File.SetLastWriteTimeUtc(path + ".fresh", DateTime.UtcNow - TimeSpan.FromDays(8));
        using var expired = CreateService(new RecordingHandler(Response(HttpStatusCode.InternalServerError, "offline")));
        Assert.Empty((await expired.GetCommanderThemesAsync("Atraxa")).Themes);
        using var sweeper = CreateService(new RecordingHandler(Response(HttpStatusCode.OK, Taglinks(("tokens", "Tokens", 1)))));
        await sweeper.GetCommanderThemesAsync("Krenko");
        Assert.False(File.Exists(path));
        Assert.False(File.Exists(path + ".fresh"));
    }

    [Fact]
    public async Task DiskCache_SecondCall_SendsIfNoneMatch_And304ServesCachedBody()
    {
        var handler = new RecordingHandler(Response(HttpStatusCode.OK, Taglinks(("counters", "Counters", 12)), "etag-1"), new HttpResponseMessage(HttpStatusCode.NotModified));
        var first = await CreateService(handler).GetCommanderThemesAsync("Atraxa");
        var cachePath = Path.Combine(_root, "artifacts", "edhrec-themes", "atraxa.json");
        var staleTime = DateTime.UtcNow - TimeSpan.FromDays(1);
        File.SetLastWriteTimeUtc(cachePath, staleTime);
        var second = await CreateService(handler).GetCommanderThemesAsync("Atraxa");
        Assert.Equal(first.Themes, second.Themes);
        Assert.Equal(2, handler.CallCount);
        Assert.Equal("etag-1", handler.Requests[1].IfNoneMatch);
        Assert.True(File.GetLastWriteTimeUtc(cachePath) > staleTime);
    }

    [Fact]
    public async Task DiskCache_FetchFailure_ServesFreshCachedBody()
    {
        var handler = new RecordingHandler(Response(HttpStatusCode.OK, Taglinks(("counters", "Counters", 12))), Response(HttpStatusCode.InternalServerError, "nope"));
        var first = await CreateService(handler).GetCommanderThemesAsync("Atraxa");
        var second = await CreateService(handler).GetCommanderThemesAsync("Atraxa");
        Assert.False(second.IsUnavailable);
        Assert.Equal(first.Themes, second.Themes);
    }

    [Fact]
    public async Task DiskCache_OversizedResponse_ServesFreshCachedBody()
    {
        var oversizedBody = new string('x', EdhrecCommanderThemeService.MaxResponseCharacters + 1);
        var handler = new RecordingHandler(Response(HttpStatusCode.OK, Taglinks(("counters", "Counters", 12))), Response(HttpStatusCode.OK, oversizedBody));
        var first = await CreateService(handler).GetCommanderThemesAsync("Atraxa");
        var second = await CreateService(handler).GetCommanderThemesAsync("Atraxa");
        Assert.False(second.IsUnavailable);
        Assert.Equal(first.Themes, second.Themes);
    }

    [Fact]
    public async Task DiskCache_FetchFailure_DoesNotServeExpiredCachedBody()
    {
        var directory = Path.Combine(_root, "artifacts", "edhrec-themes");
        Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(Path.Combine(directory, "atraxa.json"), "{\"Body\":\"" + Taglinks(("counters", "Counters", 12)).Replace("\"", "\\\"") + "\",\"ETag\":null,\"WrittenAtUtc\":\"2000-01-01T00:00:00+00:00\"}");
        var result = await CreateService(new RecordingHandler(Response(HttpStatusCode.InternalServerError, "nope"))).GetCommanderThemesAsync("Atraxa");
        Assert.True(result.IsUnavailable);
    }

    [Fact]
    public async Task DiskCache_ConcurrentWrites_PublishesValidCompleteEntry()
    {
        var handler = new RecordingHandler(Enumerable.Range(0, 8).Select(_ => Response(HttpStatusCode.OK, Taglinks(("counters", "Counters", 12)))).ToArray());
        var service = CreateService(handler);
        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => service.GetCommanderThemesAsync("Atraxa")));
        var contents = await File.ReadAllTextAsync(Path.Combine(_root, "artifacts", "edhrec-themes", "atraxa.json"));
        using JsonDocument document = JsonDocument.Parse(contents);
        Assert.Equal(Taglinks(("counters", "Counters", 12)), document.RootElement.GetProperty("Body").GetString());
    }

    [Fact]
    public async Task DiskCache_Write_EvictsExpiredEntries()
    {
        var cacheDirectory = Path.Combine(_root, "artifacts", "edhrec-themes");
        Directory.CreateDirectory(cacheDirectory);
        var expiredPath = Path.Combine(cacheDirectory, "expired.json");
        await File.WriteAllTextAsync(expiredPath, "{}");
        File.SetLastWriteTimeUtc(expiredPath, DateTime.UtcNow - EdhrecCommanderThemeService.DiskCacheFallbackMaxAge - TimeSpan.FromMinutes(1));

        var result = await CreateService(new RecordingHandler(Response(HttpStatusCode.OK, Taglinks(("counters", "Counters", 12))))).GetCommanderThemesAsync("Atraxa");

        Assert.False(result.IsUnavailable);
        Assert.False(File.Exists(expiredPath));
        Assert.True(File.Exists(Path.Combine(cacheDirectory, "atraxa.json")));
    }

    [Fact]
    public async Task DiskCache_WriteFailure_StillReturnsResult()
    {
        var cacheDirectory = Path.Combine(_root, "artifacts", "edhrec-themes");
        Directory.CreateDirectory(cacheDirectory);
        Directory.CreateDirectory(Path.Combine(cacheDirectory, "atraxa.json"));
        var service = CreateService(new RecordingHandler(Response(HttpStatusCode.OK, Taglinks(("counters", "Counters", 12)))));
        var result = await service.GetCommanderThemesAsync("Atraxa");
        Assert.False(result.IsUnavailable);
        Assert.Single(result.Themes);
        Assert.Empty(Directory.EnumerateFiles(cacheDirectory, "*.tmp"));
    }

    [Fact]
    public async Task SweepExpiredCacheEntries_RemovesStaleTemporaryFiles()
    {
        var cacheDirectory = Path.Combine(_root, "artifacts", "edhrec-themes");
        Directory.CreateDirectory(cacheDirectory);
        var temporaryPath = Path.Combine(cacheDirectory, "atraxa.json.stale.tmp");
        await File.WriteAllTextAsync(temporaryPath, "stale");
        File.SetLastWriteTimeUtc(temporaryPath, DateTime.UtcNow - EdhrecCommanderThemeService.DiskCacheFallbackMaxAge - TimeSpan.FromMinutes(1));

        await CreateService(new RecordingHandler(Response(HttpStatusCode.OK, Taglinks(("counters", "Counters", 12))))).GetCommanderThemesAsync("Atraxa");

        Assert.False(File.Exists(temporaryPath));
    }

    [Fact]
    public async Task DiskCache_ReadFailure_FallsThroughToFetch()
    {
        var cacheDirectory = Path.Combine(_root, "artifacts", "edhrec-themes");
        Directory.CreateDirectory(cacheDirectory);
        await File.WriteAllTextAsync(Path.Combine(cacheDirectory, "atraxa.json"), "{");
        var handler = new RecordingHandler(Response(HttpStatusCode.OK, Taglinks(("counters", "Counters", 12))));
        var result = await CreateService(handler).GetCommanderThemesAsync("Atraxa");
        Assert.False(result.IsUnavailable);
        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public void SelectDefaultThemes_ReturnsAtMostThree()
    {
        IReadOnlyList<CutLabCommanderTheme> themes = [Theme("a", 50), Theme("b", 20), Theme("c", 15), Theme("d", 10), Theme("e", 5)];
        var selected = EdhrecCommanderThemeService.SelectDefaultThemes(themes);
        Assert.Equal(EdhrecCommanderThemeService.PreselectMaximumThemes, selected.Count);
        Assert.True(themes.Count(theme => (double)theme.DeckCount / 100 >= EdhrecCommanderThemeService.PreselectMinimumShare) > selected.Count);
    }

    [Fact]
    public void SelectDefaultThemes_ZeroTotal_ReturnsEmpty() => Assert.Empty(EdhrecCommanderThemeService.SelectDefaultThemes([Theme("a", 0)]));

    [Fact]
    public void SelectDefaultThemes_ExcludesThemesBelowMinimumShare()
    {
        IReadOnlyList<CutLabCommanderTheme> themes = [Theme("a", 95), Theme("b", 4), Theme("c", 1)];
        var selected = EdhrecCommanderThemeService.SelectDefaultThemes(themes);
        Assert.All(selected, theme => Assert.True((double)theme.DeckCount / 100 >= EdhrecCommanderThemeService.PreselectMinimumShare));
        Assert.Equal(["a"], selected.Select(theme => theme.Slug));
    }

    [Fact]
    public async Task Cancellation_PropagatesOperationCanceledException()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(() => CreateService(new RecordingHandler()).GetCommanderThemesAsync("Atraxa", cancellation.Token));
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private EdhrecCommanderThemeService CreateService(RecordingHandler handler, string? contentRoot = null, TimeProvider? timeProvider = null)
        => new(new TestHttpClientFactory(handler), new FakeResiliencePipelineProvider(), new MemoryCache(new MemoryCacheOptions()), new TestWebHostEnvironment(contentRoot ?? Path.Combine(_root, "content")), timeProvider ?? TimeProvider.System);

    private static CutLabCommanderTheme Theme(string slug, int deckCount) => new() { Slug = slug, DisplayName = slug, DeckCount = deckCount };
    private static HttpResponseMessage Response(HttpStatusCode statusCode, string body, string? etag = null)
    {
        var response = new HttpResponseMessage(statusCode) { Content = new StringContent(body) };
        if (etag is not null) response.Headers.ETag = new EntityTagHeaderValue($"\"{etag}\"");
        return response;
    }

    private static string Taglinks(params (string Slug, string Value, int Count)[] tags)
        => "{\"panels\":{\"taglinks\":[" + string.Join(',', tags.Select(tag => $"{{\"slug\":\"{tag.Slug}\",\"value\":\"{tag.Value}\",\"count\":{tag.Count}}}")) + "]}}";

    private sealed class TestHttpClientFactory(RecordingHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false) { BaseAddress = new Uri("https://json.edhrec.com/pages/") };
    }

    private sealed class RecordingHandler(params HttpResponseMessage[] responses) : HttpMessageHandler
    {
        private readonly Queue<HttpResponseMessage> _responses = new(responses);
        public int CallCount { get; private set; }
        public Task? BeforeResponse { get; init; }
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public List<(Uri? Uri, string? IfNoneMatch)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            CallCount++;
            Started.TrySetResult();
            Requests.Add((request.RequestUri, request.Headers.IfNoneMatch.FirstOrDefault()?.Tag?.Trim('"')));
            cancellationToken.ThrowIfCancellationRequested();
            if (BeforeResponse is not null)
            {
                await BeforeResponse.WaitAsync(cancellationToken);
            }

            return _responses.Count > 0 ? _responses.Dequeue() : Response(HttpStatusCode.NotFound, string.Empty);
        }
    }

    private sealed class TestWebHostEnvironment(string contentRootPath) : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "DeckFlow.Tests";
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string WebRootPath { get; set; } = contentRootPath;
        public string EnvironmentName { get; set; } = "Development";
        public string ContentRootPath { get; set; } = contentRootPath;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
