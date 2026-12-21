using System.Text.Json;
using DeckFlow.Core.Integration;
using DeckFlow.Web.Services;
using Polly;
using Polly.Registry;
using RestSharp;

namespace DeckFlow.CLI.ScryfallBulk;

/// <summary>Throttled Scryfall bulk index and streaming download transport.</summary>
public sealed class ScryfallBulkDataClient : IScryfallBulkDataClient, IDisposable
{
    private readonly RestClient _client;
    private readonly ResiliencePipeline<RestResponse> _pipeline;
    private readonly bool _ownsClient;

    /// <summary>Creates a bulk client using the registered HTTP client and pipeline.</summary>
    public ScryfallBulkDataClient(IHttpClientFactory httpClientFactory, ResiliencePipelineProvider<string> pipelines)
        : this(new RestClient(httpClientFactory.CreateClient(ScryfallBulkPipeline.Name), disposeHttpClient: true), pipelines)
    {
        _ownsClient = true;
    }

    internal ScryfallBulkDataClient(RestClient client, ResiliencePipelineProvider<string> pipelines)
    {
        _client = client;
        _pipeline = pipelines.GetPipeline<RestResponse>(ScryfallBulkPipeline.Name);
    }

    /// <inheritdoc />
    public async Task<ScryfallBulkEntry> GetEntryAsync(string type, CancellationToken cancellationToken = default)
    {
        var response = await ExecuteAsync(_ => new RestRequest("https://api.scryfall.com/bulk-data"), cancellationToken);
        EnsureSuccess(response);
        try
        {
            using var document = JsonDocument.Parse(response.Content ?? "");
            foreach (var entry in document.RootElement.GetProperty("data").EnumerateArray())
            {
                if (RequiredString(entry, "type") == type)
                {
                    return new ScryfallBulkEntry(
                        type,
                        RequiredString(entry, "updated_at"),
                        RequiredString(entry, "jsonl_download_uri"),
                        entry.TryGetProperty("compressed_size", out var size) && size.ValueKind != JsonValueKind.Null
                            ? size.GetInt64() : null);
                }
            }
        }
        catch (Exception exception) when (OracleTagCommandFailures.IsInvalidJson(exception))
        {
            throw new FormatException($"Malformed Scryfall bulk metadata (/bulk-data): {exception.Message}", exception);
        }

        throw new ScryfallBulkTypeNotFoundException(type);
    }

    private static string RequiredString(JsonElement entry, string property) =>
        entry.GetProperty(property).GetString() ?? throw new FormatException($"Expected a non-null {property}.");

    /// <inheritdoc />
    public async Task DownloadAsync(ScryfallBulkEntry entry, string targetPath, CancellationToken cancellationToken = default)
    {
        var partial = targetPath + ".partial";
        try
        {
            var response = await ExecuteAsync(attemptToken =>
            {
                // Each throttle or pipeline retry starts with an empty partial file.
                using (File.Create(partial))
                {
                }

                return new RestRequest(entry.JsonlDownloadUri)
                {
                    CompletionOption = HttpCompletionOption.ResponseHeadersRead,
                    // Why: Body-copy failures propagate without retry; the partial is discarded
                    // and the existing target is preserved rather than retrying local I/O failures.
                    ResponseWriter = stream =>
                    {
                        using var output = File.Create(partial);
                        stream.CopyToAsync(output, attemptToken).GetAwaiter().GetResult();
                        return null;
                    },
                };
            }, cancellationToken);

            cancellationToken.ThrowIfCancellationRequested();
            EnsureSuccess(response);
            File.Move(partial, targetPath, overwrite: true);
        }
        finally
        {
            File.Delete(partial);
        }
    }

    private ValueTask<RestResponse> ExecuteAsync(Func<CancellationToken, RestRequest> createRequest, CancellationToken cancellationToken) =>
        _pipeline.ExecuteAsync(async pipelineToken =>
            await ScryfallThrottle.ExecuteAsync(ScryfallEndpoint.BulkData, async attemptToken =>
            {
                var request = createRequest(attemptToken);
                request.Timeout = ScryfallBulkPipeline.TotalTimeout;
                var response = await _client.ExecuteAsync(request, attemptToken);
                attemptToken.ThrowIfCancellationRequested();
                return response;
            }, pipelineToken), cancellationToken);

    private static void EnsureSuccess(RestResponse response)
    {
        if ((int)response.StatusCode is < 200 or >= 300 || response.ResponseStatus != ResponseStatus.Completed)
        {
            throw new HttpRequestException($"Scryfall returned HTTP {(int)response.StatusCode} ({response.StatusCode}), transport status {response.ResponseStatus}.",
                response.ErrorException, response.StatusCode);
        }
    }

    /// <summary>Disposes the internally created transport.</summary>
    public void Dispose()
    {
        if (_ownsClient)
        {
            _client.Dispose();
        }
    }
}
