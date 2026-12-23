using System.Net;
using System.Text.Json;
using DeckFlow.CLI.AgentTools;
using DeckFlow.CLI.CategoryKnowledgeApi;
using DeckFlow.Web.Services.FeatureFlags;
using Microsoft.Extensions.DependencyInjection;
using Polly.Registry;
using Xunit;
using DeckFlow.Core.Integration;

namespace DeckFlow.Core.Tests.AgentTools;

public sealed class AgentToolRunnerTests : IDisposable
{
    private const string Secret = "runner-test-secret";
    private readonly string _directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
    private readonly CountingWriter _stdout = new();
    private readonly StringWriter _stderr = new();
    private readonly CategoryKnowledgeHealth _health = new();
    private readonly List<string> _events = [];
    private bool _missingKey;
    private HttpStatusCode _status = HttpStatusCode.OK;
    private AgentToolHostOptions? _options;
    private DisposalProbe? _probe;

    public AgentToolRunnerTests() => Directory.CreateDirectory(_directory);

    [Fact]
    public async Task RunAsync_ToolSucceeds_Exit0_EnvelopeHasDataPacketFlags()
    {
        var exit = await RunAsync((_, _) => Task.FromResult(new AgentToolOutcome(new { Count = 2 }, "packet", ["warning"], null)));
        using var json = JsonDocument.Parse(_stdout.ToString());
        var root = json.RootElement;
        Assert.Equal(0, exit);
        Assert.True(root.GetProperty("ok").GetBoolean());
        Assert.Equal(1, root.GetProperty("schemaVersion").GetInt32());
        Assert.Equal("sample", root.GetProperty("tool").GetString());
        Assert.Equal("local", root.GetProperty("knowledgeSource").GetString());
        Assert.Equal(new[] { "a", "z" }, root.GetProperty("enabledFlags").EnumerateArray().Select(x => x.GetString()));
        Assert.Equal(2, root.GetProperty("data").GetProperty("count").GetInt32());
        Assert.Equal("packet", root.GetProperty("packet").GetString());
        Assert.Equal("warning", root.GetProperty("warnings")[0].GetString());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("error").ValueKind);
    }

    [Fact]
    public async Task RunAsync_EmptyButValidData_Exit0()
    {
        Assert.Equal(0, await RunAsync((_, _) => Task.FromResult(new AgentToolOutcome(Array.Empty<string>(), null, [], null))));
    }

    [Fact]
    public async Task RunAsync_OutcomeErrorMessage_Exit4ToolError()
    {
        Assert.Equal(4, await RunAsync((_, _) => Task.FromResult(new AgentToolOutcome(null, null, [], "service failed"))));
        AssertError("tool-error", "service failed");
    }

    [Fact]
    public async Task RunAsync_ToolThrows_Exit4_StackTraceOnStderrOnly()
    {
        Assert.Equal(4, await RunAsync((_, _) => throw new InvalidOperationException("broken")));
        AssertError("tool-error", "broken");
        Assert.Contains(nameof(InvalidOperationException), _stderr.ToString());
        Assert.DoesNotContain(nameof(InvalidOperationException), _stdout.ToString());
    }

    [Fact]
    public async Task RunAsync_InputException_Exit4Input()
    {
        Assert.Equal(4, await RunAsync((_, _) => throw new AgentToolInputException("bad deck")));
        AssertError("input", "bad deck");
    }

    [Fact]
    public async Task RunAsync_ProdKeyMissing_Exit3_MessageNamesEnvVarNotValue()
    {
        _missingKey = true;
        Assert.Equal(3, await RunAsync(Success, AgentKnowledgeSource.Prod));
        AssertError("knowledge-unavailable", "DECKFLOW_AGENT_API_KEY");
        Assert.Null(_options);
        Assert.DoesNotContain(Secret, _stdout.ToString() + _stderr);
    }

    [Fact]
    public async Task RunAsync_ProdKeyFile_UsesFileKeyAndRedactsIt()
    {
        _missingKey = true;
        var path = Path.Combine(_directory, "agent-api.key");
        await File.WriteAllTextAsync(path, $" {Secret}\n");
        var runner = Runner(name => name == CategoryKnowledgeApiEnvironment.KeyFileEnvVar ? path : GetEnv(name));
        var invocation = Invocation() with { KnowledgeSource = AgentKnowledgeSource.Prod };

        var exit = await runner.RunAsync(invocation,
            (_, _) => Task.FromResult(new AgentToolOutcome(new { Key = Secret }, null, [], null)));

        Assert.Equal(0, exit);
        Assert.Equal(Secret, _options?.Api?.ApiKey);
        Assert.Contains("[redacted]", _stdout.ToString());
        Assert.DoesNotContain(Secret, _stdout.ToString() + _stderr);
    }

    [Fact]
    public async Task RunAsync_OversizedProdKeyFile_ReportsKnowledgeUnavailable()
    {
        _missingKey = true;
        var path = Path.Combine(_directory, "agent-api.key");
        await File.WriteAllTextAsync(path, Secret.PadRight(4097));
        var runner = Runner(name => name == CategoryKnowledgeApiEnvironment.KeyFileEnvVar ? path : GetEnv(name));
        var invocation = Invocation() with { KnowledgeSource = AgentKnowledgeSource.Prod };

        var exit = await runner.RunAsync(invocation, Success);

        Assert.Equal(3, exit);
        AssertError("knowledge-unavailable", CategoryKnowledgeApiEnvironment.KeyFileEnvVar);
        Assert.Null(_options);
        Assert.DoesNotContain(Secret, _stdout.ToString() + _stderr);
    }

    [Theory]
    [InlineData("diff")]
    [InlineData("compare")]
    public async Task RunAsync_WithoutKnowledge_ProdPreflightFailure_DoesNotBlockTool(string tool)
    {
        _status = HttpStatusCode.NotFound;
        var invocation = Invocation() with { Tool = tool, KnowledgeSource = AgentKnowledgeSource.Prod, RequiresKnowledge = false };
        Assert.Equal(0, await Runner().RunAsync(invocation, Success));
        Assert.Equal(new[] { "initialize" }, _events);
        Assert.NotNull(_options!.Api);
        using var json = JsonDocument.Parse(_stdout.ToString());
        Assert.True(json.RootElement.GetProperty("ok").GetBoolean());
        Assert.Empty(json.RootElement.GetProperty("warnings").EnumerateArray());
    }

    [Fact]
    public async Task RunAsync_ProdPreflightFails_Exit3_ToolNeverRuns()
    {
        _status = HttpStatusCode.NotFound;
        Assert.Equal(3, await RunAsync((_, _) => throw new Xunit.Sdk.XunitException("tool ran"), AgentKnowledgeSource.Prod));
        AssertError("knowledge-unavailable");
        Assert.Equal(new[] { "initialize", "preflight" }, _events);
    }

    [Fact]
    public async Task RunAsync_ProdLatchTrippedButToolReturned_Exit3()
    {
        Assert.Equal(3, await RunAsync((sp, ct) =>
        {
            _health.RecordFailure("reader failed");
            return Success(sp, ct);
        }, AgentKnowledgeSource.Prod));
        AssertError("knowledge-unavailable", "reader failed");
    }

    [Fact]
    public async Task RunStructuredAsync_ProdRedirectRecordedButToolReturned_ReportsRedirectGuidance()
    {
        const string guidance = "the base URL redirected to redirect.test. Set DECKFLOW_AGENT_API_URL to the final address";
        var invocation = Invocation() with
        {
            Tool = "cutlab",
            KnowledgeSource = AgentKnowledgeSource.Prod,
            RequiresKnowledge = false
        };

        var result = await Runner().RunStructuredAsync(invocation, (services, token) =>
        {
            _health.RecordFailure($"categories-for-names: Redirected ({guidance})");
            return Success(services, token);
        }, CancellationToken.None);

        Assert.False(result.Ok);
        Assert.Equal(new AgentToolError("knowledge-unavailable", $"Redirected: {guidance}"), result.Error);
    }

    [Fact]
    public async Task RunAsync_ProdUnavailableExceptionFromTool_Exit3()
    {
        Assert.Equal(3, await RunAsync((_, _) => throw new CategoryKnowledgeUnavailableException(CategoryKnowledgeUnavailableReason.Unreachable, "offline"), AgentKnowledgeSource.Prod));
        AssertError("knowledge-unavailable", "offline");
    }

    [Fact]
    public async Task RunAsync_HostUnavailableException_Exit3()
    {
        var runner = new AgentToolRunner(_ => throw new CategoryKnowledgeUnavailableException(CategoryKnowledgeUnavailableReason.Unreachable, "missing local database"), (_, _) => Task.CompletedTask, GetEnv, _stdout, _stderr);
        Assert.Equal(3, await runner.RunAsync(Invocation(), Success));
        AssertError("knowledge-unavailable", "missing local database");
    }

    [Fact]
    public async Task RunAsync_InitializesFeatureFlagsBeforeTool()
    {
        await RunAsync((sp, ct) =>
        {
            Assert.Equal(new[] { "initialize" }, _events);
            return Success(sp, ct);
        });
    }

    [Fact]
    public async Task RunAsync_LocalMode_SkipsPreflightAndLatch()
    {
        _health.RecordFailure("ignored in local mode");
        Assert.Equal(0, await RunAsync(Success));
        Assert.DoesNotContain("preflight", _events);
    }

    [Fact]
    public async Task RunAsync_SerializationFails_Exit4Serialization_StdoutHasOnlyErrorEnvelope()
    {
        var cycle = new Cycle();
        cycle.Self = cycle;
        Assert.Equal(4, await RunAsync((_, _) => Task.FromResult(new AgentToolOutcome(cycle, "discard", [], null))));
        AssertError("serialization");
        using var json = JsonDocument.Parse(_stdout.ToString());
        Assert.Equal(JsonValueKind.Null, json.RootElement.GetProperty("data").ValueKind);
        Assert.Equal(JsonValueKind.Null, json.RootElement.GetProperty("packet").ValueKind);
        Assert.Equal(1, _stdout.Writes);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RunAsync_StdoutIsExactlyOneJsonDocument(bool pretty)
    {
        Assert.Equal(0, await Runner().RunAsync(Invocation() with { Pretty = pretty }, Success));
        using var json = JsonDocument.Parse(_stdout.ToString());
        Assert.Equal(1, _stdout.Writes);
    }

    [Fact]
    public async Task RunAsync_MtgDataDirAlone_PassesResolvedPathToHost()
    {
        Assert.Equal(0, await Runner().RunAsync(Invocation() with { DataDirOption = null }, Success));
        Assert.Equal(Path.GetFullPath(_directory), _options!.DataDir);
    }

    [Fact]
    public async Task RunAsync_DataDirOption_OverridesEnvironment()
    {
        var runner = Runner(name => name == "MTG_DATA_DIR" ? Path.Combine(_directory, "missing") : GetEnv(name));
        Assert.Equal(0, await runner.RunAsync(Invocation(), Success));
        Assert.Equal(Path.GetFullPath(_directory), _options!.DataDir);
    }

    [Fact]
    public async Task RunAsync_MissingDataDir_Exit4InputWithoutHost()
    {
        Assert.Equal(4, await Runner(_ => null).RunAsync(Invocation() with { DataDirOption = null }, Success));
        AssertError("input", "MTG_DATA_DIR");
        Assert.Null(_options);
    }

    [Fact]
    public async Task RunAsync_ToolScopeAndHost_AreDisposed()
    {
        await RunAsync((sp, ct) =>
        {
            _probe = sp.GetRequiredService<DisposalProbe>();
            return Success(sp, ct);
        });
        Assert.True(_probe!.Disposed);
    }

    [Fact]
    public async Task RunAsync_ExceptionsContainingApiKey_RedactBothStreams()
    {
        Assert.Equal(4, await RunAsync((_, _) => throw new InvalidOperationException("failed " + Secret), AgentKnowledgeSource.Prod));
        Assert.DoesNotContain(Secret, _stdout.ToString() + _stderr);
    }

    [Fact]
    public async Task RunAsync_ApiKeyMatchesJsonLiteral_RedactsStringsWithoutCorruptingJson()
    {
        var runner = Runner(name => name == "DECKFLOW_AGENT_API_KEY" ? "true" : GetEnv(name));
        Assert.Equal(0, await runner.RunAsync(Invocation(), (_, _) => Task.FromResult(new AgentToolOutcome(new Dictionary<string, string> { ["true"] = "prefix true" }, null, [], null))));
        using var json = JsonDocument.Parse(_stdout.ToString());
        Assert.True(json.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal("prefix [redacted]", json.RootElement.GetProperty("data").GetProperty("[redacted]").GetString());
    }

    private AgentToolInvocation Invocation() => new("sample", AgentKnowledgeSource.Local, _directory, null, false);

    private Task<int> RunAsync(Func<IServiceProvider, CancellationToken, Task<AgentToolOutcome>> tool, AgentKnowledgeSource source = AgentKnowledgeSource.Local) =>
        Runner().RunAsync(Invocation() with { KnowledgeSource = source }, tool);

    private AgentToolRunner Runner(Func<string, string?>? getEnv = null) => new(BuildHost, (_, _) =>
    {
        _events.Add("initialize");
        return Task.CompletedTask;
    }, getEnv ?? GetEnv, _stdout, _stderr);

    private string? GetEnv(string name) => name switch
    {
        "MTG_DATA_DIR" => _directory,
        "DECKFLOW_AGENT_API_KEY" => _missingKey ? null : Secret,
        _ => null,
    };

    private ServiceProvider BuildHost(AgentToolHostOptions options)
    {
        _options = options;
        var services = new ServiceCollection();
        services.AddSingleton<IFeatureFlagCache, FakeFlags>();
        services.AddSingleton<ICategoryKnowledgeHealth>(_health);
        services.AddScoped<DisposalProbe>();
        if (options.KnowledgeSource == AgentKnowledgeSource.Prod)
        {
            services.AddCategoryKnowledgeApiPipeline();
            services.AddSingleton(sp => new CategoryKnowledgePreflight(options.Api!, sp.GetRequiredService<ResiliencePipelineProvider<string>>(), _health, null, new StubHandler(() =>
            {
                _events.Add("preflight");
                return _status;
            })));
        }

        return services.BuildServiceProvider();
    }

    private static Task<AgentToolOutcome> Success(IServiceProvider _, CancellationToken cancellationToken) => Task.FromResult(new AgentToolOutcome(null, null, [], null));

    private void AssertError(string code, string? message = null)
    {
        using var json = JsonDocument.Parse(_stdout.ToString());
        Assert.False(json.RootElement.GetProperty("ok").GetBoolean());
        var error = json.RootElement.GetProperty("error");
        Assert.Equal(code, error.GetProperty("code").GetString());
        if (message is not null)
        {
            Assert.Contains(message, error.GetProperty("message").GetString());
        }
    }

    public void Dispose()
    {
        Directory.Delete(_directory, true);
        _stdout.Dispose();
        _stderr.Dispose();
    }

    private sealed class FakeFlags : IFeatureFlagCache
    {
        public bool IsEnabled(string key) => Snapshot().GetValueOrDefault(key);
        public IReadOnlyDictionary<string, bool> Snapshot() => new Dictionary<string, bool> { ["z"] = true, ["off"] = false, ["a"] = true };
        public Task ReloadAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class StubHandler(Func<HttpStatusCode> status) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(new HttpResponseMessage(status()) { Content = new StringContent("{\"count\":0}") });
    }

    private sealed class CountingWriter : StringWriter
    {
        public int Writes { get; private set; }
        public override Task WriteAsync(string? value)
        {
            Writes++;
            return base.WriteAsync(value);
        }
    }

    private sealed class DisposalProbe : IDisposable
    {
        public bool Disposed { get; private set; }
        public void Dispose() => Disposed = true;
    }

    private sealed class Cycle
    {
        public Cycle? Self { get; set; }
    }
}
