using Polly;
using Polly.Registry;
using RestSharp;

namespace DeckFlow.Core.Tests.CategoryKnowledgeApi;

/// <summary>
/// Serves explicitly built pipelines by name, so tests can use short timings without touching the shared registry.
/// </summary>
internal sealed class TestPipelineProvider(params (string Name, ResiliencePipeline<RestResponse> Pipeline)[] pipelines) : ResiliencePipelineProvider<string>
{
    public override bool TryGetPipeline(string key, out ResiliencePipeline pipeline)
    {
        pipeline = ResiliencePipeline.Empty;
        return false;
    }

    public override bool TryGetPipeline<TResult>(string key, out ResiliencePipeline<TResult> pipeline)
    {
        foreach (var entry in pipelines)
        {
            if (entry.Name == key && entry.Pipeline is ResiliencePipeline<TResult> typed)
            {
                pipeline = typed;
                return true;
            }
        }

        pipeline = ResiliencePipeline<TResult>.Empty;
        return false;
    }
}
