using Xunit;

// Why: the cases moved out of DeckFlow.Core.Tests relied on process-wide environment, working
// directories and per-test files, so the assembly keeps the non-parallel execution they had.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
