using DeckFlow.Studio.Services.Agent;

namespace DeckFlow.Studio.Tests.Services.Agent;

/// <summary>Tests which environment variables Studio passes to the CLI.</summary>
public sealed class AgentCliEnvironmentTests
{
    /// <summary>Excludes agent credentials, session settings, and proxies in either letter case.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Build_ParentKeysAndProxies_ExcludesThem(bool lowerCase)
    {
        string[] excludedNames =
        [
            "DECKFLOW_AGENT_API_KEY", "DECKFLOW_AGENT_API_KEY_FILE", "DECKFLOW_AGENT_API_URL",
            "DECKFLOW_AGENT_RUN_ID", "DECKFLOW_AGENT_SUPERVISED", "HTTP_PROXY", "HTTPS_PROXY",
            "NO_PROXY", "ALL_PROXY", "OPENAI_API_KEY"
        ];
        var host = new FakeAgentHostEnvironment();
        foreach (var name in excludedNames)
        {
            host.Variables[lowerCase ? name.ToLowerInvariant() : name] = "parent";
        }

        var environment = AgentCliEnvironment.Build("run-root", host);

        Assert.Equal(IAgentHostEnvironment.RunRootVariable, Assert.Single(environment).Key);
        Assert.All(excludedNames, name => Assert.False(environment.ContainsKey(
            lowerCase ? name.ToLowerInvariant() : name)));
    }

    /// <summary>Sets the requested run root and copies only non-empty allow-listed Windows variables in order.</summary>
    [Theory]
    [InlineData("MTG_DATA_DIR", "root", "windows")]
    [InlineData("mtg_data_dir", "", "windows")]
    [InlineData("Mtg_Data_Dir", "root", "")]
    [InlineData("MTG_DATA_DIR", null, null)]
    public void Build_AllowedVariables_UsesRunRootAndSortsNonEmptyValues(
        string parentRunRootName, string? systemRoot, string? windowsDirectory)
    {
        var host = new FakeAgentHostEnvironment();
        host.Variables[parentRunRootName] = "parent-root";
        if (systemRoot is not null)
        {
            host.Variables["SYSTEMROOT"] = systemRoot;
        }
        if (windowsDirectory is not null)
        {
            host.Variables["WINDIR"] = windowsDirectory;
        }

        var environment = AgentCliEnvironment.Build("run-root", host);

        var expected = new List<KeyValuePair<string, string>>
        {
            new(IAgentHostEnvironment.RunRootVariable, "run-root")
        };
        if (!string.IsNullOrEmpty(systemRoot))
        {
            expected.Add(new("SystemRoot", systemRoot));
        }
        if (!string.IsNullOrEmpty(windowsDirectory))
        {
            expected.Add(new("windir", windowsDirectory));
        }

        var sortedEnvironment = Assert.IsType<SortedDictionary<string, string>>(environment);
        Assert.Same(StringComparer.OrdinalIgnoreCase, sortedEnvironment.Comparer);
        Assert.Equal(expected, environment.ToArray());
        Assert.All(environment.Keys, name => Assert.Contains(name, AgentCliEnvironment.AllowedNames));
    }

    /// <summary>Rejects empty and whitespace-only run roots.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void Build_BlankRunRoot_ThrowsArgumentException(string runRoot)
    {
        Assert.Throws<ArgumentException>("runRoot",
            () => AgentCliEnvironment.Build(runRoot, new FakeAgentHostEnvironment()));
    }
}
