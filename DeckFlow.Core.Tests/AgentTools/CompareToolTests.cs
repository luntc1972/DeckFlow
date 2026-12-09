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

public sealed class CompareToolTests
{
    [Theory]
    [InlineData("claude", "Claude")]
    [InlineData("chatgpt", "ChatGPT")]
    public async Task Compare_BothDecksAndBrackets_RequestNormalized(string platform, string key)
    {
        using var fixture = new CompareFixture();
        Assert.Equal(0, await fixture.InvokeAsync($"--deck-a https://archidekt.com/decks/123 --deck-b - --bracket-a cedh --bracket-b CEDH --deck-a-name Alpha --deck-b-name Beta --ai-platform {platform}"));
        var request = Assert.IsType<DeckComparisonRequest>(fixture.Request);
        Assert.Equal(DeckInputSource.PublicUrl, request.DeckAInputSource);
        Assert.Equal("https://archidekt.com/decks/123", request.DeckAUrl);
        Assert.Equal(request.DeckAUrl, request.DeckASource);
        Assert.Equal(string.Empty, request.DeckAText);
        Assert.Equal(DeckInputSource.PasteText, request.DeckBInputSource);
        Assert.Equal("1 Sol Ring", request.DeckBText);
        Assert.Equal(request.DeckBText, request.DeckBSource);
        Assert.Equal(string.Empty, request.DeckBUrl);
        Assert.Equal(CommanderBracketCatalog.Find("cedh")!.Value, request.DeckABracket);
        Assert.Equal(request.DeckABracket, request.DeckBBracket);
        Assert.Equal("Alpha", request.DeckAName);
        Assert.Equal("Beta", request.DeckBName);
        Assert.Equal(key, request.TargetAiPlatform);
        using var json = JsonDocument.Parse(fixture.Stdout.ToString());
        var root = json.RootElement;
        Assert.True(root.GetProperty("ok").GetBoolean());
        Assert.Equal("compare", root.GetProperty("tool").GetString());
        Assert.Equal("comparison packet", root.GetProperty("packet").GetString());
        Assert.Empty(root.GetProperty("warnings").EnumerateArray());
        var expected = new Dictionary<string, string>
        {
            ["deckAListText"] = "list A",
            ["deckBListText"] = "list B",
            ["deckAComboText"] = "combo A",
            ["deckBComboText"] = "combo B",
            ["resolvedDeckACommander"] = "Commander A",
            ["resolvedDeckBCommander"] = "Commander B",
            ["comparisonContextText"] = "context",
            ["comparisonSchemaJson"] = "schema",
            ["followUpPromptText"] = "follow-up",
        };
        var data = root.GetProperty("data");
        Assert.Equal(expected.Count, data.EnumerateObject().Count());
        foreach (var (name, value) in expected)
        {
            Assert.Equal(value, data.GetProperty(name).GetString());
        }
    }

    [Fact]
    public async Task Compare_StdinAndFile_MapsInputsAndDefaults()
    {
        var path = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(path, "1 Mana Vault");
            using var fixture = new CompareFixture();
            Assert.Equal(0, await fixture.InvokeAsync($"--deck-a - --deck-b \"{path}\" --bracket-a cedh --bracket-b cedh"));
            var request = Assert.IsType<DeckComparisonRequest>(fixture.Request);
            Assert.Equal(DeckInputSource.PasteText, request.DeckAInputSource);
            Assert.Equal("1 Sol Ring", request.DeckASource);
            Assert.Equal(DeckInputSource.PasteText, request.DeckBInputSource);
            Assert.Equal("1 Mana Vault", request.DeckBSource);
            Assert.Equal("Claude", request.TargetAiPlatform);
            Assert.Equal(string.Empty, request.DeckAName);
            Assert.Equal(string.Empty, request.DeckBName);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Compare_BothDecksStdin_Exit4Input()
    {
        using var fixture = new CompareFixture();
        Assert.Equal(4, await fixture.InvokeAsync("--deck-a - --deck-b - --bracket-a cedh --bracket-b cedh"));
        AssertError(fixture, "input", "stdin");
        Assert.Null(fixture.Request);
    }

    [Theory]
    [InlineData("unknown", "cedh")]
    [InlineData("cedh", "unknown")]
    public async Task Compare_UnknownBracket_Exit4ListsValid(string bracketA, string bracketB)
    {
        using var fixture = new CompareFixture();
        Assert.Equal(4, await fixture.InvokeAsync($"--deck-a - --deck-b https://moxfield.com/decks/123 --bracket-a {bracketA} --bracket-b {bracketB}"));
        foreach (var bracket in CommanderBracketCatalog.Options)
        {
            AssertError(fixture, "input", bracket.Value);
        }
        Assert.Null(fixture.Request);
    }

    [Theory]
    [InlineData("A")]
    [InlineData("B")]
    public async Task Compare_DeckLoadFails_Exit4ToolErrorWithMessage(string side)
    {
        using var fixture = new CompareFixture { ErrorMessage = $"Deck {side} parse failed: private deck" };
        Assert.Equal(4, await fixture.InvokeAsync("--deck-a - --deck-b https://moxfield.com/decks/123 --bracket-a cedh --bracket-b cedh"));
        AssertError(fixture, "tool-error", fixture.ErrorMessage);
    }

    private static void AssertError(CompareFixture fixture, string code, string message)
    {
        using var json = JsonDocument.Parse(fixture.Stdout.ToString());
        Assert.False(json.RootElement.GetProperty("ok").GetBoolean());
        var error = json.RootElement.GetProperty("error");
        Assert.Equal(code, error.GetProperty("code").GetString());
        Assert.Contains(message, error.GetProperty("message").GetString());
    }

    private sealed class CompareFixture : IDisposable, IDeckComparisonService
    {
        private ServiceProvider? _provider;
        public StringWriter Stdout { get; } = new();
        public DeckComparisonRequest? Request { get; private set; }
        public string? ErrorMessage { get; init; }

        public Task<int> InvokeAsync(string options) => new RootCommand
        {
            AgentToolCommands.Build(BuildHost, name => name == "MTG_DATA_DIR" ? Path.GetTempPath() : null,
                Stdout, new StringWriter(), new StringReader("1 Sol Ring")),
        }.InvokeAsync($"tool compare --knowledge-source local {options}");

        private ServiceProvider BuildHost(AgentToolHostOptions options)
        {
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSingleton<IFeatureFlagStore, EmptyFlags>();
            services.AddSingleton<FeatureFlagCache>();
            services.AddSingleton<IFeatureFlagCache>(sp => sp.GetRequiredService<FeatureFlagCache>());
            services.AddSingleton<IDeckComparisonService>(this);
            _provider = services.BuildServiceProvider();
            return _provider;
        }

        public Task<DeckComparisonResult> BuildAsync(DeckComparisonRequest request, CancellationToken cancellationToken)
        {
            Request = request;
            if (ErrorMessage is not null)
            {
                throw new InvalidOperationException(ErrorMessage);
            }

            return Task.FromResult(new DeckComparisonResult("summary", "list A", "list B", "combo A", "combo B",
                "context", "comparison packet", "follow-up", "schema", null, null, "Commander A", "Commander B"));
        }

        public Task<string?> TryComputeCacheKeyAsync(DeckComparisonRequest request, CancellationToken cancellationToken) =>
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
