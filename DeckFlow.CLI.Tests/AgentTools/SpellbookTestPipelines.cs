using DeckFlow.Core.Integration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Polly;
using Polly.Registry;
using RestSharp;

namespace DeckFlow.Core.Tests.AgentTools;

/// <summary>Gives each stubbed Spellbook host its own production-configured pipeline.</summary>
internal static class SpellbookTestPipelines
{
    /// <summary>Replaces the shared provider before the test host resolves the transport.</summary>
    internal static void UseIsolatedSpellbookPipeline(this IServiceCollection services, TimeProvider? clock = null)
    {
        var registry = new ResiliencePipelineRegistry<string>();
        registry.GetOrAddPipeline<RestResponse>("spellbook", builder =>
        {
            builder.TimeProvider = clock ?? TimeProvider.System;
            ResiliencePipelineFactory.BuildSpellbook(builder);
        });
        var shared = services.LastOrDefault(descriptor => descriptor.ServiceType == typeof(ResiliencePipelineProvider<string>))
            ?.ImplementationInstance as ResiliencePipelineProvider<string>;
        services.RemoveAll<ResiliencePipelineProvider<string>>();
        services.AddSingleton<ResiliencePipelineProvider<string>>(
            shared is null ? registry : new SpellbookOnlyProvider(registry, shared));
    }

    /// <summary>Routes Spellbook to the test registry and preserves the host's other provider pipelines.</summary>
    private sealed class SpellbookOnlyProvider(
        ResiliencePipelineRegistry<string> registry, ResiliencePipelineProvider<string> shared)
        : ResiliencePipelineProvider<string>
    {
        public override bool TryGetPipeline(string key, out ResiliencePipeline pipeline)
        {
            var provider = key == "spellbook" ? registry : shared;
            var found = provider.TryGetPipeline(key, out var candidate);
            pipeline = candidate ?? ResiliencePipeline.Empty;
            return found;
        }

        public override bool TryGetPipeline<TResult>(string key, out ResiliencePipeline<TResult> pipeline)
        {
            var provider = key == "spellbook" ? registry : shared;
            var found = provider.TryGetPipeline<TResult>(key, out var candidate);
            pipeline = candidate ?? ResiliencePipeline<TResult>.Empty;
            return found;
        }
    }
}
