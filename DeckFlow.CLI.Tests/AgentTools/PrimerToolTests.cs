using System.Text.Json;
using DeckFlow.Core.Commander;
using DeckFlow.Core.Models;
using DeckFlow.Web.Models;
using DeckFlow.Web.Services;
using Xunit;
using DeckFlow.Core.Analysis.Primer;

namespace DeckFlow.Core.Tests.AgentTools;

public sealed class PrimerToolTests
{
    [Theory]
    [InlineData("chatgpt", "ChatGPT", "5")]
    [InlineData("claude", "Claude", "uNLImITEd")]
    [InlineData("claude", "Claude", " Unlimited ")]
    public async Task Primer_BuildsRequestWithBracketValueAndPlatform(string option, string key, string bracket)
    {
        using var fixture = new PrimerFixture();
        Assert.Equal(0, await fixture.InvokeAsync($"--bracket \"{bracket}\" --ai-platform {option} --format Commander --deck-name Test"));
        var request = Assert.IsType<DeckPrimerRequest>(fixture.Request);
        Assert.Equal(1, request.WorkflowStep);
        Assert.Equal("Unlimited", request.TargetCommanderBracket);
        Assert.Equal(5, request.TargetCommanderBracketTier);
        Assert.Equal(CommanderRuleset.LoadEmbedded().RulesetId, request.CommanderRulesetId);
        Assert.False(request.CedhIntent);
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
    [InlineData("5")]
    [InlineData("Unlimited")]
    public async Task Primer_CedhIntentWithTierFive_SetsRequestIntent(string bracket)
    {
        using var fixture = new PrimerFixture();
        Assert.Equal(0, await fixture.InvokeAsync($"--bracket {bracket} --cedh-intent"));
        Assert.True(Assert.IsType<DeckPrimerRequest>(fixture.Request).CedhIntent);
    }

    [Fact]
    public async Task Primer_CedhIntentWithTierFour_ReturnsInputError()
    {
        using var fixture = new PrimerFixture();
        var tier = CommanderRuleset.LoadEmbedded().GetTier(5);
        Assert.Equal(4, await fixture.InvokeAsync("--bracket 4 --cedh-intent"));
        AssertError(fixture, "input", $"--cedh-intent is valid only with tier 5 ({tier.Name}).");
        Assert.Null(fixture.Request);
    }

    [Theory]
    [InlineData("", "claude packet")]
    [InlineData("--ai-platform chatgpt", "chatgpt packet")]
    [InlineData("--ai-platform claude", "claude packet")]
    public async Task Primer_PacketFromSelectedPlatform(string option, string expected)
    {
        using var fixture = new PrimerFixture();
        Assert.Equal(0, await fixture.InvokeAsync($"--bracket Unlimited {option}"));
        using var json = JsonDocument.Parse(fixture.Stdout.ToString());
        Assert.True(json.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal(expected, json.RootElement.GetProperty("packet").GetString());
    }

    [Fact]
    public async Task Primer_PlatformMissing_Exit4ToolError()
    {
        using var fixture = new PrimerFixture();
        fixture.Result = fixture.Result with { PromptTextsByPlatform = new Dictionary<string, string>() };
        Assert.Equal(4, await fixture.InvokeAsync("--bracket Unlimited"));
        AssertError(fixture, "tool-error", "platform not enabled");
    }

    /// <summary>Verifies that retired bracket names report their current replacements.</summary>
    [Theory]
    [InlineData("Optimized", "4 (High-Power)")]
    [InlineData("cEDH", "5 (Unlimited)")]
    public async Task Primer_RetiredBracket_Exit4IdentifiesReplacement(string bracket, string replacement)
    {
        using var fixture = new PrimerFixture();
        Assert.Equal(4, await fixture.InvokeAsync($"--bracket {bracket}"));
        AssertError(fixture, "input", $"'{bracket}' is a retired bracket name; use {replacement}. Valid values: 1 (Exhibition), 2 (Battlecruiser), 3 (Clash), 4 (High-Power), 5 (Unlimited).");
        Assert.Null(fixture.Request);
    }

    [Theory]
    [InlineData("invalid")]
    public async Task Primer_InvalidBracket_Exit4InputListsValidValues(string bracket)
    {
        using var fixture = new PrimerFixture();
        Assert.Equal(4, await fixture.InvokeAsync($"--bracket {bracket}"));
        AssertError(fixture, "input", "Unknown bracket. Valid values: 1 (Exhibition), 2 (Battlecruiser), 3 (Clash), 4 (High-Power), 5 (Unlimited).");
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
        Assert.Equal(4, await fixture.InvokeAsync("--bracket Unlimited"));
        AssertError(fixture, "tool-error", "import failed");
    }

    [Fact]
    public async Task Primer_WarningWithDecklist_OkWithWarning()
    {
        using var fixture = new PrimerFixture();
        fixture.Result = fixture.Result with { ImportWarning = "partial import" };
        Assert.Equal(0, await fixture.InvokeAsync("--bracket Unlimited"));
        using var json = JsonDocument.Parse(fixture.Stdout.ToString());
        Assert.True(json.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal("partial import", json.RootElement.GetProperty("warnings")[0].GetString());
        Assert.Equal("partial import", json.RootElement.GetProperty("data").GetProperty("importWarning").GetString());
    }

    [Fact]
    public async Task Primer_PublicUrl_RoutesDeckSource()
    {
        using var fixture = new PrimerFixture();
        Assert.Equal(0, await fixture.InvokeAsync("--bracket Unlimited", "https://moxfield.com/decks/example"));
        Assert.Equal(DeckInputSource.PublicUrl, fixture.Request!.DeckInputSource);
        Assert.Equal("https://moxfield.com/decks/example", fixture.Request.DeckUrl);
        Assert.Equal(string.Empty, fixture.Request.DeckText);
    }

    [Fact]
    public async Task Primer_NoSectionsOption_SendsBracketPreset()
    {
        using var fixture = new PrimerFixture();
        Assert.Equal(0, await fixture.InvokeAsync("--bracket 4"));
        var request = Assert.IsType<DeckPrimerRequest>(fixture.Request);
        Assert.NotEmpty(request.SelectedSectionIds);
        Assert.Equal(PrimerSectionCatalog.GetPresetForBracket(request.TargetCommanderBracket, cedhIntent: false),
            request.SelectedSectionIds);
    }

    [Fact]
    public async Task Primer_NoSectionsOptionWithCedhIntent_SendsCedhPreset()
    {
        using var fixture = new PrimerFixture();
        Assert.Equal(0, await fixture.InvokeAsync("--bracket 5 --cedh-intent"));
        var request = Assert.IsType<DeckPrimerRequest>(fixture.Request);
        Assert.NotEmpty(request.SelectedSectionIds);
        Assert.Equal(PrimerSectionCatalog.GetPresetForBracket(request.TargetCommanderBracket, cedhIntent: true),
            request.SelectedSectionIds);
    }

    [Fact]
    public async Task Primer_SectionsOption_CommaSeparated_SendsRequestedIds()
    {
        using var fixture = new PrimerFixture();
        var bracket = CommanderBracketCatalog.FindByNumber(4)!;
        var preset = PrimerSectionCatalog.GetPresetForBracket(bracket.Value, cedhIntent: false);
        var ids = PrimerSectionCatalog.AllSections.Select(section => section.Id).Where(preset.Contains).Take(2).ToArray();

        Assert.Equal(0, await fixture.InvokeAsync($"--bracket 4 --sections {ids[0]},{ids[1]}"));
        var request = Assert.IsType<DeckPrimerRequest>(fixture.Request);
        var comparer = StringComparer.OrdinalIgnoreCase;
        Assert.Equal(ids.Order(comparer), request.SelectedSectionIds.Order(comparer), comparer);
    }

    [Fact]
    public async Task Primer_SectionsOption_RepeatedAndCaseInsensitive_SendsRequestedIds()
    {
        using var fixture = new PrimerFixture();
        var id1 = PrimerSectionCatalog.AllSections[0].Id;
        var id2 = PrimerSectionCatalog.AllSections[1].Id;

        Assert.Equal(0, await fixture.InvokeAsync($"--bracket 4 --sections {id1} --sections {id2.ToUpperInvariant()}"));
        var request = Assert.IsType<DeckPrimerRequest>(fixture.Request);
        Assert.Equal(2, request.SelectedSectionIds.Count);
        Assert.Contains(id1, request.SelectedSectionIds, StringComparer.OrdinalIgnoreCase);
        Assert.Contains(id2, request.SelectedSectionIds, StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Primer_SectionsOption_UnknownId_Exit4InputError()
    {
        using var fixture = new PrimerFixture();
        var id = PrimerSectionCatalog.AllSections[0].Id;

        Assert.Equal(4, await fixture.InvokeAsync($"--bracket 4 --sections {id},not-a-section"));
        AssertError(fixture, "input", "not-a-section");
        Assert.Null(fixture.Request);
    }

    [Fact]
    public async Task Primer_SectionsOption_CedhOnlyIdAtTierFour_Exit4InputError()
    {
        using var fixture = new PrimerFixture();
        var cedhOnlyId = PrimerSectionCatalog.CedhOnlySectionIds.First();
        var availableId = PrimerSectionCatalog.AllSections[0].Id;

        Assert.Equal(4, await fixture.InvokeAsync($"--bracket 4 --sections {cedhOnlyId},{availableId}"));
        AssertError(fixture, "input", cedhOnlyId);
        Assert.Null(fixture.Request);
    }

    [Fact]
    public async Task Primer_SectionsOption_CasualOnlyIdWithCedhIntent_Exit4InputError()
    {
        using var fixture = new PrimerFixture();
        var casualOnlyId = PrimerSectionCatalog.CasualOnlySectionIds.First();

        Assert.Equal(4, await fixture.InvokeAsync($"--bracket 5 --cedh-intent --sections {casualOnlyId}"));
        AssertError(fixture, "input", casualOnlyId);
        Assert.Null(fixture.Request);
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
        private readonly AgentToolTestHost _host = new();
        public StringWriter Stdout { get; } = new();
        public DeckPrimerRequest? Request { get; private set; }
        public DeckPrimerPacketResult Result { get; set; } = new("summary", "title", "context",
            new Dictionary<string, string> { ["Claude"] = "claude packet", ["ChatGPT"] = "chatgpt packet" },
            null, ResolvedCommanderName: "Commander", DecklistText: "1 Sol Ring", DeckMultisetHash: "hash");

        public Task<int> InvokeAsync(string options, string deck = "-") =>
            _host.InvokeAsync<IDeckPrimerPacketService>($"tool primer --knowledge-source local --deck {deck} {options}", this, Stdout);

        public Task<DeckPrimerPacketResult> BuildAsync(DeckPrimerRequest request, CancellationToken cancellationToken = default)
        {
            Request = request;
            return Task.FromResult(Result);
        }

        public Task<string?> TryComputeCacheKeyAsync(DeckPrimerRequest request, CancellationToken cancellationToken) =>
            Task.FromResult<string?>(null);

        public void Dispose()
        {
            _host.Dispose();
        }
    }
}
