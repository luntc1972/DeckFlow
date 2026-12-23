using DeckFlow.Core.Integration.CategoryKnowledgeApi;

namespace DeckFlow.CLI.CategoryKnowledgeApi;

/// <summary>
/// Where the CLI reads category knowledge from and the owner key it presents.
/// </summary>
public sealed class CategoryKnowledgeApiClientOptions
{
    /// <summary>Site base URL, e.g. https://www.deckflow.gg.</summary>
    public required Uri BaseUrl { get; init; }

    /// <summary>Owner agent key sent in the key header. Never logged.</summary>
    public required string ApiKey { get; init; }

    /// <summary>Environment variable holding the site base URL.</summary>
    public const string UrlEnvVar = "DECKFLOW_AGENT_API_URL";

    /// <summary>Environment variable holding the owner key; the same name the site reads.</summary>
    public const string KeyEnvVar = CategoryKnowledgeApiProtocol.AgentKeyEnvVarName;

    /// <summary>Base URL used when <see cref="UrlEnvVar"/> is unset.</summary>
    public const string DefaultBaseUrl = "https://www.deckflow.gg";

    /// <summary>
    /// Reads options from the environment. Messages name variables, never values.
    /// </summary>
    /// <param name="getEnv">Environment lookup, e.g. <see cref="Environment.GetEnvironmentVariable(string)"/>.</param>
    /// <exception cref="InvalidOperationException">The key is unavailable or the URL is not an absolute HTTPS URL or loopback HTTP URL.</exception>
    public static CategoryKnowledgeApiClientOptions FromEnvironment(Func<string, string?> getEnv)
    {
        ArgumentNullException.ThrowIfNull(getEnv);

        var key = new CategoryKnowledgeApiEnvironment(getEnv).GetVariable(KeyEnvVar);
        return FromResolvedKey(getEnv, key);
    }

    internal static CategoryKnowledgeApiClientOptions FromResolvedKey(Func<string, string?> getEnv, string? key)
    {
        if (string.IsNullOrEmpty(key))
        {
            throw new InvalidOperationException($"{KeyEnvVar} is not set");
        }

        var url = getEnv(UrlEnvVar);
        var baseUrl = string.IsNullOrWhiteSpace(url) ? DefaultBaseUrl : url.Trim();
        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            throw new InvalidOperationException($"{UrlEnvVar} is not an absolute http(s) URL");
        }

        if (uri.Scheme == Uri.UriSchemeHttp && !uri.IsLoopback)
        {
            throw new InvalidOperationException($"{UrlEnvVar} requires https except for a loopback address");
        }

        return new CategoryKnowledgeApiClientOptions { BaseUrl = uri, ApiKey = key };
    }
}
