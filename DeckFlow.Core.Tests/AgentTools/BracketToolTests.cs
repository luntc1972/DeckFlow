using System.CommandLine;
using System.Text.Json;
using DeckFlow.CLI.AgentTools;
using DeckFlow.Core.Commander;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Models;
using DeckFlow.Core.Tests.Commander;
using DeckFlow.Web.Extensions;
using DeckFlow.Web.Services;
using DeckFlow.Web.Services.Http;
using Microsoft.Extensions.DependencyInjection;

namespace DeckFlow.Core.Tests.AgentTools;

[Collection(BracketWorkingDirectoryCollection.Name)]
public sealed class BracketToolTests
{
    private const string ProvisionalWarning = "Combo lookup was unavailable, so the bracket floor may be higher.";

    [Theory]
    [MemberData(nameof(SharedBracketFixture.Cases), MemberType = typeof(SharedBracketFixture))]
    public async Task Tool_SharedBracketFixture_MatchesExpectedAssessment(string name)
    {
        var deck = SharedBracketFixture.Decks[name];
        using var fixture = new BracketFixture(deck: deck);
        var input = deck.Companion is null ? "-" : BracketFixture.MoxfieldUrl;
        var declaredPlan = deck.DeclaredExtraTurnPlan ? " --declared-extra-turn-plan" : "";

        Assert.Equal(0, await fixture.InvokeAsync(
            $"--deck {input} --deck-name \"Fixture Deck\" --ai-platform chatgpt{declaredPlan}",
            FormatDeck(deck.Cards)));

        using var json = JsonDocument.Parse(fixture.Stdout.ToString());
        var data = json.RootElement.GetProperty("data");
        Assert.Equal(SharedBracketFixture.RulesetId, data.GetProperty("rulesetId").GetString());
        Assert.Equal("2026-12-14", data.GetProperty("effectiveDate").GetString());
        Assert.Equal(deck.Floor, data.GetProperty("floor").GetInt32());
        Assert.Equal(deck.FloorReasonCodes.Select(code => code.ToString()),
            data.GetProperty("floorReasons").EnumerateArray().Select(reason => reason.GetProperty("code").GetString()));
        Assert.Equal(deck.BanFindings.Select(finding => (finding.CardName, finding.Source.ToString(), finding.Placement.ToString())),
            data.GetProperty("banFindings").EnumerateArray().Select(finding =>
                (finding.GetProperty("cardName").GetString()!, finding.GetProperty("source").GetString()!,
                    finding.GetProperty("placement").GetString()!)));
        Assert.Equal(deck.Companion is null ? null : BracketFixture.ImportWarning, data.GetProperty("importWarning").GetString());
        if (deck.Companion is not null)
        {
            var warning = Assert.Single(json.RootElement.GetProperty("warnings").EnumerateArray());
            Assert.Equal(BracketFixture.ImportWarning, warning.GetString());
        }

        Assert.Equal(JsonValueKind.Null, data.GetProperty("targetTier").ValueKind);
        Assert.Contains("Bracket Classification: Fixture Deck", json.RootElement.GetProperty("packet").GetString());
    }

