using System.Text;
using System.Text.Json;
using DeckFlow.ContentIngestion;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Knowledge;
using Xunit;

namespace DeckFlow.ContentIngestion.Tests;

public sealed class CliLlmDistillationServiceTests
{
    private const string ValidOverride = "[\"wsl.exe\",\"claude\",\"-p\",\"{instruction}\",\"--output-format\",\"json\",\"--allowedTools\",\"\"]";

    [Fact]
    public void BuildStartInfo_PinsStandardStreamEncodingsToUtf8()
    {
        // Guards against CP437/OEM mojibake: redirected streams left unset default to
        // Console.OutputEncoding on Windows, mangling the child CLI's UTF-8 output.
        var spec = new CliCommandSpec("claude", ["-p", "prompt"], CliEnvelopeKind.ClaudeJson);

        var startInfo = CliLlmDistillationService.BuildStartInfo(spec);

        Assert.Equal(65001, startInfo.StandardOutputEncoding!.CodePage);
        Assert.Equal(65001, startInfo.StandardErrorEncoding!.CodePage);
        Assert.True(startInfo.RedirectStandardOutput);
        Assert.True(startInfo.RedirectStandardError);
        Assert.True(startInfo.RedirectStandardInput);
        Assert.False(startInfo.UseShellExecute);
        Assert.Equal(new[] { "-p", "prompt" }, startInfo.ArgumentList);
    }

    [Fact]
    public async Task Summarize_CleanJsonClaudeEnvelope_ReturnsSummaryAndZeroUsage()
    {
        var stdout = new Queue<string>([ClaudeEnvelope("""{"summary":"Build around sacrifice payoffs."}""")]);
        var service = CreateService(stdout);

        var result = await WithCommandOverrideAsync(
            ValidOverride,
            () => service.SummarizeAsync("transcript"));

        Assert.Equal("Build around sacrifice payoffs.", result.Summary);
        Assert.Equal(new TokenUsage(0, 0), result.Usage);
    }

    [Fact]
    public async Task Summarize_FencedJsonInsideResult_StripsFence()
    {
        var stdout = new Queue<string>([ClaudeEnvelope("```json\n{\"summary\":\"Fence stripped.\"}\n```")]);
        var service = CreateService(stdout);

        var result = await WithCommandOverrideAsync(
            ValidOverride,
            () => service.SummarizeAsync("transcript"));

        Assert.Equal("Fence stripped.", result.Summary);
    }

    [Fact]
    public async Task Summarize_ClaudeEnvelopeUnwrapsResult()
    {
        var stdout = new Queue<string>([ClaudeEnvelope("""{"summary":"Envelope unwrapped."}""")]);
        var service = CreateService(stdout);

        var result = await WithCommandOverrideAsync(
            ValidOverride,
            () => service.SummarizeAsync("transcript"));

        Assert.Equal("Envelope unwrapped.", result.Summary);
    }

    [Fact]
    public async Task Summarize_WrapperProseAndBraceInString_ExtractsSingleBalancedObject()
    {
        var stdout = new Queue<string>(
        [
            ClaudeEnvelope("""Here is the result: {"summary":"a {brace} inside the string"} thanks!""")
        ]);
        var service = CreateService(stdout);

        var result = await WithCommandOverrideAsync(
            ValidOverride,
            () => service.SummarizeAsync("transcript"));

        Assert.Equal("a {brace} inside the string", result.Summary);
    }

    [Fact]
    public async Task Summarize_MissingRequiredField_ReturnsEmptySummaryWithoutRetry()
    {
        var stdout = new Queue<string>([ClaudeEnvelope("""{"not_summary":"x"}""")]);
        var service = CreateService(stdout);

        var result = await WithCommandOverrideAsync(
            ValidOverride,
            () => service.SummarizeAsync("transcript"));

        Assert.Equal(string.Empty, result.Summary);
        Assert.Empty(stdout);
    }

    [Fact]
    public async Task Summarize_GarbageThenValid_RetriesAndSucceeds()
    {
        var stdout = new Queue<string>(
        [
            ClaudeEnvelope("not json"),
            ClaudeEnvelope("""{"summary":"Recovered."}""")
        ]);
        var service = CreateService(stdout);

        var result = await WithCommandOverrideAsync(
            ValidOverride,
            () => service.SummarizeAsync("transcript"));

        Assert.Equal("Recovered.", result.Summary);
        Assert.Empty(stdout);
    }

