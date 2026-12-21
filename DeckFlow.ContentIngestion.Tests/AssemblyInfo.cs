using Xunit;

// Why: CliLlmDistillationServiceTests and CliLlmDistillationStatedRulesGoldenTests both temporarily
// modify the same process-wide CLI command environment variable, so the assembly runs serially.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
