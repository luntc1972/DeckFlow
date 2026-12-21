using Xunit;

// Why: migrated Core cases serialize on per-test SQLite files and process-wide configuration,
// so the assembly keeps the non-parallel execution they relied on.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
