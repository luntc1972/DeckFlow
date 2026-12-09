using Polly;
using Polly.Registry;
using Polly.Timeout;

namespace DeckFlow.Core.Tests.TestDoubles;

internal sealed class RecordingPipelineProvider(string? timeoutPipeline = null) : ResiliencePipelineProvider<string>
{
    private readonly List<string> _requested = [];
    private readonly List<string> _executed = [];

    public IReadOnlyList<string> Requested => _requested;
    public IReadOnlyList<string> Executed => _executed;

    public override bool TryGetPipeline(string key, out ResiliencePipeline pipeline)
    {
        pipeline = ResiliencePipeline.Empty;
        return false;
    }

    public override bool TryGetPipeline<TResult>(string key, out ResiliencePipeline<TResult> pipeline)
    {
        _requested.Add(key);
        pipeline = new ResiliencePipelineBuilder<TResult>()
            .AddStrategy(_ => new RecordingStrategy(() =>
            {
                _executed.Add(key);
                if (key == timeoutPipeline)
                {
                    throw new TimeoutRejectedException();
                }
            }))
            .Build();
        return true;
    }

    private sealed class RecordingStrategy(Action onExecute) : ResilienceStrategy
    {
        protected override ValueTask<Outcome<TResult>> ExecuteCore<TResult, TState>(
            Func<ResilienceContext, TState, ValueTask<Outcome<TResult>>> callback,
            ResilienceContext context, TState state)
        {
            onExecute();
            return callback(context, state);
        }
    }
}
