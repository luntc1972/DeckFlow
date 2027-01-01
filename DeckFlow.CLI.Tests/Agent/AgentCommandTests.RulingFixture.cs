using System.CommandLine;
using System.Text.Json;
using DeckFlow.CLI.Agent;
using DeckFlow.CLI.AgentTools;
using DeckFlow.CLI.AgentTools.Rulings;
using DeckFlow.Core.Agent;
using DeckFlow.Core.CutLab;

namespace DeckFlow.Core.Tests.Agent;

public sealed partial class AgentCommandTests
{
    private sealed class RulingFixture : IDisposable
    {
        internal const string DeckName = "fixture-deck";
        internal const string CardName = "Fixture Cut";
        internal const string Reason = "Ruling reason supplied by the agent.";

        private readonly Fixture _run;

        internal RulingFixture(string? deckName = DeckName)
        {
            _run = new Fixture(configureSpec: spec => spec with { DeckName = deckName });
            Folder = Directory.CreateDirectory(Path.Combine(_run.Root, "rulings")).FullName;
            ConfiguredFolder = Folder;
        }

        internal string Folder { get; }
        internal string? ConfiguredFolder { get; set; }
        internal IAgentRunRootProbe VolumeProbe { get; set; } = new Probe();
        internal Action? BeforeReplace { get; set; }
        internal Action? AfterStoreAnswer { get; set; }
        internal string? SessionRunId { get; set; }
        internal bool IsSupervised { get; init; }
        internal string SnapshotPath => Path.Combine(Folder, "cutlab-rulings.json");
        internal string RunId => _run.RunId;
        internal Guid InitialId => _run.InitialId;
        internal AgentRunStore Store => _run.Store;
        internal AgentRunState State => _run.State;
        internal string Root => _run.Root;
        internal TimeProvider Clock => _run.Clock;
        internal string StatePath => Path.Combine(AgentRunStore.ResolveRunDirectory(Root, Guid.Parse(RunId)),
            AgentRunStore.StateFileName);
        internal RulingsStore Rulings => new(Folder, _run.Clock);

        internal Task InitAsync() => _run.InitAsync();

        internal void WriteFile(string name, string input) => _run.WriteFile(name, input);

        internal async Task<CommandResult> InvokeAsync(string input, params string[] options)
        {
            using var stdin = new StringReader(input);
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            var root = new RootCommand { AgentCommands.Build(GetEnvironment, stdout, stderr, stdin, _run.Clock, VolumeProbe) };
            var code = await AgentToolCommandLine.InvokeAsync(root, ["agent", "ruling", RunId, .. options]);
            Assert.Equal("", stderr.ToString());
            using var document = JsonDocument.Parse(stdout.ToString());
            return new CommandResult(code, document.RootElement.Clone());
        }

        internal async Task<object> RunHandlerAsync(string input)
        {
            using var stdin = new StringReader(input);
            var handler = new AgentRulingSession(Store, GetEnvironment, VolumeProbe,
                folder => new RulingsStore(folder, _run.Clock, beforeReplace: BeforeReplace), AfterStoreAnswer);
            return await handler.RunAsync(RunId, stdin, _run.Root, inputName: null, CancellationToken.None);
        }

        internal static string SaveInput(string scope = "deck", Guid? cardId = null, string? reason = null,
            string[]? add = null, string[]? remove = null) =>
            JsonSerializer.Serialize(new
            {
                action = "save",
                cardId = cardId ?? Cut,
                scope,
                add = add ?? [CutLabRoleKeys.Ramp],
                remove = remove ?? [],
                reason = reason ?? Reason
            });

        internal void SeedRuling(string? deckName, string reason, string cardName = CardName, bool waiting = false,
            RulingSavedBy savedBy = RulingSavedBy.Owner) =>
            Rulings.Save(new RulingException
            {
                Name = cardName,
                Add = [CutLabRoleKeys.Ramp],
                Remove = [],
                Reason = reason
            }, saveToWaitingList: waiting, deckName, nameChecked: true, savedBy: savedBy);

        private string? GetEnvironment(string name) => name switch
        {
            "MTG_DATA_DIR" => _run.Root,
            "DECKFLOW_AGENT_INPUT_DIR" => _run.Root,
            "DECKFLOW_AGENT_RUN_ID" => SessionRunId ?? RunId,
            SupervisedFlag => IsSupervised ? "1" : null,
            "DECKFLOW_RULINGS_DIR" => ConfiguredFolder,
            _ => null
        };

        /// <summary>Deletes the run, input, and rulings files created by the fixture.</summary>
        public void Dispose() => _run.Dispose();
    }
}
