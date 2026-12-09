using System.CommandLine;
using System.Text.Json;
using DeckFlow.CLI.AgentTools;
using DeckFlow.Web.Models;
using DeckFlow.Web.Models.CutLab;
using DeckFlow.Web.Services.CutLab;
using DeckFlow.Web.Services.FeatureFlags;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DeckFlow.Core.Tests.AgentTools;

public sealed class CutLabToolTests
{
    [Theory]
    [InlineData("-", DeckInputSource.PasteText)]
    [InlineData("https://moxfield.com/decks/example", DeckInputSource.PublicUrl)]
    public async Task CutLab_FreshRequest_NoStateOrCardAction(string deck, DeckInputSource source)
    {
        using var fixture = new CutLabFixture();
        Assert.Equal(0, await fixture.InvokeAsync($"--deck {deck} --primary-plan combo --secondary-plan control --bracket 3 --play-experience interactive --commander Atraxa --include-sideboard --include-maybeboard"));
        var request = Assert.IsType<CutLabRequest>(fixture.Request);
        Assert.Equal(source, request.DeckInputSource);
        Assert.Equal(source == DeckInputSource.PublicUrl ? deck : string.Empty, request.DeckUrl);
        Assert.Equal(source == DeckInputSource.PasteText ? "1 Sol Ring" : string.Empty, request.DeckText);
        Assert.Equal("combo", request.PrimaryPlan);
        Assert.Equal("control", request.SecondaryPlan);
        Assert.Equal(3, request.Bracket);
        Assert.Equal("interactive", request.PlayExperience);
        Assert.Equal("Atraxa", request.SelectedCommander);
        Assert.True(request.IncludeSideboard);
        Assert.True(request.IncludeMaybeboard);
        Assert.Empty(request.CutLabStateJson);
        Assert.Empty(request.CardName);
        Assert.Equal(0, request.Delta);
    }

    [Fact]
    public async Task CutLab_MapsFindingsRoundPlanDeltas()
    {
        using var fixture = new CutLabFixture
        {
            Result = new CutLabProcessResult
            {
                HasResult = true,
                DeckName = "Example",
                CardCount = 104,
                IsLegal = false,
                BoardCounts = new BoardCounts { MainboardCount = 100, SideboardCount = 3, MaybeboardCount = 1 },
                BannedCardsPresent = ["Black Lotus"],
                Warnings = ["import warning"],
                RoleAssignmentsByCardName = new Dictionary<string, IReadOnlyList<string>> { ["Sol Ring"] = ["ramp"] },
                ResolvedFloors = [new CutLabResolvedFloor { Role = "ramp", Floor = 10 }],
                Findings = new CutLabStructuralFindingsResult(
                    [new CutLabFinding(CutLabFindingKind.CurveCongestion, "Crowded curve", "Trim expensive cards",
                        [new CutLabFindingEvidence("Sol Ring", 1)])], true, true),
                RoundPlan = new CutLabRoundPlan { Queue = [], CardsRemainingToTarget = 4 },
                InitialProposalDeltas = new CutLabProposalDeltas { CardName = "Sol Ring", ChangedFamilyCount = 2 },
            },
        };
        Assert.Equal(0, await fixture.InvokeAsync("--deck -"));
        using var json = fixture.Json();
        var data = json.RootElement.GetProperty("data");
        Assert.Equal("Example", data.GetProperty("deckName").GetString());
        Assert.Equal(104, data.GetProperty("cardCount").GetInt32());
        Assert.False(data.GetProperty("isLegal").GetBoolean());
        Assert.Equal("Black Lotus", data.GetProperty("bannedCardsPresent")[0].GetString());
        Assert.Equal(3, data.GetProperty("boardCounts").GetProperty("sideboardCount").GetInt32());
        Assert.Equal("ramp", data.GetProperty("roleAssignmentsByCardName").GetProperty("Sol Ring")[0].GetString());
        Assert.Equal(10, data.GetProperty("resolvedFloors")[0].GetProperty("floor").GetInt32());
        Assert.True(data.GetProperty("findings").GetProperty("comboDataAvailable").GetBoolean());
        Assert.Equal("Crowded curve", data.GetProperty("findings").GetProperty("findings")[0].GetProperty("heading").GetString());
        Assert.Equal(4, data.GetProperty("roundPlan").GetProperty("cardsRemainingToTarget").GetInt32());
        Assert.Equal("Sol Ring", data.GetProperty("initialProposalDeltas").GetProperty("cardName").GetString());
        Assert.Equal("import warning", json.RootElement.GetProperty("warnings")[0].GetString());
        Assert.Equal(JsonValueKind.Null, json.RootElement.GetProperty("packet").ValueKind);
    }