    [Fact]
    public async Task Summarize_PersistentGarbage_ThrowsAfterThreeAttempts()
    {
        var stdout = new Queue<string>(
        [
            ClaudeEnvelope("not json"),
            ClaudeEnvelope("still not json"),
            ClaudeEnvelope("never json")
        ]);
        var service = CreateService(stdout);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => WithCommandOverrideAsync(ValidOverride, () => service.SummarizeAsync("transcript")));

        Assert.Contains("failed after 3 attempts", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(stdout);
    }

    [Fact]
    public async Task ClassifyAsync_KeepVerdict_ReturnsKeep()
    {
        var stdout = new Queue<string>([ClaudeEnvelope("""{"verdict":"keep","reason":"deckbuilding philosophy"}""")]);
        var service = CreateService(stdout);

        var result = await WithCommandOverrideAsync(
            ValidOverride,
            () => service.ClassifyAsync("transcript"));

        Assert.Equal("keep", result.Verdict);
        Assert.Equal("deckbuilding philosophy", result.Reason);
    }

    [Fact]
    public async Task ClassifyAsync_DropVerdict_ReturnsDrop()
    {
        var stdout = new Queue<string>([ClaudeEnvelope("""{"verdict":"drop","reason":"trivia"}""")]);
        var service = CreateService(stdout);

        var result = await WithCommandOverrideAsync(
            ValidOverride,
            () => service.ClassifyAsync("transcript"));

        Assert.Equal("drop", result.Verdict);
        Assert.Equal("trivia", result.Reason);
    }

    [Fact]
    public async Task Summarize_ClaudeIsError_ThrowsSanitizedNoResultBody()
    {
        const string sentinel = "SECRET_TRANSCRIPT_SENTINEL";
        var stdout = new Queue<string>(
        [
            ClaudeEnvelope($"error includes {sentinel}", isError: true),
            ClaudeEnvelope($"error includes {sentinel}", isError: true),
            ClaudeEnvelope($"error includes {sentinel}", isError: true)
        ]);
        var service = CreateService(stdout);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => WithCommandOverrideAsync(ValidOverride, () => service.SummarizeAsync("transcript")));

