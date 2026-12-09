using System.Text.Json;
using System.Text.Json.Serialization;
using DeckFlow.CLI.CategoryKnowledgeApi;
using DeckFlow.Web.Services.FeatureFlags;
using Microsoft.Extensions.DependencyInjection;

namespace DeckFlow.CLI.AgentTools;

internal sealed class AgentToolRunner(
    Func<AgentToolHostOptions, ServiceProvider> hostFactory,
    Func<IServiceProvider, CancellationToken, Task> initializeFeatureFlags,
    Func<string, string?> getEnv,
    TextWriter stdout,
    TextWriter stderr)
{
    public async Task<int> RunAsync(
        AgentToolInvocation invocation,
        Func<IServiceProvider, CancellationToken, Task<AgentToolOutcome>> tool,
        CancellationToken cancellationToken = default)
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
            var dataDir = AgentDataDirResolver.Resolve(invocation.DataDirOption, getEnv);
            apiKey = getEnv("DECKFLOW_AGENT_API_KEY")?.Trim();
            CategoryKnowledgeApiClientOptions? api = null;
            if (invocation.KnowledgeSource == AgentKnowledgeSource.Prod)
            {
                try
                {
                    api = CategoryKnowledgeApiClientOptions.FromEnvironment(getEnv);
                }
                catch (InvalidOperationException exception)
                {
                    throw new CategoryKnowledgeUnavailableException(CategoryKnowledgeUnavailableReason.Unreachable, exception.Message);
                }
            }

            var options = new AgentToolHostOptions(invocation.KnowledgeSource, dataDir, invocation.ContentRootOption, api);
            await using var host = hostFactory(options);
            await initializeFeatureFlags(host, cancellationToken);
            envelope = envelope with
            {
                EnabledFlags = host.GetService<IFeatureFlagCache>()?.Snapshot()
                    .Where(pair => pair.Value).Select(pair => pair.Key).Order(StringComparer.Ordinal).ToArray() ?? [],
            };
            ICategoryKnowledgeHealth? health = null;
            if (invocation.KnowledgeSource == AgentKnowledgeSource.Prod)
            {
                health = host.GetRequiredService<ICategoryKnowledgeHealth>();
                if (invocation.RequiresKnowledge)
                {
                    var preflight = await host.GetRequiredService<CategoryKnowledgePreflight>().RunAsync(cancellationToken);
                    if (!preflight.Ok)
                    {
                        throw new CategoryKnowledgeUnavailableException(preflight.Reason ?? CategoryKnowledgeUnavailableReason.Unreachable, $"{preflight.Reason}: {preflight.Message}");
                    }
                }
            }

            await using var scope = host.CreateAsyncScope();
            var outcome = await tool(scope.ServiceProvider, cancellationToken);
            if (health?.HasFailed == true)
            {
                throw new CategoryKnowledgeUnavailableException(CategoryKnowledgeUnavailableReason.Unreachable, string.Join("; ", health.Failures));
            }

            envelope = envelope with
            {
                Ok = outcome.ErrorMessage is null,
                Data = outcome.Data,
                Packet = outcome.Packet,
                Warnings = outcome.Warnings.Concat(health?.Warnings ?? []).ToArray(),
                Error = outcome.ErrorMessage is null ? null : new AgentToolError("tool-error", outcome.ErrorMessage),
            };
            exitCode = outcome.ErrorMessage is null ? AgentToolExitCodes.Ok : AgentToolExitCodes.ToolError;
        }
        catch (AgentToolInputException exception)
        {
            Fail("input", exception.Message, AgentToolExitCodes.ToolError);
        }
        catch (CategoryKnowledgeUnavailableException exception)
        {
            Fail("knowledge-unavailable", exception.Message, AgentToolExitCodes.KnowledgeUnavailable);
        }
        catch (Exception exception)
        {
            await stderr.WriteLineAsync(Redact(exception.ToString()));
            Fail("tool-error", exception.Message, AgentToolExitCodes.ToolError);
        }

        var jsonOptions = AgentToolJson.Options(invocation.Pretty);
        if (!string.IsNullOrEmpty(apiKey))
        {
            jsonOptions.Converters.Add(new RedactingStringConverter(apiKey));
        }

        string json;
        try
        {
            // Buffer the entire result so serialization failure cannot leave a partial document on stdout.
            json = JsonSerializer.Serialize(envelope, jsonOptions);
        }
        catch (Exception exception)
        {
            await stderr.WriteLineAsync(Redact(exception.ToString()));
            Fail("serialization", exception.Message, AgentToolExitCodes.ToolError);
            envelope = envelope with { Data = null, Packet = null };
            json = JsonSerializer.Serialize(envelope, jsonOptions);
        }

        await stdout.WriteAsync(json);
        return exitCode;

        string Redact(string value) => string.IsNullOrEmpty(apiKey) ? value : value.Replace(apiKey, "[redacted]", StringComparison.Ordinal);

        void Fail(string code, string message, int exit)
        {
            envelope = envelope with { Ok = false, Error = new AgentToolError(code, Redact(message)) };
            exitCode = exit;
        }
    }

    // Redact before JSON escaping so credentials cannot corrupt literals or escape sequences.
    private sealed class RedactingStringConverter(string apiKey) : JsonConverter<string>
    {
        public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => throw new NotSupportedException();

        public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) => writer.WriteStringValue(Redact(value));

        public override void WriteAsPropertyName(Utf8JsonWriter writer, string value, JsonSerializerOptions options) => writer.WritePropertyName(Redact(value));

        private string Redact(string value) => value.Replace(apiKey, "[redacted]", StringComparison.Ordinal);
    }
}
