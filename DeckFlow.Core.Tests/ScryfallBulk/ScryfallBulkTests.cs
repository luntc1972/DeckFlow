using System.Net;
using DeckFlow.CLI.ScryfallBulk;
using DeckFlow.Web.Services;
using Microsoft.Extensions.DependencyInjection;
using Polly.Registry;
using RestSharp;
using RestSharp.Interceptors;
using Xunit;

namespace DeckFlow.Core.Tests.ScryfallBulk;

public sealed class ScryfallBulkTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("scryfall-bulk-").FullName;
    private static readonly ScryfallBulkEntry Entry = new("oracle_tags", "2026-12-10T22:00:31Z",
        "https://data.scryfall.io/oracle-tags-20261210220031.jsonl.gz", 6156046);

    private string Target => Path.Combine(_dir, "oracle_tags.jsonl.gz");

    [Fact]
    public async Task GetEntry_OracleTagsType_ReturnsJsonlDownloadUri()
    {
        using var services = Services();
        using var rest = Rest(request =>
        {
            Assert.Equal("https://api.scryfall.com/bulk-data", request.RequestUri!.AbsoluteUri);
            return Reply(HttpStatusCode.OK, """
                {"object":"list","has_more":false,"data":[
                  {"object":"bulk_data","type":"oracle_cards","updated_at":"2026-12-10T22:02:03Z","jsonl_download_uri":"https://data.scryfall.io/cards.jsonl.gz"},
                  {"object":"bulk_data","type":"oracle_tags","updated_at":"2026-12-10T22:00:31Z","jsonl_download_uri":"https://data.scryfall.io/oracle-tags-20261210220031.jsonl.gz","compressed_size":6156046}
                ]}
                """);
        });
        Assert.Equal(Entry, await Client(rest, services).GetEntryAsync("oracle_tags"));
    }

    [Fact]
    public async Task GetEntry_UnknownType_Throws()
    {
        using var services = Services();
        using var rest = Rest(_ => Reply(HttpStatusCode.OK, """{"object":"list","data":[]}"""));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Client(rest, services).GetEntryAsync("missing"));
    }

    [Fact]
    public async Task Download_StreamsBodyToFile_ResponseHasNoBufferedBody()
    {
        using var services = Services();
        var capture = new Capture();
        byte[] compressed = [0x1f, 0x8b, 0x00, 0xff, 0x80];
        using var rest = Rest(request =>
        {
            Assert.Equal(Entry.JsonlDownloadUri, request.RequestUri!.AbsoluteUri);
            var response = Reply(HttpStatusCode.OK, "");
            response.Content.Dispose();
            response.Content = new ByteArrayContent(compressed);
            return response;
        }, capture);
        await Client(rest, services).DownloadAsync(Entry, Target);
        Assert.Equal(compressed, File.ReadAllBytes(Target));
        Assert.NotNull(capture.Response);
        Assert.Null(capture.Response.RawBytes);
        Assert.Null(capture.Response.Content);
        Assert.Equal(HttpStatusCode.OK, capture.Response.StatusCode);
        Assert.Contains(capture.Response.Headers!, h => h.Name == "X-Test");
        Assert.False(File.Exists(Target + ".partial"));
    }

    [Fact]
    public async Task Download_UsesThrottleBulkDataEndpoint()
    {
        using var services = Services();
        using var rest = Rest(_ => Reply(HttpStatusCode.OK, "body"));
        var before = ScryfallThrottle.GetLastCallUtc(ScryfallEndpoint.BulkData);
        await Client(rest, services).DownloadAsync(Entry, Target);
        Assert.True(ScryfallThrottle.GetLastCallUtc(ScryfallEndpoint.BulkData) > before);
    }

    [Fact]
    public async Task Download_429ThenOk_RetriesAndTargetHasOnlySecondBody()
    {
        using var services = Services();
        var count = 0;
        using var rest = Rest(_ =>
        {
            if (++count == 1)
            {
                var response = Reply(HttpStatusCode.TooManyRequests, "long first body");
                response.Headers.Add("Retry-After", "0");
                return response;
            }
            return Reply(HttpStatusCode.OK, "ok");
        });
        await Client(rest, services).DownloadAsync(Entry, Target);
        Assert.Equal(2, count);
        Assert.Equal("ok", File.ReadAllText(Target));
    }

    [Fact]
    public async Task Download_503ThenOk_PipelineRetries()
    {
        using var services = Services();
        var count = 0;
        using var rest = Rest(_ => ++count == 1
            ? Reply(HttpStatusCode.ServiceUnavailable, "long failure body")
            : Reply(HttpStatusCode.OK, "ok"));
        await Client(rest, services).DownloadAsync(Entry, Target);
        Assert.Equal(2, count);
        Assert.Equal("ok", File.ReadAllText(Target));
    }

    [Fact]
    public async Task Download_Cancelled_DeletesTempAndLeavesTargetUntouched()
    {
        File.WriteAllText(Target, "existing");
        using var services = Services();
        using var cts = new CancellationTokenSource();
        using var rest = Rest(_ =>
        {
            File.WriteAllText(Target + ".partial", "unfinished");
            cts.Cancel();
            return Reply(HttpStatusCode.OK, "body");
        });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Client(rest, services).DownloadAsync(Entry, Target, cts.Token));
        Assert.Equal("existing", File.ReadAllText(Target));
        Assert.False(File.Exists(Target + ".partial"));
    }

    [Fact]
    public async Task Download_Non2xx_LeavesExistingTargetUntouched()
    {
        File.WriteAllText(Target, "existing");
        using var services = Services();
        var count = 0;
        using var rest = Rest(_ => { count++; return Reply(HttpStatusCode.BadRequest, "error"); });
        var error = await Assert.ThrowsAsync<HttpRequestException>(() => Client(rest, services).DownloadAsync(Entry, Target));
        Assert.Contains("400", error.Message);
        Assert.Equal(1, count);
        Assert.Equal("existing", File.ReadAllText(Target));
        Assert.False(File.Exists(Target + ".partial"));
    }

    [Fact]
    public async Task Cache_SameUpdatedAt_SkipsDownload()
    {
        File.WriteAllText(Target, "existing");
        File.WriteAllText(Path.Combine(_dir, "oracle_tags.updated_at"), Entry.UpdatedAt);
        var client = new CacheClient();
        var (path, entry) = await ScryfallBulkCache.EnsureAsync(client, Entry.Type, _dir, false, default);
        Assert.Equal(Target, path);
        Assert.Equal(Entry, entry);
        Assert.Equal(0, client.Downloads);
    }

    [Fact]
    public async Task Cache_Refresh_Downloads()
    {
        File.WriteAllText(Target, "existing");
        File.WriteAllText(Path.Combine(_dir, "oracle_tags.updated_at"), Entry.UpdatedAt);
        var client = new CacheClient();
        await ScryfallBulkCache.EnsureAsync(client, Entry.Type, _dir, true, default);
        Assert.Equal(1, client.Downloads);
        Assert.Equal(Entry.UpdatedAt, File.ReadAllText(Path.Combine(_dir, "oracle_tags.updated_at")));
    }

    [Fact]
    public void Pipelines_ScryfallBulk_IsRegisteredByCliExtension()
    {
        using var services = Services();
        Assert.NotNull(services.GetRequiredService<ResiliencePipelineProvider<string>>().GetPipeline<RestResponse>("scryfall-bulk"));
        using var http = services.GetRequiredService<IHttpClientFactory>().CreateClient("scryfall-bulk");
        Assert.Equal(TimeSpan.FromMinutes(10), http.Timeout);
    }

    private static ServiceProvider Services() => new ServiceCollection().AddScryfallBulkPipeline().BuildServiceProvider();

    private static ScryfallBulkDataClient Client(RestClient rest, ServiceProvider services) =>
        new(rest, services.GetRequiredService<ResiliencePipelineProvider<string>>());

    private static RestClient Rest(Func<HttpRequestMessage, HttpResponseMessage> reply, Capture? capture = null) =>
        new(new RestClientOptions
        {
            ConfigureMessageHandler = _ => new Handler(reply),
            Interceptors = capture is null ? [] : [capture],
        });

    private static HttpResponseMessage Reply(HttpStatusCode status, string body)
    {
        var response = new HttpResponseMessage(status) { Content = new StringContent(body) };
        response.Headers.Add("X-Test", "yes");
        return response;
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> reply) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(reply(request));
    }

    private sealed class Capture : Interceptor
    {
        public RestResponse? Response { get; private set; }

        public override ValueTask AfterRequest(RestResponse response, CancellationToken cancellationToken)
        {
            Response = response;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class CacheClient : IScryfallBulkDataClient
    {
        public int Downloads { get; private set; }
        public Task<ScryfallBulkEntry> GetEntryAsync(string type, CancellationToken cancellationToken = default) => Task.FromResult(Entry);
        public Task DownloadAsync(ScryfallBulkEntry entry, string targetPath, CancellationToken cancellationToken = default)
        {
            Downloads++;
            File.WriteAllText(targetPath, "downloaded");
            return Task.CompletedTask;
        }
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);
}
