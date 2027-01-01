using System.Threading.Channels;
using DeckFlow.Web.Services;

namespace DeckFlow.Studio.Tests;

internal sealed class FakeCommanderCardFinder : ICommanderCardFinder
{
    internal CallLog<IReadOnlyList<string>, IReadOnlyList<string>> Colors { get; } = new();
    internal CallLog<(string Text, IReadOnlyList<string> Colors), IReadOnlyList<CommanderCardChoice>> Suggestions { get; } = new();
    internal CallLog<(IReadOnlyList<string> Names, IReadOnlyList<string> Colors), CommanderCardLookup> Resolutions { get; } = new();
    internal bool IgnoreCancellation { get; set; }

    public Task<IReadOnlyList<string>> GetColorIdentityAsync(
        IReadOnlyList<string> commanderNames, CancellationToken cancellationToken = default) =>
        Colors.Record(commanderNames, cancellationToken, IgnoreCancellation);

    public Task<IReadOnlyList<CommanderCardChoice>> SuggestAsync(
        string text, IReadOnlyList<string> colorIdentity, CancellationToken cancellationToken = default) =>
        Suggestions.Record((text, colorIdentity), cancellationToken, IgnoreCancellation);

    public Task<CommanderCardLookup> ResolveAsync(
        IReadOnlyList<string> names, IReadOnlyList<string> colorIdentity, CancellationToken cancellationToken = default) =>
        Resolutions.Record((names, colorIdentity), cancellationToken, IgnoreCancellation);

    internal sealed class CallLog<TInput, TResult>
    {
        private readonly Channel<Call<TInput, TResult>> _pending = Channel.CreateUnbounded<Call<TInput, TResult>>();
        private int _count;

        internal int Count => Volatile.Read(ref _count);

        internal async Task<Call<TInput, TResult>> NextAsync()
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            return await _pending.Reader.ReadAsync(timeout.Token);
        }

        internal Task<TResult> Record(TInput input, CancellationToken token, bool ignoreCancellation)
        {
            var call = new Call<TInput, TResult>(input, token);
            Interlocked.Increment(ref _count);
            _pending.Writer.TryWrite(call);
            return ignoreCancellation ? call.Completion.Task : call.Completion.Task.WaitAsync(token);
        }
    }

    internal sealed record Call<TInput, TResult>(TInput Input, CancellationToken Token)
    {
        internal TaskCompletionSource<TResult> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
