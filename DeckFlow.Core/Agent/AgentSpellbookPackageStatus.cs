using System.Text.Json.Serialization;

namespace DeckFlow.Core.Agent;

/// <summary>Result of checking a sealed package.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<AgentSpellbookPackageStatus>))]
public enum AgentSpellbookPackageStatus
{
    /// <summary>The package cannot be evaluated.</summary>
    Unsupported,

    /// <summary>At least one row witnesses the package.</summary>
    Witnessed,

    /// <summary>A complete scan yielded no witness.</summary>
    NotListed,

    /// <summary>The scan or coverage could not establish a result.</summary>
    Unknown,
}
