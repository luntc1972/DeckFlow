using System.Net;
using DeckFlow.CLI.ScryfallBulk;
using DeckFlow.Core.Tests.CategoryKnowledgeApi;
using DeckFlow.Core.Integration;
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
    public async Task GetEntry_UsesThrottleBulkDataEndpoint()
    {
        using var services = Services();
        using var rest = Rest(_ => Reply(HttpStatusCode.OK,
            """{"data":[{"type":"oracle_tags","updated_at":"now","jsonl_download_uri":"https://data.scryfall.io/tags.gz"}]}"""));
        var before = ScryfallThrottle.GetLastCallUtc(ScryfallEndpoint.BulkData);
        await Client(rest, services).GetEntryAsync(Entry.Type);
        Assert.True(ScryfallThrottle.GetLastCallUtc(ScryfallEndpoint.BulkData) > before);
    }

    [Fact]
    public async Task GetEntry_UnknownType_Throws()
    {
        using var services = Services();
        using var rest = Rest(_ => Reply(HttpStatusCode.OK, """{"object":"list","data":[]}"""));
        await Assert.ThrowsAsync<ScryfallBulkTypeNotFoundException>(() => Client(rest, services).GetEntryAsync("missing"));
    }

    [Fact]
    public async Task Download_StreamsWithoutHttpClientBuffering()
    {
        using var services = Services();
        byte[] body = [0x1f, 0x8b, 0xff];
        using var content = new StreamingContent(new MemoryStream(body), body);
        using var rest = Rest(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        await Client(rest, services).DownloadAsync(Entry, Target);
        Assert.False(content.Buffered);
        Assert.Equal(body, File.ReadAllBytes(Target));
    }

    [Fact]
    public async Task Download_MidBodyFailure_IsNotRetriedAndPreservesTarget()
    {
        File.WriteAllText(Target, "existing");
        using var services = Services();
        var attempts = 0;
        using var rest = Rest(_ =>
        {
            attempts++;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StreamingContent(new FailingStream(), [1, 2, 3]),
            };
        });
        await Assert.ThrowsAnyAsync<IOException>(() => Client(rest, services).DownloadAsync(Entry, Target));
        Assert.Equal(1, attempts);
        Assert.Equal("existing", File.ReadAllText(Target));
        Assert.False(File.Exists(Target + ".partial"));
    }

    [Fact]
    public async Task Download_ReplacesExistingTarget()
    {
        File.WriteAllText(Target, "existing long body");
        using var services = Services();
        using var rest = Rest(_ => Reply(HttpStatusCode.OK, "new"));
        await Client(rest, services).DownloadAsync(Entry, Target);
        Assert.Equal("new", File.ReadAllText(Target));
    }

    [Fact]
    public async Task Download_TransportFailureThenOk_PipelineRetries()
    {
        using var services = Services();
        var attempts = 0;
        using var rest = Rest(_ => ++attempts == 1
            ? throw new HttpRequestException("Transport failed")
            : Reply(HttpStatusCode.OK, "ok"));
        await Client(rest, services).DownloadAsync(Entry, Target);
        Assert.Equal(2, attempts);
        Assert.Equal("ok", File.ReadAllText(Target));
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
        Assert.Equal(TimeSpan.FromMinutes(10), capture.Response.Request.Timeout);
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Cache_FailedDownload_DoesNotWriteSidecar(bool existing)
    {
        var sidecar = Path.Combine(_dir, "oracle_tags.updated_at");
        if (existing)
        {
            File.WriteAllText(Target, "existing");
            File.WriteAllText(sidecar, "stale");
        }
        var client = new FakeBulkClient(Entry) { DownloadError = new IOException("Download failed") };
        await Assert.ThrowsAsync<IOException>(() =>
            ScryfallBulkCache.EnsureAsync(client, Entry.Type, _dir, false));
        Assert.Equal(1, client.Downloads);
        if (existing)
            Assert.Equal("stale", File.ReadAllText(sidecar));
        else
            Assert.False(File.Exists(sidecar));
    }

    [Fact]
    public async Task Cache_StaleUpdatedAt_Downloads()
    {
        File.WriteAllText(Target, "existing");
        var sidecar = Path.Combine(_dir, "oracle_tags.updated_at");
        File.WriteAllText(sidecar, "stale");
        var client = new FakeBulkClient(Entry);
        await ScryfallBulkCache.EnsureAsync(client, Entry.Type, _dir, false);
        Assert.Equal(1, client.Downloads);
        Assert.Equal("downloaded", File.ReadAllText(Target));
        Assert.Equal(Entry.UpdatedAt, File.ReadAllText(sidecar));
    }

    [Fact]
    public async Task Cache_SameUpdatedAt_SkipsDownload()
    {
        File.WriteAllText(Target, "existing");
        File.WriteAllText(Path.Combine(_dir, "oracle_tags.updated_at"), Entry.UpdatedAt);
        var client = new FakeBulkClient(Entry);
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
        var client = new FakeBulkClient(Entry);
        await ScryfallBulkCache.EnsureAsync(client, Entry.Type, _dir, true, default);
        Assert.Equal(1, client.Downloads);
        Assert.Equal(Entry.UpdatedAt, File.ReadAllText(Path.Combine(_dir, "oracle_tags.updated_at")));
    }

    [Fact]
    public void Pipelines_ScryfallBulk_IsRegisteredByCliExtension()
    {
        using var services = Services();
        Assert.IsType<ScryfallBulkDataClient>(services.GetRequiredService<IScryfallBulkDataClient>());
        var pipeline = services.GetRequiredService<ResiliencePipelineProvider<string>>().GetPipeline<RestResponse>("scryfall-bulk");
        // Inspect the resolved strategy because asserting the configuration constant cannot detect wiring drift.
        // Polly.Testing and a fake time provider are not referenced by this project.
        var strategy = Assert.Single(PipelineObjects(pipeline),
            value => value.GetType().Name == "TimeoutResilienceStrategy");
        var timeout = Assert.Single(InstanceFields(strategy.GetType()),
            field => field.FieldType == typeof(TimeSpan));
        Assert.Equal(TimeSpan.FromMinutes(10), Assert.IsType<TimeSpan>(timeout.GetValue(strategy)));
        using var http = services.GetRequiredService<IHttpClientFactory>().CreateClient("scryfall-bulk");
        Assert.Equal(TimeSpan.FromMinutes(10), http.Timeout);
    }

    private static IEnumerable<System.Reflection.FieldInfo> InstanceFields(Type type)
    {
        for (Type? current = type; current is not null; current = current.BaseType)
            foreach (var field in current.GetFields(System.Reflection.BindingFlags.Instance
                | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic
                | System.Reflection.BindingFlags.DeclaredOnly))
                yield return field;
    }

    private static IEnumerable<object> PipelineObjects(object pipeline)
    {
        // Traverse only Polly implementation objects and collections, without invoking property getters.
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<object>();
        pending.Push(pipeline);
        while (pending.TryPop(out var value))
        {
            if (!seen.Add(value)) continue;
            if (value is System.Collections.IEnumerable items && value is not string)
            {
                foreach (var item in items)
                    if (item is not null) pending.Push(item);
            }
            if (value.GetType().Assembly != pipeline.GetType().Assembly) continue;
            yield return value;
            foreach (var field in InstanceFields(value.GetType()))
                if (field.GetValue(value) is { } child)
                    pending.Push(child);
        }
    }

    [Theory]
    [InlineData("{broken")]
    [InlineData("{}")]
    [InlineData("""{"data":[{"type":"oracle_tags","jsonl_download_uri":"https://example.test/tags"}]}""")]
    [InlineData("""{"data":[{"type":"oracle_tags","updated_at":null,"jsonl_download_uri":"https://example.test/tags"}]}""")]
    [InlineData("""{"data":[{"type":"oracle_tags","updated_at":"stamp","jsonl_download_uri":null}]}""")]
    public async Task InvalidMetadata_RunnerReturns2WithoutDownload(string metadata)
    {
        using var services = Services();
        var requests = 0;
        using var rest = Rest(request =>
        {
            requests++;
            Assert.Equal("https://api.scryfall.com/bulk-data", request.RequestUri!.AbsoluteUri);
            return Reply(HttpStatusCode.OK, metadata);
        });
        using var client = Client(rest, services);
        var map = Path.Combine(_dir, "map.json");
        var output = Path.Combine(_dir, "output");
        File.WriteAllText(map, """{"version":7,"entries":[],"denyTagIds":[]}""");

        using var stderr = new StringWriter();
        Assert.Equal(2, await DeckFlow.CLI.OracleTagIndexCommandRunner.RunAsync("2026-12-10", map, output, _dir,
            false, client, TextWriter.Null, stderr, CancellationToken.None));
        Assert.Contains("Malformed Scryfall bulk metadata", stderr.ToString());
        Assert.Equal(1, requests);
        Assert.False(Directory.Exists(output));
    }

    private static ServiceProvider Services() => new ServiceCollection().AddScryfallBulkPipeline().BuildServiceProvider();

    private static ScryfallBulkDataClient Client(RestClient rest, ServiceProvider services) =>
        new(rest, services.GetRequiredService<ResiliencePipelineProvider<string>>());

    private static RestClient Rest(Func<HttpRequestMessage, HttpResponseMessage> reply, Capture? capture = null) =>
        new(new RestClientOptions
        {
            ConfigureMessageHandler = _ => new StubHandler(reply),
            Interceptors = capture is null ? [] : [capture],
        });

    private static HttpResponseMessage Reply(HttpStatusCode status, string body)
    {
        var response = new HttpResponseMessage(status) { Content = new StringContent(body) };
        response.Headers.Add("X-Test", "yes");
        return response;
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

    private sealed class StreamingContent(Stream stream, byte[] body) : HttpContent
    {
        public bool Buffered { get; private set; }

        protected override Task SerializeToStreamAsync(Stream target, TransportContext? context)
        {
            Buffered = true;
            return target.WriteAsync(body).AsTask();
        }

        protected override Task<Stream> CreateContentReadStreamAsync() => Task.FromResult(stream);

        protected override Task<Stream> CreateContentReadStreamAsync(CancellationToken cancellationToken) =>
            Task.FromResult(stream);

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }

    private sealed class FailingStream : MemoryStream
    {
        public override async Task CopyToAsync(Stream destination, int bufferSize, CancellationToken cancellationToken)
        {
            await destination.WriteAsync(new byte[] { 1, 2 }, cancellationToken);
            throw new IOException("Mid-body failure");
        }
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);
}
