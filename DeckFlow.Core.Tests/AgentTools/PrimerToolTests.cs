using System.CommandLine;
using System.Text.Json;
using DeckFlow.CLI.AgentTools;
using DeckFlow.Web.Models;
using DeckFlow.Web.Services;
using DeckFlow.Web.Services.FeatureFlags;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DeckFlow.Core.Tests.AgentTools;

public sealed class PrimerToolTests
{
    [Theory]
    [InlineData("chatgpt", "ChatGPT")]
    [InlineData("claude", "Claude")]
    public async Task Primer_BuildsRequestWithBracketValueAndPlatform(string option, string key)
    {
        using var fixture = new PrimerFixture();
        Assert.Equal(0, await fixture.InvokeAsync($"--bracket cedh --ai-platform {option} --format Commander --deck-name Test"));
        var request = Assert.IsType<DeckPrimerRequest>(fixture.Request);
        Assert.Equal(1, request.WorkflowStep);
        Assert.Equal(CommanderBracketCatalog.Find("cedh")!.Value, request.TargetCommanderBracket);
        Assert.Equal(key, request.TargetAiPlatform);
        Assert.Equal(DeckInputSource.PasteText, request.DeckInputSource);
        Assert.Equal("1 Sol Ring", request.DeckText);
        Assert.Equal("Commander", request.Format);
        Assert.Equal("Test", request.DeckName);
        using var json = JsonDocument.Parse(fixture.Stdout.ToString());
        var data = json.RootElement.GetProperty("data");
        Assert.Equal("Commander", data.GetProperty("resolvedCommanderName").GetString());
        Assert.Equal("1 Sol Ring", data.GetProperty("decklistText").GetString());
        Assert.Equal("hash", data.GetProperty("deckMultisetHash").GetString());
        Assert.Equal("summary", data.GetProperty("inputSummary").GetString());
    }

    [Theory]
    [InlineData("", "claude packet")]
    [InlineData("--ai-platform chatgpt", "chatgpt packet")]
    [InlineData("--ai-platform claude", "claude packet")]
    public async Task Primer_PacketFromSelectedPlatform(string option, string expected)
    {
        using var fixture = new PrimerFixture();
        Assert.Equal(0, await fixture.InvokeAsync($"--bracket cEDH {option}"));
        using var json = JsonDocument.Parse(fixture.Stdout.ToString());
        Assert.True(json.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal(expected, json.RootElement.GetProperty("packet").GetString());
    }

    [Fact]
    public async Task Primer_PlatformMissing_Exit4ToolError()
    {
        using var fixture = new PrimerFixture();
        fixture.Result = fixture.Result with { PromptTextsByPlatform = new Dictionary<string, string>() };
        Assert.Equal(4, await fixture.InvokeAsync("--bracket cEDH"));
        AssertError(fixture, "tool-error", "platform not enabled");
    }

    [Fact]
    public async Task Primer_UnknownBracket_Exit4InputListsValidValues()
    {
        using var fixture = new PrimerFixture();
        Assert.Equal(4, await fixture.InvokeAsync("--bracket invalid"));
        foreach (var bracket in CommanderBracketCatalog.Options)
        {
            AssertError(fixture, "input", bracket.Value);
        }
        Assert.Null(fixture.Request);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Primer_ImportWarningAndNoDecklist_Exit4ToolError(string? decklist)
    {
        using var fixture = new PrimerFixture();
        fixture.Result = fixture.Result with { ImportWarning = "import failed", DecklistText = decklist };
        Assert.Equal(4, await fixture.InvokeAsync("--bracket cEDH"));
        AssertError(fixture, "tool-error", "import failed");
    }

    [Fact]
    public async Task Primer_WarningWithDecklist_OkWithWarning()
    {
        using var fixture = new PrimerFixture();
        fixture.Result = fixture.Result with { ImportWarning = "partial import" };
        Assert.Equal(0, await fixture.InvokeAsync("--bracket cEDH"));
        using var json = JsonDocument.Parse(fixture.Stdout.ToString());
        Assert.True(json.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal("partial import", json.RootElement.GetProperty("warnings")[0].GetString());
        Assert.Equal("partial import", json.RootElement.GetProperty("data").GetProperty("importWarning").GetString());
    }

    [Fact]
    public async Task Primer_PublicUrl_RoutesDeckSource()
    {
        using var fixture = new PrimerFixture();
        Assert.Equal(0, await fixture.InvokeAsync("--bracket cEDH", "https://moxfield.com/decks/example"));
        Assert.Equal(DeckInputSource.PublicUrl, fixture.Request!.DeckInputSource);
        Assert.Equal("https://moxfield.com/decks/example", fixture.Request.DeckUrl);
        Assert.Equal(string.Empty, fixture.Request.DeckText);
    }

    private static void AssertError(PrimerFixture fixture, string code, string message)
    {
        using var json = JsonDocument.Parse(fixture.Stdout.ToString());
        Assert.False(json.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal(code, json.RootElement.GetProperty("error").GetProperty("code").GetString());
        Assert.Contains(message, json.RootElement.GetProperty("error").GetProperty("message").GetString());
    }

    private sealed class PrimerFixture : IDisposable, IDeckPrimerPacketService
    {
        private ServiceProvider? _provider;
        public StringWriter Stdout { get; } = new();
        public DeckPrimerRequest? Request { get; private set; }
        public DeckPrimerPacketResult Result { get; set; } = new("summary", "title", "context",
            new Dictionary<string, string> { ["Claude"] = "claude packet", ["ChatGPT"] = "chatgpt packet" },
            null, ResolvedCommanderName: "Commander", DecklistText: "1 Sol Ring", DeckMultisetHash: "hash");

        public Task<int> InvokeAsync(string options, string deck = "-") => new RootCommand
        {
            AgentToolCommands.Build(BuildHost, name => name == "MTG_DATA_DIR" ? Path.GetTempPath() : null,
                Stdout, new StringWriter(), new StringReader("1 Sol Ring")),
        }.InvokeAsync($"tool primer --knowledge-source local --deck {deck} {options}");

        private ServiceProvider BuildHost(AgentToolHostOptions options)
        {
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSingleton<IFeatureFlagStore, EmptyFlags>();
            services.AddSingleton<FeatureFlagCache>();
            services.AddSingleton<IFeatureFlagCache>(sp => sp.GetRequiredService<FeatureFlagCache>());
            services.AddSingleton<IDeckPrimerPacketService>(this);
            _provider = services.BuildServiceProvider();
            return _provider;
        }

        public Task<DeckPrimerPacketResult> BuildAsync(DeckPrimerRequest request, CancellationToken cancellationToken = default)
        {
            Request = request;
            return Task.FromResult(Result);
        }

        public Task<string?> TryComputeCacheKeyAsync(DeckPrimerRequest request, CancellationToken cancellationToken) =>
            Task.FromResult<string?>(null);

        public void Dispose()
        {
            _provider?.Dispose();
            SqliteConnection.ClearAllPools();
        }
    }

    private sealed class EmptyFlags : IFeatureFlagStore
    {
        public Task<IReadOnlyDictionary<string, bool>> GetAllAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<string, bool>>(new Dictionary<string, bool>());
        public Task SetEnabledAsync(string key, bool enabled, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task EnsureSchemaAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
