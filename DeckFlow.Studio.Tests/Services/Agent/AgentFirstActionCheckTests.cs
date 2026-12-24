using System.Text.Json;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Studio.Services.Agent;
using Microsoft.Extensions.DependencyInjection;
using static DeckFlow.Studio.Tests.Services.Agent.AgentRunServiceTests;

namespace DeckFlow.Studio.Tests.Services.Agent;

/// <summary>Checks detection against committed run files.</summary>
public sealed class AgentFirstActionCheckTests
{
    [Theory]
    [InlineData("none", false)]
    [InlineData("reservation", true)]
    [InlineData("decision", true)]
    [InlineData("finalization", true)]
    [InlineData("unreadable", null)]
    public void Read_CommittedStateWhileRunIsLocked_ReportsFirstAction(string scenario, bool? expected)
    {
        var root = Directory.CreateTempSubdirectory().FullName;
        try
        {
            using var services = new ServiceCollection().AddStoreBackedAgentWorkbench(root).BuildServiceProvider();
            var clock = new ManualAgentTimeProvider { Zone = TimeZoneInfo.Utc };
            var probe = services.GetRequiredService<IAgentRunRootProbe>();
            var store = new AgentRunStore(root, probe, clock, retryCount: 0);
            var state = CreateRun(store, clock, Guid.NewGuid());
            var path = StatePath(root, state.RunId);
            switch (scenario)
            {
                case "reservation":
                    Assert.Null(store.Reserve(state.RunId.ToString(), AgentOperation.Observe).Error);
                    break;
                case "decision":
                    WriteState(path, state with
                    {
                        Decisions = [new()
                        {
                            Operation = AgentOperation.Reject,
                            RevisionId = state.CurrentRevisionId,
                            CurrentRevisionId = state.CurrentRevisionId,
                            RecordedAt = clock.GetUtcNow()
                        }]
                    });
                    break;
                case "finalization":
                    WriteState(path, state with
                    {
                        Finalization = new()
                        {
                            SelectedRevisionId = state.CurrentRevisionId,
                            DeckHash = state.RunSpec.InitialDeckHash,
                            FinalizedAt = clock.GetUtcNow()
                        }
                    });
                    break;
                case "unreadable":
                    File.WriteAllText(path, "garbage");
                    break;
            }

            using var runLock = File.Open(Path.Combine(Path.GetDirectoryName(path)!, "run.lock"),
                FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            var check = new AgentFirstActionCheck(new AgentRunStoreReader(root, probe, clock, retryCount: 0));
            Assert.Equal(expected, check.Read(state.RunId));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    internal static AgentRunState CreateRun(AgentRunStore store, ManualAgentTimeProvider clock, Guid runId)
    {
        var startedAt = clock.GetUtcNow();
        var revision = new AgentDeckRevision
        {
            RevisionId = Guid.NewGuid(),
            DeckHash = Guid.NewGuid().ToString("D"),
            IntentRevisionId = Guid.NewGuid(),
            CreatedAt = startedAt
        };
        var spec = new AgentRunSpec
        {
            RunId = runId,
            Mode = AgentMode.Tune,
            InitialDeckHash = revision.DeckHash,
            Authorization = new()
            {
                AuthorizedBy = AgentAuthority.User,
                RunFamilyId = runId,
                Mode = AgentMode.Tune,
                InputHash = revision.DeckHash,
                KnowledgeSource = AgentProvider.ProductionCategories,
                Budget = new()
                {
                    Limits = new()
                    {
                        Observations = 2,
                        Proposals = 2,
                        AcceptedRevisions = 2,
                        Duration = TimeSpan.FromMinutes(5)
                    },
                    StartedAt = startedAt,
                    Deadline = startedAt.AddMinutes(5)
                }
            }
        };
        var result = store.Create(spec, revision);
        Assert.Null(result.Error);
        return Assert.IsType<AgentRunState>(result.Value);
    }

    private static void WriteState(string path, AgentRunState state)
    {
        var payload = JsonSerializer.SerializeToElement(state, AgentRunStore.JsonOptions);
        var hash = AgentHash.Sha256(AgentRunStore.Canonicalize(payload));
        File.WriteAllBytes(path, JsonSerializer.SerializeToUtf8Bytes(new { sha256 = hash, payload }));
    }
}