        Assert.DoesNotContain(sentinel, exception.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExtractClips_ValidPayload_ReturnsClipsAndZeroUsage()
    {
        var stdout = new Queue<string>(
        [
            ClaudeEnvelope(
                """{"clips":[{"timestamp_seconds":120,"excerpt":"Use the commander as a draw engine."},{"timestamp_seconds":null,"excerpt":"Protect the combo turn."},{"timestamp_seconds":480,"excerpt":"Close with a sacrifice loop."}]}""")
        ]);
        var service = CreateService(stdout);

        var result = await WithCommandOverrideAsync(
            ValidOverride,
            () => service.ExtractClipsAsync("transcript"));

        Assert.Equal(3, result.Clips.Count);
        Assert.Equal(120, result.Clips[0].TimestampSeconds);
        Assert.Null(result.Clips[1].TimestampSeconds);
        Assert.Equal(new TokenUsage(0, 0), result.Usage);
    }

    [Fact]
    public async Task Summarize_LongSummary_TruncatesWithoutRetry()
    {
        var longSummary = string.Join(" ", Enumerable.Range(1, 401).Select(index => $"word{index}"));
        var stdout = new Queue<string>([ClaudeEnvelope($$"""{"summary":"{{longSummary}}"}""")]);
        var service = CreateService(stdout);

        var result = await WithCommandOverrideAsync(
            ValidOverride,
            () => service.SummarizeAsync("transcript"));

        Assert.Equal(400, DistillationValidation.CountWords(result.Summary));
        Assert.DoesNotContain("word401", result.Summary, StringComparison.Ordinal);
        Assert.Empty(stdout);
    }

    [Fact]
    public async Task ExtractClips_InvalidCountAndNegativeTimestamp_SanitizesWithoutRetry()
    {
        var stdout = new Queue<string>(
        [
            ClaudeEnvelope(
                $$"""{"clips":{{OverlongClipsJson()}}}""")
        ]);
        var service = CreateService(stdout);

        var result = await WithCommandOverrideAsync(
            ValidOverride,
            () => service.ExtractClipsAsync("transcript"));

        Assert.Equal(15, result.Clips.Count);
        Assert.Equal(Enumerable.Range(1, 15).Select(index => (int?)(index * 10)), result.Clips.Select(clip => clip.TimestampSeconds));
        Assert.Empty(stdout);
    }

    [Fact]
    public async Task InferTags_ValidPayload_ReturnsTagsAndZeroUsage()
    {
        var stdout = new Queue<string>([ClaudeEnvelope(ValidTagsJson())]);
        var service = CreateService(stdout);

        var result = await WithCommandOverrideAsync(
            ValidOverride,
            () => service.InferTagsAsync("transcript"));

        Assert.Equal(["aristocrats"], result.Archetype);
        Assert.Equal(["High-Power"], result.Bracket);
        Assert.Equal(["draw", "win-cons"], result.CardCategory);
        Assert.Equal(new TokenUsage(0, 0), result.Usage);
    }

    [Fact]
    public async Task InferTags_VocabInvalidAndDuplicate_SanitizesWithoutRetry()
    {
        var stdout = new Queue<string>(
        [
            ClaudeEnvelope("""{"archetype":["banana","Aristocrats","ARISTOCRATS","tokens"],"bracket":["High-Power","high-power","Optimized"],"card_category":["artifacts","draw","DRAW","ramp"]}""")
        ]);
        var service = CreateService(stdout);

        var result = await WithCommandOverrideAsync(
            ValidOverride,
            () => service.InferTagsAsync("transcript"));

        Assert.Equal(["aristocrats", "tokens"], result.Archetype);
        Assert.Equal(["High-Power"], result.Bracket);
        Assert.Equal(["draw", "ramp"], result.CardCategory);
        Assert.Empty(stdout);
    }

    [Fact]
    public async Task InferTags_AllInvalidOrNullArrays_ReturnsEmptyLists()
    {
        var stdout = new Queue<string>(
        [
            ClaudeEnvelope("""{"archetype":null,"bracket":["Optimized"],"card_category":[" ","tempo"]}""")
        ]);
        var service = CreateService(stdout);

        var result = await WithCommandOverrideAsync(
            ValidOverride,
            () => service.InferTagsAsync("transcript"));

        Assert.Empty(result.Archetype);
        Assert.Empty(result.Bracket);
        Assert.Empty(result.CardCategory);
        Assert.Empty(stdout);
    }

    [Fact]
    public async Task ExtractCombinedAsync_CombinedPayload_UsesCombinedInstructionAndSanitizesResult()
    {
        CliCommandSpec? capturedSpec = null;
        var longSummary = string.Join(" ", Enumerable.Range(1, 401).Select(index => $"word{index}"));
        var service = new CliLlmDistillationService(
            "claude",
            (spec, _, _) =>
            {
                capturedSpec = spec;
                return Task.FromResult(ClaudeEnvelope($$"""
                    {"summary":"{{longSummary}}","principles":[{"timestamp_seconds":901,"heading":"Test without the commander","body":"- Can the deck still function?\n- Can it still win?"}],"clips":{{OverlongClipsJson()}},"archetype":["banana","Aristocrats","ARISTOCRATS","tokens"],"bracket":["High-Power","high-power","Optimized"],"card_category":["artifacts","draw","DRAW","ramp"]}
                    """));
            });

        var result = await WithCommandOverrideAsync(
            ValidOverride,
            () => service.ExtractCombinedAsync("transcript"));

        Assert.NotNull(capturedSpec);
        var arguments = capturedSpec.ArgumentList.ToArray();
        var promptIndex = Array.IndexOf(arguments, "-p") + 1;
        Assert.True(promptIndex > 0);
        Assert.StartsWith(DistillationSchemas.CombinedSystemPrompt, arguments[promptIndex], StringComparison.Ordinal);
        Assert.Contains(DistillationSchemas.CombinedSchema, arguments[promptIndex], StringComparison.Ordinal);
        Assert.Equal(
            new PrincipleItem(901, "Test without the commander", "- Can the deck still function?\n- Can it still win?"),
            Assert.Single(result.Principles));
        Assert.Equal(400, DistillationValidation.CountWords(result.Summary));
        Assert.Equal(15, result.Clips.Count);
        Assert.Equal(Enumerable.Range(1, 15).Select(index => (int?)(index * 10)), result.Clips.Select(clip => clip.TimestampSeconds));
        Assert.Equal(["aristocrats", "tokens"], result.Archetype);
        Assert.Equal(["High-Power"], result.Bracket);
        Assert.Equal(["draw", "ramp"], result.CardCategory);
        Assert.Equal(new TokenUsage(0, 0), result.Usage);
    }

    [Theory]
    [InlineData("")]
    [InlineData(",\"principles\":null")]
    public async Task ExtractCombinedAsync_MissingOrNullPrinciples_ReturnsEmptyList(string principlesProperty)
    {
        var payload = $$"""{"summary":"A deck-building summary","clips":[],"archetype":[],"bracket":[],"card_category":[]{{principlesProperty}}}""";
        var stdout = new Queue<string>([ClaudeEnvelope(payload)]);
        var service = CreateService(stdout);

        var result = await WithCommandOverrideAsync(
            ValidOverride,
            () => service.ExtractCombinedAsync("transcript"));

        Assert.Empty(result.Principles);
        Assert.Empty(stdout);
    }

    [Fact]
    public async Task Summarize_RunnerHangs_TimesOutWithoutHanging()
    {
        var service = new CliLlmDistillationService(
            "claude",
            async (_, _, ct) =>
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, ct);
                return string.Empty;
            },
            TimeSpan.FromMilliseconds(20));

