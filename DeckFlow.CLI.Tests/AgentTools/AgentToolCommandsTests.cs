using System.CommandLine;
using System.Text.Json;
using DeckFlow.CLI;
using DeckFlow.CLI.AgentTools;
using DeckFlow.CLI.CategoryKnowledgeApi;
using DeckFlow.Core.Commander;
using Xunit;

namespace DeckFlow.Core.Tests.AgentTools;

public sealed class AgentToolCommandsTests
{
    [Theory]
    [InlineData("tool cutlab --help", 1)]
    [InlineData("tool manabase --help", 2)]
    [InlineData("manabase --help", 2)]
    public async Task HelpOutput_BracketOptions_ListAcceptedTierNames(string arguments, int firstTier)
    {
        var root = new RootCommand
        {
            new Command("manabase") { ManabaseCommandRunner.CreateBracketOption() },
            AgentToolCommands.Build(_ => throw new InvalidOperationException("Help should not build a tool host."),
                (_, _) => Task.CompletedTask, _ => null, TextWriter.Null, TextWriter.Null, TextReader.Null),
        };
        using var stdout = new StringWriter();
        var originalOut = Console.Out;
        try
        {
            Console.SetOut(stdout);
            Assert.Equal(0, await AgentToolCommandLine.InvokeAsync(root, arguments.Split(' ')));
        }
        finally
        {
            Console.SetOut(originalOut);
        }

        var help = stdout.ToString();
        Assert.Contains("--bracket", help);
        var ruleset = CommanderRuleset.LoadEmbedded();
        if (firstTier > 1)
        {
            Assert.DoesNotContain(ruleset.GetTier(1).Name, help);
        }

        foreach (var tier in ruleset.Tiers.Where(tier => tier.Number >= firstTier && tier.Number <= 5))
        {
            Assert.Contains(tier.Name, help);
        }
    }

    [Theory]
    [InlineData("tool manabase --help", true)]
    [InlineData("tool manabase -h", true)]
    [InlineData("tool manabase --help --invalid", true)]
    [InlineData("other --help", true)]
    [InlineData("other", false)]
    public async Task ToolInvocation_HelpAndNonToolCommands_PreserveConsoleBehavior(string arguments, bool helpRequested)
    {
        var root = new System.CommandLine.RootCommand
        {
            new System.CommandLine.Command("tool")
            {
                new System.CommandLine.Command("manabase")
                {
                    new System.CommandLine.Option<string>("--deck") { IsRequired = true },
                },
            },
            new System.CommandLine.Command("other")
            {
                new System.CommandLine.Option<string>("--required") { IsRequired = true },
            },
        };
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var originalOut = Console.Out;
        var originalError = Console.Error;
        int exit;
        try
        {
            Console.SetOut(stdout);
            Console.SetError(stderr);
            exit = await AgentToolCommandLine.InvokeAsync(root,
                System.CommandLine.Parsing.CommandLineStringSplitter.Instance.Split(arguments).ToArray());
        }
        finally
        {
            Console.SetOut(originalOut);
            Console.SetError(originalError);
        }

        Assert.NotEmpty(stdout.ToString());
        if (helpRequested)
        {
            Assert.Equal(0, exit);
        }
        else
        {
            Assert.Equal(1, exit);
            Assert.NotEmpty(stderr.ToString());
        }
    }

    [Theory]
    [InlineData("commander-categories --commander X")]
    [InlineData("category-suggest --card X")]
    [InlineData("commander-categories --knowledge-source local")]
    [InlineData("category-suggest --knowledge-source local")]
    [InlineData("category-suggest --knowledge-source local --card X --mode invalid")]
    [InlineData("category-suggest --knowledge-source invalid --card X")]
    [InlineData("bracket --deck missing-deck-input")]
    [InlineData("bracket --knowledge-source local")]
    public async Task Tool_MissingKnowledgeSource_UsageErrorNoEnvelope(string arguments)
    {
        using var fixture = new KnowledgeToolFixture();
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var originalOut = Console.Out;
        var originalError = Console.Error;
        int exit;
        try
        {
            Console.SetOut(stdout);
            Console.SetError(stderr);
            exit = await fixture.InvokeAsync($"tool {arguments}");
        }
        finally
        {
            Console.SetOut(originalOut);
            Console.SetError(originalError);
        }

        Assert.Equal(string.Empty, stdout.ToString());
        Assert.NotEmpty(stderr.ToString());
        Assert.NotEqual(0, exit);
        Assert.NotEqual(3, exit);
        Assert.NotEqual(4, exit);
        Assert.Equal("", fixture.Stdout.ToString());
        Assert.Null(fixture.Options);
    }

