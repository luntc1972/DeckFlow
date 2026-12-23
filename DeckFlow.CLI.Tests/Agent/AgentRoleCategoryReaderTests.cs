using DeckFlow.CLI.Agent;
using DeckFlow.CLI.CategoryKnowledgeApi;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Reporting;

namespace DeckFlow.Core.Tests.Agent;

public sealed class AgentRoleCategoryReaderTests
{
    [Theory]
    [InlineData(250, 1)]
    [InlineData(251, 2)]
    public async Task GetCategoriesForNamesAsync_DeckNamesAcrossBatchBoundary_FiltersAndBatches(int count, int batches)
    {
        var names = Names(count);
        var requests = new List<string[]>();
        var source = new BatchSource((batch, _) =>
        {
            requests.Add(batch.ToArray());
            return Task.FromResult(Answer(batch));
        });
        var reader = new AgentRoleCategoryReader(null, _ => Task.FromResult<ICategoryKnowledgeReader?>(source),
            names.ToHashSet(StringComparer.OrdinalIgnoreCase), TimeProvider.System);

        var result = await reader.GetCategoriesForNamesAsync([.. names, "Candidate", names[0].ToUpperInvariant()],
            CategoryLookupOptions.CutLabMeaningful);

        Assert.Equal(batches, requests.Count);
        Assert.Equal(names, requests.SelectMany(batch => batch).ToArray());
        Assert.All(requests, batch => Assert.InRange(batch.Length, 1, 250));
        Assert.Empty(result["Candidate"]);
    }

    [Fact]
    public async Task GetCategoriesForNamesAsync_SecondBatchFails_DiscardsFirstBatchAndSanitizesException()
    {
        var names = Names(251);
        var count = 0;
        var source = new BatchSource((batch, _) => ++count == 1
            ? Task.FromResult(Answer(batch))
            : throw new InvalidOperationException("key-canary /path-canary", new Exception("key-canary /path-canary")));
        var reader = new AgentRoleCategoryReader(null, _ => Task.FromResult<ICategoryKnowledgeReader?>(source), names.ToHashSet(), TimeProvider.System);

        var error = await Assert.ThrowsAsync<CategoryKnowledgeUnavailableException>(
            () => reader.GetCategoriesForNamesAsync(names));

        Assert.Equal(2, count);
        Assert.Equal(CategoryKnowledgeUnavailableReason.BadResponse, error.Reason);
        Assert.Null(error.InnerException);
        Assert.DoesNotContain("canary", error.ToString());
    }

    [Fact]
    public async Task GetCategoriesForNamesAsync_SecondBatchHangs_UsesRemainingLookupBudget()
    {
        var clock = new ManualClock();
        var names = Names(251);
        var count = 0;
        var never = new TaskCompletionSource<IReadOnlyDictionary<string, IReadOnlyList<string>>>();
        var source = new BatchSource((batch, _) =>
        {
            if (++count == 1)
            {
                clock.Advance(TimeSpan.FromSeconds(7));
                return Task.FromResult(Answer(batch));
            }

            return never.Task;
        });
        var reader = new AgentRoleCategoryReader(null, _ => Task.FromResult<ICategoryKnowledgeReader?>(source), names.ToHashSet(), clock);

        var lookup = reader.GetCategoriesForNamesAsync(names);
        Assert.Equal(2, count);
        clock.Advance(TimeSpan.FromSeconds(2));
        Assert.False(lookup.IsCompleted);
        clock.Advance(TimeSpan.FromSeconds(1));

        var error = await Assert.ThrowsAsync<CategoryKnowledgeUnavailableException>(() => lookup);
        Assert.Equal(CategoryKnowledgeUnavailableReason.Timeout, error.Reason);
    }

