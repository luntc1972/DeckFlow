using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Polly;
using Polly.Registry;
using RestSharp;

namespace DeckFlow.Core.Integration;

/// <summary>Registers named Polly pipelines and exposes their shared provider through dependency injection.</summary>
internal static class DeckFlowResiliencePipelineRegistry
{
    private static readonly ResiliencePipelineRegistry<string> Registry = new();
    private static readonly ResiliencePipelineProvider<string> Provider = new DeckFlowResiliencePipelineProvider(Registry);

    public static IServiceCollection Register(IServiceCollection services)
    {
        // TryAddSingleton (not a process-global `registered` flag) so EVERY IServiceCollection
        // that calls AddDeckFlowResiliencePipelines receives the registration. The old static
        // guard registered into only the first container in the process — harmless for the
        // single app host, but it silently left later containers (e.g. per-test ones) without
        // a provider. The shared static Registry/Provider hold the pipelines either way.
        services.TryAddSingleton(Registry);
        services.TryAddSingleton<ResiliencePipelineProvider<string>>(Provider);

        return services;
    }

    public static IServiceCollection AddResiliencePipeline<TKey, TResult>(
        IServiceCollection services,
        string key,
        Action<ResiliencePipelineBuilder<TResult>> configure) where TResult : RestResponse
    {
        Register(services);
        Registry.GetOrAddPipeline(key, configure);
        return services;
    }

    /// <summary>Resolves named typed and untyped Polly pipelines from DeckFlow's shared registry.</summary>
    private sealed class DeckFlowResiliencePipelineProvider(ResiliencePipelineRegistry<string> registry) : ResiliencePipelineProvider<string>
    {
        public override bool TryGetPipeline(string key, out ResiliencePipeline pipeline)
        {
            var found = registry.TryGetPipeline(key, out var candidate);
            pipeline = candidate!;
            return found;
        }

        public override bool TryGetPipeline<TResult>(string key, out ResiliencePipeline<TResult> pipeline)
        {
            var found = registry.TryGetPipeline<TResult>(key, out var candidate);
            pipeline = candidate!;
            return found;
        }
    }
}
