using System.Net;
using DeckFlow.Core.Integration;
using DeckFlow.Web.Services.Http;
using Microsoft.Extensions.DependencyInjection;
using Polly.Registry;
using RestSharp;
using Xunit;

namespace DeckFlow.Web.Tests;

public sealed class MoxfieldApiDeckImporterPipelineTests
{
    [Fact]
    public async Task ImportWithSourceAsync_Forbidden_DoesNotRetryDirectRequest()
    {
        var services = new ServiceCollection();
        services.AddDeckFlowResiliencePipelines();
        using var serviceProvider = services.BuildServiceProvider();
        var provider = serviceProvider.GetRequiredService<ResiliencePipelineProvider<string>>();
        var directCalls = 0;
        var importer = new MoxfieldApiDeckImporter(provider, executeAsync: (request, _) =>
        {
            if (request.Resource.StartsWith("https://backend.commanderspellbook.com/", StringComparison.Ordinal))
            {
                return Task.FromResult(new RestResponse
                {
                    StatusCode = HttpStatusCode.OK,
                    ResponseStatus = ResponseStatus.Completed,
                    IsSuccessStatusCode = true,
                    Content = """{"commanders":[],"main":[]}""",
                });
            }

            directCalls++;
            return Task.FromResult(new RestResponse
            {
                StatusCode = HttpStatusCode.Forbidden,
                ResponseStatus = ResponseStatus.Completed,
            });
        });

        var result = await importer.ImportWithSourceAsync("https://www.moxfield.com/decks/test-deck-id");

        Assert.Equal(1, directCalls);
        Assert.Equal(MoxfieldImportSource.CommanderSpellbookFallback, result.Source);
    }
}