    /// <summary>Verifies that time spent on the local source reduces the time available to the API.</summary>
    [Fact]
    public async Task GetCategoriesForNamesAsync_LocalFailsAfterSevenSeconds_CancelsApiAfterThreeMoreSeconds()
    {
        var clock = new ManualClock();
        var local = new BatchSource((_, _) =>
        {
            clock.Advance(TimeSpan.FromSeconds(7));
            throw new InvalidOperationException("Local categories unavailable.");
        });
        var pending = new TaskCompletionSource<IReadOnlyDictionary<string, IReadOnlyList<string>>>();
        var apiToken = CancellationToken.None;
        var apiEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var api = new BatchSource((_, token) =>
        {
            apiToken = token;
            apiEntered.SetResult();
            return pending.Task;
        });
        var reader = new AgentRoleCategoryReader(local, _ => Task.FromResult<ICategoryKnowledgeReader?>(api),
            new HashSet<string> { "Island" }, clock);

        var lookup = reader.GetCategoriesForNamesAsync(["Island"]);
        // Why: The local source runs on the thread pool, so the API source is entered later.
        await apiEntered.Task.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.True(apiToken.CanBeCanceled);
        clock.Advance(TimeSpan.FromSeconds(2));
        Assert.False(apiToken.IsCancellationRequested);
        Assert.False(lookup.IsCompleted);
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.True(apiToken.IsCancellationRequested);
        pending.SetCanceled(apiToken);

        var error = await Assert.ThrowsAsync<CategoryKnowledgeUnavailableException>(() => lookup);
        Assert.Equal(CategoryKnowledgeUnavailableReason.Timeout, error.Reason);
    }

    [Fact]
    public async Task GetCategoriesForNamesAsync_CallerCancels_DoesNotTryRemote()
    {
        using var cancellation = new CancellationTokenSource();
        var source = new BatchSource((_, token) =>
        {
            cancellation.Cancel();
            token.ThrowIfCancellationRequested();
            throw new InvalidOperationException();
        });
        var remoteCalls = 0;
        var reader = new AgentRoleCategoryReader(source, _ =>
        {
            remoteCalls++;
            return Task.FromResult<ICategoryKnowledgeReader?>(null);
        }, new HashSet<string> { "Island" }, TimeProvider.System);

        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => reader.GetCategoriesForNamesAsync(["Island"], cancellation.Token));

        Assert.Equal(cancellation.Token, error.CancellationToken);
        Assert.Equal(0, remoteCalls);
    }

    private static string[] Names(int count) => Enumerable.Range(0, count).Select(i => $"Card {i}").ToArray();

    private static IReadOnlyDictionary<string, IReadOnlyList<string>> Answer(IEnumerable<string> names) =>
        names.ToDictionary(name => name, _ => (IReadOnlyList<string>)new[] { "Recursion" });

    internal sealed class ManualClock : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        private ManualTimer? _timer;

        public override DateTimeOffset GetUtcNow() => _now;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            _timer = new ManualTimer(callback, state, _now + dueTime);
            return _timer;
        }

        internal void Advance(TimeSpan elapsed)
        {
            _now += elapsed;
            _timer?.FireIfDue(_now);
        }

        private sealed class ManualTimer(TimerCallback callback, object? state, DateTimeOffset due) : ITimer
        {
            private bool _disposed;

            public bool Change(TimeSpan dueTime, TimeSpan period) => throw new NotSupportedException();

            internal void FireIfDue(DateTimeOffset now)
            {
                if (!_disposed && now >= due)
                {
                    _disposed = true;
                    callback(state);
                }
            }

            public void Dispose() => _disposed = true;

            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }

    internal sealed class BatchSource(
        Func<IReadOnlyCollection<string>, CancellationToken, Task<IReadOnlyDictionary<string, IReadOnlyList<string>>>> read)
        : ICategoryKnowledgeReader
    {
        public Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> GetCategoriesForNamesAsync(
            IReadOnlyCollection<string> cardNames, CancellationToken cancellationToken = default) => read(cardNames, cancellationToken);

        public Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> GetCategoriesForNamesAsync(
            IReadOnlyCollection<string> cardNames, CategoryLookupOptions options,
            CancellationToken cancellationToken = default) => read(cardNames, cancellationToken);

        public Task<IReadOnlyList<CategoryKnowledgeRow>> GetCategoryRowsAsync(string cardName, string? boardFilter = null,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<IReadOnlyList<CategoryKnowledgeRow>> GetCategoryRowsForCommanderAsync(string commanderName,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<IReadOnlyList<CategoryKnowledgeRow>> GetCategoryRowsForCommanderAsync(string commanderName, int maxRows,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<IReadOnlyDictionary<string, int>> GetCategoryDeckCountsForCommanderAsync(string commanderName,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<int> GetProcessedDeckCountAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<int> GetCommanderDeckCountAsync(string commanderName, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<string>> GetCategoriesAsync(string cardName, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlyDictionary<string, int>> GetCategoryDeckCountsAsync(string cardName,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<IReadOnlyDictionary<string, IReadOnlyList<BoardCategoryRole>>> GetBoardRolesForNamesAsync(
            IReadOnlyCollection<string> cardNames, string board, CategoryLookupOptions? options = null,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<CardDeckTotals> GetCardDeckTotalsAsync(string cardName, string? boardFilter = null,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