    [Theory]
    [InlineData(CommanderComboEvidenceStatus.Found, 4, false)]
    [InlineData(CommanderComboEvidenceStatus.CheckedNone, 2, false)]
    [InlineData(CommanderComboEvidenceStatus.Unavailable, 2, true)]
    public async Task Tool_SpellbookAvailability_ReturnsExpectedFloor(
        CommanderComboEvidenceStatus status, int floor, bool provisional)
    {
        var spellbook = status switch
        {
            CommanderComboEvidenceStatus.Found => FakeSpellbookService.Found,
            CommanderComboEvidenceStatus.CheckedNone => FakeSpellbookService.None,
            CommanderComboEvidenceStatus.Unavailable => FakeSpellbookService.Unavailable,
            _ => throw new ArgumentOutOfRangeException(nameof(status)),
        };
        using var fixture = new BracketFixture(spellbook);
        Assert.Equal(0, await fixture.InvokeAsync("--deck - --target 2", "1 Exquisite Blood\n1 Sanguine Bond"));

        using var json = JsonDocument.Parse(fixture.Stdout.ToString());
        var data = json.RootElement.GetProperty("data");
        Assert.Equal(floor, data.GetProperty("floor").GetInt32());
        Assert.Equal(provisional, data.GetProperty("isProvisional").GetBoolean());
        string[] expectedWarnings = provisional ? [ProvisionalWarning] : [];
        Assert.Equal(expectedWarnings,
            json.RootElement.GetProperty("warnings").EnumerateArray().Select(warning => warning.GetString()));
        Assert.Equal(2, data.GetProperty("targetTier").GetInt32());

        var floorReasons = data.GetProperty("floorReasons");
        var targetReasons = data.GetProperty("targetReasons");
        if (status == CommanderComboEvidenceStatus.Found)
        {
            var reason = Assert.Single(targetReasons.EnumerateArray());
            Assert.Equal(nameof(CommanderConstraintCode.TwoCardCombo), reason.GetProperty("code").GetString());
            Assert.Equal(new[] { "Exquisite Blood", "Sanguine Bond" },
                reason.GetProperty("affectedCards").EnumerateArray().Select(card => card.GetString()));
            Assert.Equal(1, reason.GetProperty("count").GetInt32());
            Assert.Equal(0, reason.GetProperty("limit").GetInt32());
            Assert.Equal(JsonValueKind.Null, reason.GetProperty("category").ValueKind);
            Assert.Equal(targetReasons.GetRawText(), floorReasons.GetRawText());
        }
        else
        {
            Assert.Empty(floorReasons.EnumerateArray());
            Assert.Empty(targetReasons.EnumerateArray());
        }
    }

    [Fact]
    public async Task Tool_TargetBelowFloor_ReturnsDistinctFloorAndTargetReasons()
    {
        using var fixture = new BracketFixture();
        Assert.Equal(0, await fixture.InvokeAsync("--deck - --target 2", "1 Mana Vault"));

        using var json = JsonDocument.Parse(fixture.Stdout.ToString());
        var data = json.RootElement.GetProperty("data");
        Assert.Equal(4, data.GetProperty("floor").GetInt32());
        Assert.Equal(2, data.GetProperty("targetTier").GetInt32());
        Assert.Equal(new[] { nameof(CommanderConstraintCode.GameChangerCategoryCap) },
            data.GetProperty("floorReasons").EnumerateArray().Select(reason => reason.GetProperty("code").GetString()));
        Assert.Equal(new[] { nameof(CommanderConstraintCode.GameChangerTotal), nameof(CommanderConstraintCode.GameChangerCategoryCap) },
            data.GetProperty("targetReasons").EnumerateArray().Select(reason => reason.GetProperty("code").GetString()));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(6)]
    public async Task Tool_TargetOutsideRange_ReturnsInputError(int target)
    {
        using var fixture = new BracketFixture();

        Assert.Equal(4, await fixture.InvokeAsync($"--deck - --target {target}"));

        using var json = JsonDocument.Parse(fixture.Stdout.ToString());
        var error = json.RootElement.GetProperty("error");
        Assert.Equal("input", error.GetProperty("code").GetString());
        Assert.Equal("Target bracket must be between 1 and 5.", error.GetProperty("message").GetString());
    }