    [Fact]
    public async Task CutLab_ExcludedMembersAbsentFromJson()
    {
        using var fixture = new CutLabFixture { Result = new CutLabProcessResult { HasResult = true, SerializedStateJson = "private state" } };
        Assert.Equal(0, await fixture.InvokeAsync("--deck -"));
        using var json = fixture.Json();
        AssertExcluded(json.RootElement);
    }

    private static void AssertExcluded(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                Assert.DoesNotContain(property.Name, new[] { "state", "serializedStateJson", "cardTextByCardName", "comboBadgeByCardName", "currentSnapshot" });
                AssertExcluded(property.Value);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                AssertExcluded(item);
            }
        }
    }

    [Theory]
    [InlineData("private deck could not be imported")]
    [InlineData("service error")]
    public async Task CutLab_ErrorMessage_Exit4(string message)
    {
        using var fixture = new CutLabFixture { Result = new CutLabProcessResult { HasResult = true, ErrorMessage = message } };
        Assert.Equal(4, await fixture.InvokeAsync("--deck -"));
        using var json = fixture.Json();
        Assert.Equal("tool-error", json.RootElement.GetProperty("error").GetProperty("code").GetString());
        Assert.Equal(message, json.RootElement.GetProperty("error").GetProperty("message").GetString());
    }

    [Fact]
    public async Task CutLab_NoResult_Exit4()
    {
        using var fixture = new CutLabFixture { Result = new CutLabProcessResult() };
        Assert.Equal(4, await fixture.InvokeAsync("--deck -"));
        using var json = fixture.Json();
        Assert.Equal("tool-error", json.RootElement.GetProperty("error").GetProperty("code").GetString());
        Assert.Equal("no analysis produced", json.RootElement.GetProperty("error").GetProperty("message").GetString());
    }

    [Fact]
    public async Task CutLab_CommanderSelectionRequired_Exit0WithChoices()
    {
        using var fixture = new CutLabFixture { Result = new CutLabProcessResult { CommanderSelectionRequired = true, CommanderChoices = ["Atraxa", "Tymna"] } };
        Assert.Equal(0, await fixture.InvokeAsync("--deck -"));
        using var json = fixture.Json();
        var data = json.RootElement.GetProperty("data");
        Assert.True(data.GetProperty("commanderSelectionRequired").GetBoolean());
        Assert.Equal(2, data.GetProperty("commanderChoices").GetArrayLength());
        Assert.Equal("Tymna", data.GetProperty("commanderChoices")[1].GetString());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(6)]
    public async Task CutLab_InvalidBracket_Exit4(int bracket)
    {
        using var fixture = new CutLabFixture();
        Assert.Equal(4, await fixture.InvokeAsync($"--deck - --bracket {bracket}"));
        Assert.Null(fixture.Request);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    public async Task CutLab_BracketBoundary_Accepted(int bracket)
    {
        using var fixture = new CutLabFixture();
        Assert.Equal(0, await fixture.InvokeAsync($"--deck - --bracket {bracket}"));
        Assert.Equal(bracket, fixture.Request!.Bracket);
    }

    private sealed class CutLabFixture : IDisposable, ICutLabPageService
    {
        private ServiceProvider? _provider;
        private readonly StringWriter _stdout = new();
        public CutLabRequest? Request { get; private set; }
        public CutLabProcessResult Result { get; init; } = new() { HasResult = true };

        public Task<int> InvokeAsync(string options) => new RootCommand
        {
            AgentToolCommands.Build(BuildHost, name => name == "MTG_DATA_DIR" ? Path.GetTempPath() : null,
                _stdout, new StringWriter(), new StringReader("1 Sol Ring")),
        }.InvokeAsync($"tool cutlab --knowledge-source local {options}");

        public JsonDocument Json() => JsonDocument.Parse(_stdout.ToString());

        private ServiceProvider BuildHost(AgentToolHostOptions options)
        {
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSingleton<IFeatureFlagStore, EmptyFlags>();
            services.AddSingleton<FeatureFlagCache>();
            services.AddSingleton<IFeatureFlagCache>(sp => sp.GetRequiredService<FeatureFlagCache>());
            services.AddSingleton<ICutLabPageService>(this);
            _provider = services.BuildServiceProvider();
            return _provider;
        }

        public Task<CutLabProcessResult> ProcessAsync(CutLabRequest request, CancellationToken cancellationToken = default)
        {
            Request = request;
            return Task.FromResult(Result);
        }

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