        var call = WithCommandOverrideAsync(
            ValidOverride,
            () => service.SummarizeAsync("transcript", CancellationToken.None));
        var completed = await Task.WhenAny(call, Task.Delay(TimeSpan.FromSeconds(2)));

        Assert.Same(call, completed);
        var exception = await Assert.ThrowsAsync<TimeoutException>(() => call);
        Assert.Contains("3 attempts", exception.Message);
        Assert.Contains("00:00:00.020", exception.Message);
    }

    [Fact]
    public async Task Summarize_RunnerHangs_CallerNoneStillTimesOut()
    {
        var service = new CliLlmDistillationService(
            "claude",
            async (_, _, ct) =>
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, ct);
                return string.Empty;
            },
            TimeSpan.FromMilliseconds(20));

        var call = WithCommandOverrideAsync(
            ValidOverride,
            () => service.SummarizeAsync("transcript"));
        var completed = await Task.WhenAny(call, Task.Delay(TimeSpan.FromSeconds(2)));

        Assert.Same(call, completed);
        var exception = await Assert.ThrowsAsync<TimeoutException>(() => call);
        Assert.Contains("3 attempts", exception.Message);
        Assert.Contains("00:00:00.020", exception.Message);
    }

    [Fact]
    public async Task Summarize_FirstAttemptTimesOut_RetriesWithFreshTimeout()
    {
        var attempts = 0;
        var service = new CliLlmDistillationService(
            "claude",
            async (_, _, ct) =>
            {
                if (++attempts == 1)
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, ct);
                }

                ct.ThrowIfCancellationRequested();
                return ClaudeEnvelope("""{"summary":"Recovered."}""");
            },
            TimeSpan.FromMilliseconds(20));

        var call = WithCommandOverrideAsync(ValidOverride, () => service.SummarizeAsync("transcript"));
        Assert.Same(call, await Task.WhenAny(call, Task.Delay(TimeSpan.FromSeconds(2))));
        var result = await call;
        Assert.Equal("Recovered.", result.Summary);
        Assert.Equal(2, attempts);
    }

    [Fact]
    public async Task Summarize_CallerCancelsHangingRunner_DoesNotRetry()
    {
        using var callerCts = new CancellationTokenSource();
        var attempts = 0;
        var service = new CliLlmDistillationService(
            "claude",
            async (_, _, ct) =>
            {
                attempts++;
                callerCts.Cancel();
                await Task.Delay(Timeout.InfiniteTimeSpan, ct);
                return string.Empty;
            },
            TimeSpan.FromSeconds(10));

        var call = WithCommandOverrideAsync(
            ValidOverride, () => service.SummarizeAsync("transcript", callerCts.Token));
        Assert.Same(call, await Task.WhenAny(call, Task.Delay(TimeSpan.FromSeconds(2))));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call);
        Assert.Equal(1, attempts);
    }

    [Fact]
    public async Task BuildSpec_JsonArrayOverrideWithPlaceholder_SubstitutesInstructionAtPosition()
    {
        CliCommandSpec? capturedSpec = null;
        string? capturedStdin = null;
        var service = new CliLlmDistillationService(
            "claude",
            (spec, stdin, _) =>
            {
                capturedSpec = spec;
                capturedStdin = stdin;
                return Task.FromResult(ClaudeEnvelope("""{"summary":"Captured."}"""));
            });

        await WithCommandOverrideAsync(
            ValidOverride,
            () => service.SummarizeAsync("transcript"));

        Assert.NotNull(capturedSpec);
        Assert.Equal("wsl.exe", capturedSpec.FileName);
        Assert.Equal("transcript", capturedStdin);
        var arguments = capturedSpec.ArgumentList.ToArray();
        var promptIndex = Array.IndexOf(arguments, "-p") + 1;
        Assert.True(promptIndex > 0);
        Assert.StartsWith(DistillationSchemas.SummarySystemPrompt, arguments[promptIndex], StringComparison.Ordinal);
        Assert.Contains(DistillationSchemas.SummarySchema, arguments[promptIndex], StringComparison.Ordinal);
    }

    [Fact]
    public async Task BuildSpec_JsonArrayOverride_PreservesEmptyAllowedToolsArg()
    {
        CliCommandSpec? capturedSpec = null;
        var service = new CliLlmDistillationService(
            "claude",
            (spec, _, _) =>
            {
                capturedSpec = spec;
                return Task.FromResult(ClaudeEnvelope("""{"summary":"Captured."}"""));
            });

        await WithCommandOverrideAsync(
            ValidOverride,
            () => service.SummarizeAsync("transcript"));

        Assert.NotNull(capturedSpec);
        var arguments = capturedSpec.ArgumentList.ToArray();
        var allowedToolsIndex = Array.IndexOf(arguments, "--allowedTools");
        Assert.True(allowedToolsIndex >= 0);
        Assert.Equal(string.Empty, arguments[allowedToolsIndex + 1]);
    }

    [Fact]
    public async Task BuildSpec_OverrideNonJson_ThrowsLlmCliConfigurationException()
        => await AssertBadOverrideThrowsConfigExceptionAsync("not json");

    [Fact]
    public async Task BuildSpec_OverrideMissingPlaceholder_ThrowsLlmCliConfigurationException()
        => await AssertBadOverrideThrowsConfigExceptionAsync("[\"wsl.exe\",\"claude\",\"-p\"]");

    [Fact]
    public async Task BuildSpec_OverrideDuplicatePlaceholder_ThrowsLlmCliConfigurationException()
        => await AssertBadOverrideThrowsConfigExceptionAsync("[\"wsl.exe\",\"claude\",\"-p\",\"{instruction}\",\"{instruction}\"]");

    [Fact]
    public async Task BuildSpec_OverrideEmptyArray_ThrowsLlmCliConfigurationException()
        => await AssertBadOverrideThrowsConfigExceptionAsync("[]");

    private static CliLlmDistillationService CreateService(Queue<string> stdoutQueue, TimeSpan? timeout = null)
        => new(
            "claude",
            (_, _, _) => Task.FromResult(stdoutQueue.Dequeue()),
            timeout);

    private static async Task AssertBadOverrideThrowsConfigExceptionAsync(string overrideValue)
    {
        var invocations = 0;
        var service = new CliLlmDistillationService(
            "claude",
            (_, _, _) =>
            {
                invocations++;
                return Task.FromResult(ClaudeEnvelope("""{"summary":"Should not run."}"""));
            });

        var exception = await Assert.ThrowsAsync<LlmCliConfigurationException>(
            () => WithCommandOverrideAsync(overrideValue, () => service.SummarizeAsync("transcript")));

        Assert.Equal(0, invocations);
        Assert.Contains(CliLlmDistillationService.CliCommandEnvironmentKey, exception.Message, StringComparison.Ordinal);
    }

    private static string OverlongClipsJson()
        => JsonSerializer.Serialize(Enumerable.Range(1, 16)
            .Select(index => new { timestamp_seconds = index * 10, excerpt = $"Clip {index}" })
            .Prepend(new { timestamp_seconds = -5, excerpt = "drop" }));

    private static string ClaudeEnvelope(string result, bool isError = false)
        => JsonSerializer.Serialize(new
        {
            type = "result",
            is_error = isError,
            result
        });

    private static string ValidTagsJson()
        => """{"archetype":["aristocrats"],"bracket":["High-Power"],"card_category":["draw","win-cons"]}""";

    private static async Task<T> WithCommandOverrideAsync<T>(
        string? overrideValue,
        Func<Task<T>> action)
    {
        var previous = Environment.GetEnvironmentVariable(CliLlmDistillationService.CliCommandEnvironmentKey);
        Environment.SetEnvironmentVariable(CliLlmDistillationService.CliCommandEnvironmentKey, overrideValue);
        try
        {
            return await action().ConfigureAwait(false);
        }
        finally
        {
            Environment.SetEnvironmentVariable(CliLlmDistillationService.CliCommandEnvironmentKey, previous);
        }
    }
}