    [Fact]
    public async Task Tool_DifferentWorkingDirectory_ReturnsSameAssessmentAndPacket()
    {
        var deck = SharedBracketFixture.Decks["Declared multi-extra-turn plan"];
        var deckText = FormatDeck(deck.Cards);
        using var baseline = new BracketFixture();
        Assert.Equal(0, await baseline.InvokeAsync("--deck -", deckText));

        var originalDirectory = Directory.GetCurrentDirectory();
        var tempDirectory = Directory.CreateTempSubdirectory("deckflow-bracket-");
        using var relocated = new BracketFixture();
        try
        {
            var deckPath = Path.Combine(tempDirectory.FullName, "deck.txt");
            File.WriteAllText(deckPath, deckText);
            Directory.SetCurrentDirectory(tempDirectory.FullName);
            Assert.Equal(0, await relocated.InvokeAsync($"--deck \"{deckPath}\""));
        }
        finally
        {
            Directory.SetCurrentDirectory(originalDirectory);
            tempDirectory.Delete(recursive: true);
        }

        using var expected = JsonDocument.Parse(baseline.Stdout.ToString());
        using var actual = JsonDocument.Parse(relocated.Stdout.ToString());
        var data = actual.RootElement.GetProperty("data");
        Assert.Equal(SharedBracketFixture.RulesetId, data.GetProperty("rulesetId").GetString());
        Assert.Equal(deck.Cards,
            data.GetProperty("reviewExtraTurnCards").EnumerateArray().Select(card => card.GetString()));
        Assert.Equal(expected.RootElement.GetProperty("data").GetRawText(), data.GetRawText());
        Assert.Equal(expected.RootElement.GetProperty("packet").GetString(), actual.RootElement.GetProperty("packet").GetString());
    }

    private static string FormatDeck(IEnumerable<string> cards) =>
        string.Join("\n", cards.Select(card => $"1 {card}"));

    private sealed class BracketFixture(
        FakeSpellbookService? spellbook = null, SharedBracketFixture? deck = null) : IDisposable
    {
        public const string MoxfieldUrl = "https://www.moxfield.com/decks/example";
        public const string ImportWarning = "Imported via the fallback.";
        public StringWriter Stdout { get; } = new();

        public async Task<int> InvokeAsync(string arguments, string deckText = "1 Island")
        {
            using var stdin = new StringReader(deckText);
            using var stderr = new StringWriter();
            var root = new RootCommand
            {
                AgentToolCommands.Build(BuildHost, (_, _) => Task.CompletedTask,
                    name => name == "MTG_DATA_DIR" ? Path.GetTempPath() : null, Stdout, stderr, stdin),
            };
            return await root.InvokeAsync($"tool bracket --knowledge-source local {arguments}");
        }

        private ServiceProvider BuildHost(AgentToolHostOptions options)
        {
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddMemoryCache();
            services.AddDeckFlowHttpClients();
            services.AddDeckFlowResiliencePipelines();
            services.AddDeckFlowScryfallServices();
            services.AddDeckFlowToolServices(options.ContentRoot);
            services.AddSingleton<ICommanderSpellbookService>(spellbook ?? FakeSpellbookService.None);
            if (deck?.Companion is not null)
            {
                services.AddSingleton<IMoxfieldDeckImporter>(new CompanionDeckImporter(deck));
            }

            return services.BuildServiceProvider();
        }

        public void Dispose() => Stdout.Dispose();
    }

    private sealed class CompanionDeckImporter(SharedBracketFixture deck) : IMoxfieldDeckImporter
    {
        public Task<List<DeckEntry>> ImportAsync(string urlOrDeckId, CancellationToken cancellationToken = default) =>
            Task.FromResult(deck.Cards.Select(card => new DeckEntry
            {
                Name = card,
                NormalizedName = card.ToLowerInvariant(),
                Board = "mainboard",
                Quantity = 1,
            }).ToList());

        public async Task<MoxfieldImportResult> ImportWithSourceAsync(
            string urlOrDeckId, CancellationToken cancellationToken = default) =>
            new(await ImportAsync(urlOrDeckId, cancellationToken), MoxfieldImportSource.CommanderSpellbookFallback,
                BracketFixture.ImportWarning, deck.Companion);
    }
}
