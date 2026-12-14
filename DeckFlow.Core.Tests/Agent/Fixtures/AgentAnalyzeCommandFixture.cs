using System.CommandLine;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DeckFlow.CLI.Agent;
using DeckFlow.CLI.AgentTools;
using DeckFlow.CLI.AgentTools.Dto;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Models;
using DeckFlow.Web.Services;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static DeckFlow.Core.Tests.Agent.Fixtures.AgentWorkflowFixture;

namespace DeckFlow.Core.Tests.Agent.Fixtures;

internal sealed class AgentAnalyzeCommandFixture : IDisposable
{
    internal const string CommanderName = "Fixture Commander";
    internal const string OtherCommanderName = "Other Commander";
    internal const string ImportedCardName = "Sol Ring";

    private readonly string _root = Directory.CreateTempSubdirectory("deckflow-analyze-").FullName;
    private readonly FixedClock _clock = new();
    private readonly Probe _probe = new();
    private readonly AgentRunStore _store;
    private readonly RecordingSpellbook _spellbook = new();

    internal AgentAnalyzeCommandFixture()
    {
        var entries = Deck(100);
        var spec = Assert.IsType<AgentRunSpec>(Initialize(Request(AgentMode.Analyze, entries)).Spec);
        RunId = spec.RunId;
        Initial = new AgentDeckRevision
        {
            RevisionId = Id(910),
            IntentRevisionId = Id(911),
            DeckHash = spec.InitialDeckHash,
            Entries = entries,
            CreatedAt = Now
        };
        var catalog = new AgentCommandCardCatalog.Snapshot(AgentCommandCardCatalog.BlobKind,
            new Dictionary<Guid, AgentCommandCardCatalog.Card>
            {
                [Commander] = new() { Name = CommanderName },
                [Id(912)] = new() { Name = OtherCommanderName },
                [Island] = new() { Name = "Island" },
                [Id(913)] = new() { Name = ImportedCardName }
            });

        _store = new AgentRunStore(_root, _probe, _clock);
        Value(_store.Create(spec, Initial, [JsonSerializer.SerializeToElement(catalog, AgentCommandJson.Stored)]));
    }

    internal Guid RunId { get; }
    internal AgentDeckRevision Initial { get; }
    internal AgentRunState State => Value(_store.Open(RunId.ToString("D")));
    internal IReadOnlyList<DeckEntry> SpellbookEntries => _spellbook.Entries;
    internal int CategoryExecutions { get; private set; }

    internal AgentDeckRevision ReadRevision(Guid id) => Value(_store.ReadRevision(RunId.ToString("D"), id));

    internal static string DeckJson(string commander = CommanderName, string card = ImportedCardName) =>
        JsonSerializer.Serialize(new
        {
            SchemaVersion = 1,
            Commanders = new[] { new { Name = commander, Quantity = 1 } },
            Cards = new[] { new { Name = card, Quantity = 1 } }
        }, AgentCommandJson.Output);

    internal string Authorize(string input, Guid? runId = null, string? hash = null) =>
        WriteFile("authorization.json", JsonSerializer.Serialize(new
        {
            SchemaVersion = 1,
            RunId = runId ?? RunId,
            ContentHash = hash ?? Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(input)))
        }, AgentCommandJson.Output));

    internal string WriteFile(string name, string contents)
    {
        var path = System.IO.Path.Combine(_root, name);
        File.WriteAllText(path, contents);
        return path;
    }

    internal Task<(int Code, JsonElement Output)> ImportAsync(string input, string? authorization = null) =>
        authorization is null
            ? InvokeAsync(input, "import", RunId.ToString("D"))
            : InvokeAsync(input, "import", RunId.ToString("D"), "--authorization", authorization);

    internal async Task<Guid> ImportVersionAsync()
    {
        var input = "\uFEFF" + DeckJson() + "\r\n";
        var (code, output) = await ImportAsync(input, Authorize(input));
        Assert.True(code == AgentCommandExitCodes.Ok, output.GetRawText());
        return output.GetProperty("revisionId").GetGuid();
    }

    internal Task<(int Code, JsonElement Output)> ObserveAsync(Guid revision, string tool) =>
        InvokeAsync("", "observe", RunId.ToString("D"), tool, "--revision", revision.ToString("D"));

    private async Task<(int Code, JsonElement Output)> InvokeAsync(string input, params string[] args)
    {
        using var stdin = new StringReader(input);
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var root = new RootCommand
        {
            AgentCommands.Build(name => name == "MTG_DATA_DIR" ? _root : null, stdout, stderr, stdin,
                _clock, _probe, CreateObservation)
        };
        var code = await AgentToolCommandLine.InvokeAsync(root, ["agent", .. args]);
        Assert.Equal("", stderr.ToString());
        using var json = JsonDocument.Parse(stdout.ToString());
        return (code, json.RootElement.Clone());
    }

    private AgentObservationSession CreateObservation(AgentRunStore store, string runId, string dataDir) =>
        new(store, runId, dataDir, _root, _clock, _ => null, async (invocation, invoke, _, token) =>
        {
            object? data;
            if (invocation.Tool == AgentObservationSession.CommanderCategories)
            {
                CategoryExecutions++;
                data = new CommanderCategoriesData(CommanderName, [], [], 0,
                    new CardDeckTotalsData(0, new Dictionary<string, int>()));
            }
            else
            {
                Assert.Equal("spellbook", invocation.Tool);
                using var services = new ServiceCollection()
                    .AddSingleton<ICommanderSpellbookService>(_spellbook)
                    .BuildServiceProvider();
                var outcome = await invoke(services, token);
                Assert.Null(outcome.ErrorMessage);
                data = outcome.Data;
            }

            return new AgentToolEnvelope { Ok = true, Tool = invocation.Tool, KnowledgeSource = "local", Data = data };
        });

    /// <inheritdoc />
    public void Dispose() => Directory.Delete(_root, recursive: true);

    private sealed class Probe : IAgentRunRootProbe
    {
        /// <inheritdoc />
        public AgentRunRootVolume GetVolume(string fullPath) => AgentRunRootVolume.LocalFixedNtfs;
    }

    private sealed class FixedClock : TimeProvider
    {
        /// <inheritdoc />
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class RecordingSpellbook : ICommanderSpellbookService
    {
        internal IReadOnlyList<DeckEntry> Entries { get; private set; } = [];

        /// <inheritdoc />
        public Task<CommanderSpellbookResult?> FindCombosAsync(
            IReadOnlyList<DeckEntry> entries, CancellationToken cancellationToken = default)
        {
            Entries = entries.ToArray();
            return Task.FromResult<CommanderSpellbookResult?>(new CommanderSpellbookResult([], []));
        }
    }
}