    [Fact]
    public async Task Tool_CommanderCategories_EndToEnd_WithFakeService()
    {
        using var fixture = new KnowledgeToolFixture();
        Assert.Equal(0, await fixture.InvokeAsync("tool commander-categories --knowledge-source local --commander \"Tymna the Weaver\" --data-dir . --content-root custom-content --pretty"));
        using var json = JsonDocument.Parse(fixture.Stdout.ToString());
        var root = json.RootElement;
        Assert.True(root.GetProperty("ok").GetBoolean());
        Assert.True(fixture.FlagsInitialized);
        Assert.Equal("commander-categories", root.GetProperty("tool").GetString());
        Assert.Equal("local", root.GetProperty("knowledgeSource").GetString());
        Assert.Equal("Tymna the Weaver", root.GetProperty("data").GetProperty("commanderName").GetString());
        Assert.Equal("Tymna the Weaver", fixture.Commander);
        Assert.Contains("test.enabled", root.GetProperty("enabledFlags").EnumerateArray().Select(v => v.GetString()));
        Assert.Equal(Path.GetFullPath("."), fixture.Options!.DataDir);
        Assert.Equal("custom-content", fixture.Options.ContentRoot);
        Assert.Contains("\n", fixture.Stdout.ToString());
        Assert.Equal("", fixture.Stderr.ToString());
        Assert.True(fixture.Disposed);
    }

    [Theory]
    [InlineData("compare --deck-a missing-deck-input --deck-b missing-deck-input --bracket-a 3 --bracket-b 3")]
    [InlineData("diff --moxfield missing-deck-input --archidekt missing-deck-input")]
    [InlineData("bracket --deck missing-deck-input")]
    [InlineData("swap-test --deck missing-deck-input --swap \"Island > Island\"")]
    public async Task Tool_WithoutKnowledge_Prod_ReachesInputValidationWithoutPreflight(string command)
    {
        using var fixture = new KnowledgeToolFixture { ApiKey = "unit-test-only" };
        Assert.Equal(4, await fixture.InvokeAsync($"tool {command} --knowledge-source prod"));
        using var json = JsonDocument.Parse(fixture.Stdout.ToString());
        Assert.Equal("input", json.RootElement.GetProperty("error").GetProperty("code").GetString());
        Assert.NotNull(fixture.Options);
        Assert.NotNull(fixture.Options.Api);
        Assert.Equal(0, fixture.PreflightCalls);
    }

    [Theory]
    [InlineData("commander-categories --commander X")]
    [InlineData("category-suggest --card X")]
    [InlineData("analysis --deck missing-deck-input --bracket 3 --question invalid")]
    [InlineData("primer --deck missing-deck-input --bracket 3")]
    [InlineData("manabase --deck missing-deck-input")]
    [InlineData("cutlab --deck missing-deck-input")]
    [InlineData("discover --commander X --role ramp")]
    [InlineData("bracket --deck missing-deck-input")]
    public async Task Tool_MissingProdKey_Exit3(string command)
    {
        using var fixture = new KnowledgeToolFixture();
        Assert.Equal(3, await fixture.InvokeAsync($"tool {command} --knowledge-source prod"));
        using var json = JsonDocument.Parse(fixture.Stdout.ToString());
        Assert.Equal("knowledge-unavailable", json.RootElement.GetProperty("error").GetProperty("code").GetString());
        Assert.Null(fixture.Options);
    }

    [Theory]
    [InlineData("commander-categories --commander X")]
    [InlineData("category-suggest --card X")]
    [InlineData("analysis --deck missing-deck-input --bracket 3 --question invalid")]
    [InlineData("primer --deck missing-deck-input --bracket 3")]
    [InlineData("manabase --deck missing-deck-input")]
    [InlineData("cutlab --deck missing-deck-input")]
    public async Task Tool_ProdPreflightFails_Exit3(string command)
    {
        using var fixture = new KnowledgeToolFixture { ApiKey = "unit-test-only" };
        Assert.Equal(3, await fixture.InvokeAsync($"tool {command} --knowledge-source prod"));
        using var json = JsonDocument.Parse(fixture.Stdout.ToString());
        Assert.Equal("knowledge-unavailable", json.RootElement.GetProperty("error").GetProperty("code").GetString());
        Assert.NotNull(fixture.Options);
        Assert.Equal(1, fixture.PreflightCalls);
    }

    [Theory]
    [InlineData(false, 4, "tool-error")]
    [InlineData(true, 3, "knowledge-unavailable")]
    public async Task Tool_ServiceFailure_MapsExitCode(bool unavailable, int exitCode, string code)
    {
        using var fixture = new KnowledgeToolFixture
        {
            Failure = unavailable
                ? new CategoryKnowledgeUnavailableException(CategoryKnowledgeUnavailableReason.Unreachable, "offline")
                : new InvalidOperationException("failure"),
        };
        Assert.Equal(exitCode, await fixture.InvokeAsync("tool category-suggest --knowledge-source local --card Card"));
        using var json = JsonDocument.Parse(fixture.Stdout.ToString());
        Assert.False(json.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal(code, json.RootElement.GetProperty("error").GetProperty("code").GetString());
    }
}
