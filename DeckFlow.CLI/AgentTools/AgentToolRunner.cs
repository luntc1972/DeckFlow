using System.Text.Json;
using System.Text.Json.Serialization;
using DeckFlow.CLI.CategoryKnowledgeApi;
using DeckFlow.Web.Services.FeatureFlags;
using Microsoft.Extensions.DependencyInjection;
using Polly.Timeout;
using DeckFlow.Core.Integration;

namespace DeckFlow.CLI.AgentTools;

internal sealed class AgentToolRunner(
    Func<AgentToolHostOptions, ServiceProvider> hostFactory,
    Func<IServiceProvider, CancellationToken, Task> initializeFeatureFlags,
    Func<string, string?> getEnv,
    TextWriter stdout,
    TextWriter stderr)
{
    private static readonly SemaphoreSlim EnvironmentGate = new(1);
    private static readonly string[] HostEnvironmentVariables =
    [
        "MTG_DATA_DIR", "DECKFLOW_DATABASE_PROVIDER", "DECKFLOW_DATABASE_CONNECTION_STRING",
    ];

    public async Task<int> RunAsync(
        AgentToolInvocation invocation,
        Func<IServiceProvider, CancellationToken, Task<AgentToolOutcome>> tool,
        CancellationToken cancellationToken = default)
    {
        await EnvironmentGate.WaitAsync();
        AgentToolEnvelope envelope;
        int exitCode;
        string? apiKey;
        try
        {
            (envelope, exitCode, apiKey) = await ExecuteAsync(invocation, tool, structured: false, cancellationToken);
        }
        finally
        {
            EnvironmentGate.Release();
        }

        var jsonOptions = AgentToolJson.Options(invocation.Pretty);
        AddRedaction(jsonOptions, apiKey);

        string json;
        try
        {
            // Buffer the entire result so serialization failure cannot leave a partial document on stdout.
            json = JsonSerializer.Serialize(envelope, jsonOptions);
        }
        catch (Exception exception)
        {
            await stderr.WriteLineAsync(Redact(exception.ToString(), apiKey));
            envelope = envelope with
            {
                Ok = false,
                Error = new AgentToolError("serialization", Redact(exception.Message, apiKey)),
                Data = null,
                Packet = null,
            };
            exitCode = AgentToolExitCodes.ToolError;
            json = JsonSerializer.Serialize(envelope, jsonOptions);
        }

        await stdout.WriteAsync(json);
        return exitCode;
    }

    internal async Task<AgentToolEnvelope> RunStructuredAsync(
        AgentToolInvocation invocation,
        Func<IServiceProvider, CancellationToken, Task<AgentToolOutcome>> tool,
        CancellationToken cancellationToken)
    {
        await EnvironmentGate.WaitAsync(cancellationToken);
        try
        {
            var previous = HostEnvironmentVariables.ToDictionary(name => name, Environment.GetEnvironmentVariable);
            try
            {
                var (envelope, _, _) = await ExecuteAsync(invocation, tool, structured: true, cancellationToken);
                return envelope;
            }
            finally
            {
                foreach (var (name, value) in previous)
                {
                    Environment.SetEnvironmentVariable(name, value);
                }
            }
        }
        finally
        {
            EnvironmentGate.Release();
        }
    }

    internal static void AddRedaction(JsonSerializerOptions options, string? apiKey)
    {
        if (!string.IsNullOrEmpty(apiKey))
        {
            options.Converters.Add(new RedactingStringConverter(apiKey));
        }
    }

    private async Task<(AgentToolEnvelope Envelope, int ExitCode, string? ApiKey)> ExecuteAsync(
        AgentToolInvocation invocation,
        Func<IServiceProvider, CancellationToken, Task<AgentToolOutcome>> tool,
        bool structured,
        CancellationToken cancellationToken)
    {
        var envelope = new AgentToolEnvelope
        {
            Tool = invocation.Tool,
            KnowledgeSource = invocation.KnowledgeSource.ToString().ToLowerInvariant(),
        };
        var exitCode = AgentToolExitCodes.Ok;
        string? apiKey = null;
        try
        {
            if (structured)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            var dataDir = AgentDataDirResolver.Resolve(invocation.DataDirOption, getEnv);
            CategoryKnowledgeApiClientOptions? api = null;
            var prod = invocation.KnowledgeSource == AgentKnowledgeSource.Prod;
            try
            {
                apiKey = new CategoryKnowledgeApiEnvironment(getEnv).GetVariable(CategoryKnowledgeApiClientOptions.KeyEnvVar);
                if (prod)
                {
                    api = CategoryKnowledgeApiClientOptions.FromResolvedKey(getEnv, apiKey);
                }
            }
            catch (InvalidOperationException exception)
            {
                if (prod)
                {
                    throw new CategoryKnowledgeUnavailableException(CategoryKnowledgeUnavailableReason.Unreachable, exception.Message);
                }
            }

            var options = new AgentToolHostOptions(invocation.KnowledgeSource, dataDir, invocation.ContentRootOption, api)
            {
                NeedsLocalKnowledge = invocation.RequiresKnowledge
            };
            await using var host = hostFactory(options);
            await initializeFeatureFlags(host, cancellationToken);
            var flags = host.GetService<IFeatureFlagCache>()?.Snapshot();
            envelope = envelope with
            {
                EnabledFlags = flags?.Where(pair => pair.Value).Select(pair => pair.Key).Order(StringComparer.Ordinal).ToArray() ?? [],
                FeatureFlagSnapshot = flags,
            };
            ICategoryKnowledgeHealth? health = null;
            if (invocation.KnowledgeSource == AgentKnowledgeSource.Prod)
            {
                health = host.GetRequiredService<ICategoryKnowledgeHealth>();
                if (invocation.RequiresKnowledge)
                {
                    if (structured)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                    }

                    var preflight = await host.GetRequiredService<CategoryKnowledgePreflight>().RunAsync(cancellationToken);
                    if (!preflight.Ok)
                    {
                        var message = structured && preflight.Reason == CategoryKnowledgeUnavailableReason.Redirected
                            ? preflight.Message : $"{preflight.Reason}: {preflight.Message}";
                        throw new CategoryKnowledgeUnavailableException(preflight.Reason ?? CategoryKnowledgeUnavailableReason.Unreachable, message);
                    }
                }
            }

            if (structured)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            await using var scope = host.CreateAsyncScope();
            var outcome = await tool(scope.ServiceProvider, cancellationToken);
            if (health?.HasFailed == true)
            {
                var failures = health.Failures;
                if (structured)
                {
                    // The analysis builder can consume the exception, leaving its diagnostic in the health latch.
                    const string redirect = nameof(CategoryKnowledgeUnavailableReason.Redirected) + " (";
                    foreach (var failure in failures)
                    {
                        var detail = failure.IndexOf(": ", StringComparison.Ordinal) + 2;
                        if (detail > 1 && failure.AsSpan(detail).StartsWith(redirect, StringComparison.Ordinal)
                            && failure.EndsWith(')'))
                        {
                            throw new CategoryKnowledgeUnavailableException(
                                CategoryKnowledgeUnavailableReason.Redirected, failure[(detail + redirect.Length)..^1]);
                        }
                    }
                }

                throw new CategoryKnowledgeUnavailableException(CategoryKnowledgeUnavailableReason.Unreachable, string.Join("; ", failures));
            }

            envelope = envelope with
            {
                Ok = outcome.ErrorMessage is null,
                Data = outcome.Data,
                Packet = structured ? null : outcome.Packet,
                Warnings = outcome.Warnings.Concat(health?.Warnings ?? []).ToArray(),
                Error = outcome.ErrorMessage is null ? null : new AgentToolError(
                    outcome.ErrorCode ?? (structured && outcome.ProviderTimedOut ? "provider-timeout" : "tool-error"), outcome.ErrorMessage)
                {
                    UnresolvedCards = outcome.UnresolvedCards
                },
            };
            exitCode = outcome.ErrorMessage is null ? AgentToolExitCodes.Ok : AgentToolExitCodes.ToolError;
        }
        catch (AgentToolInputException exception)
        {
            Fail("input", exception.Message, AgentToolExitCodes.ToolError);
        }
        catch (CategoryKnowledgeUnavailableException exception)
        {
            var message = !structured ? exception.Message : exception.Reason.ToString();
            if (structured && exception.Reason == CategoryKnowledgeUnavailableReason.Redirected)
            {
                message += $": {exception.Message}";
            }

            Fail("knowledge-unavailable", message, AgentToolExitCodes.KnowledgeUnavailable);
        }
        catch (Exception exception) when (structured && exception is (OperationCanceledException or TimeoutException or TimeoutRejectedException))
        {
            throw;
        }
        catch (Exception exception)
        {
            if (!structured)
            {
                await stderr.WriteLineAsync(Redact(exception.ToString(), apiKey));
            }

            Fail("tool-error", structured ? "Tool execution failed." : exception.Message, AgentToolExitCodes.ToolError);
        }

        return (envelope, exitCode, apiKey);

        void Fail(string code, string message, int exit)
        {
            envelope = envelope with { Ok = false, Error = new AgentToolError(code, Redact(message, apiKey)) };
            exitCode = exit;
        }
    }

    internal static string Redact(string value, string? apiKey) =>
        string.IsNullOrEmpty(apiKey) ? value : value.Replace(apiKey, "[redacted]", StringComparison.Ordinal);

    // Redact before JSON escaping so credentials cannot corrupt literals or escape sequences.
    private sealed class RedactingStringConverter(string apiKey) : JsonConverter<string>
    {
        public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => throw new NotSupportedException();

        public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) => writer.WriteStringValue(Redact(value));

        public override void WriteAsPropertyName(Utf8JsonWriter writer, string value, JsonSerializerOptions options) => writer.WritePropertyName(Redact(value));

        private string Redact(string value) => value.Replace(apiKey, "[redacted]", StringComparison.Ordinal);
    }
}
