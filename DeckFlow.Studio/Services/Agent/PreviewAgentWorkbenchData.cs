using DeckFlow.Core.Agent;
using DeckFlow.Studio.Models.Agent;
using AgentCardDetailState = DeckFlow.Core.Agent.Workbench.AgentCardDetailState;
using AgentObservationTool = DeckFlow.Core.Agent.Workbench.AgentObservationTool;

namespace DeckFlow.Studio.Services.Agent;

internal static class PreviewAgentWorkbenchData
{
    private static readonly DateTimeOffset SampleDate = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    internal static IReadOnlyList<AgentRunSummary> CreateRuns() =>
    [
        new("sample-tune", "Sample Tune run", ["Sample Commander A"], AgentMode.Tune,
            "Revision 02", "Sample active run", SampleDate.AddDays(1))
            { LastActivityLabel = $"Sample {SampleDate.AddDays(1):u}" },
        new("sample-analyze", "Sample Analyze run", ["Sample Commander B"], AgentMode.Analyze,
            "Revision 01", "Sample analysis run", SampleDate)
            { LastActivityLabel = $"Sample {SampleDate:u}" }
    ];

    internal static AgentWorkbenchSnapshot? Find(string runId) =>
        CreateRuns().SingleOrDefault(run => run.RunId == runId) is { } run ? CreateSnapshot(run) : null;

    internal static AgentRevisionExport? FindRevision(AgentWorkbenchSnapshot snapshot, string revisionId)
    {
        var replacement = (snapshot.Run.RunId, revisionId) switch
        {
            ("sample-tune", "revision-01") => "Sample Earlier Creature",
            ("sample-analyze", "sample-candidate") => "Sample Creature C",
            _ => null
        };
        return replacement is null ? null : new()
        {
            RevisionId = revisionId,
            CardDetailState = snapshot.CardDetailState,
            CategoryDataAvailable = snapshot.CategoryDataAvailable,
            Status = AgentDisplayStatus.Provisional,
            Deck = snapshot.Deck.Select(card => card.Name == "Sample Creature B"
                ? card with { Name = replacement } : card).ToArray(),
            EvidenceGaps = ["Sample bracket evidence is incomplete."]
        };
    }

    private static AgentWorkbenchSnapshot CreateSnapshot(AgentRunSummary run)
    {
        var limits = new AgentBudget { Observations = 10, Proposals = 5, AcceptedRevisions = 2, Duration = TimeSpan.FromMinutes(30) };
        var isTune = run.Mode == AgentMode.Tune;
        var currentRevisionId = isTune ? "revision-02" : "revision-01";

        return new AgentWorkbenchSnapshot(
            IsPreview: true,
            Run: new(run.RunId, run.DisplayName, run.Commanders, run.Mode, run.CurrentRevisionLabel,
                100, 100, run.State, "Sample local data", "Preview only", AgentPoolMode.OriginalOnly),
            Deck:
            [
                new(run.Commanders[0], 1, AgentZone.CommandZone, "Creature", "{3}{G}", true, true, false),
                new("Sample Creature A", 1, AgentZone.MainDeck, "Creature", "{1}{G}", false, false, isTune),
                new("Sample Creature B", 1, AgentZone.MainDeck, "Creature", "{2}{G}", false, false, false),
                new("Sample Land A", 97, AgentZone.MainDeck, "Land", "", false, false, false)
            ],
            Proposals:
            [
                new("sample-preview", "revision-01", "sample-candidate",
                    [new("Sample Creature C", 1, AgentZone.MainDeck)],
                    [new("Sample Creature B", 1, AgentZone.MainDeck)],
                    false, isTune, AgentDisplayStatus.Unknown, "Sample revision comparison.")
                {
                    BaseRevisionLabel = "Sample revision-01",
                    CandidateRevisionLabel = "Sample candidate revision",
                    Goals = [new("Early mana", AgentDisplayStatus.Unknown, "65", "71", AgentGoalUnit.PercentagePoints)],
                    Gates = [new("Bracket", AgentDisplayStatus.Unknown, null, null, AgentGoalUnit.None)],
                    MeasuredEvidence = ["Sample opening-hand measurements."],
                    QualitativeJudgment = ["Sample assessment of early setup."],
                    Unknowns = ["Sample bracket evidence is incomplete."],
                    TradeOffs = ["Sample comparison trades interaction for early setup."],
                    EvidenceSources = ["Sample mana analysis"]
                }
            ],
            Gates:
            [
                new("Deck size", AgentDisplayStatus.Pass, "100", "100", AgentGoalUnit.Count),
                new("Bracket", AgentDisplayStatus.Unknown, null, null, AgentGoalUnit.None)
            ],
            Goals: [new("Early mana", AgentDisplayStatus.Unknown, "65", "71", AgentGoalUnit.PercentagePoints)],
            Budget:
            [
                new("Observations", 2, limits.Observations, limits.Observations - 2, false),
                new("Proposals", 1, limits.Proposals, limits.Proposals - 1, false),
                new("Accepted revisions", isTune ? 1 : 0, limits.AcceptedRevisions, isTune ? 1 : 2, false)
            ],
            Revisions: isTune
                ? [new("revision-01", "Revision 01", null, SampleDate),
                   new("revision-02", "Revision 02", "revision-01", run.LastActivity)]
                : [new("revision-01", "Revision 01", null, SampleDate),
                   new("sample-candidate", "Sample alternative", "revision-01", SampleDate.AddMinutes(1))],
            Messages:
            [
                new("Workbench", "This is a sample run.", run.LastActivity, AgentConversationKind.Status),
                new("Owner", "How could this deck set up earlier?", run.LastActivity, AgentConversationKind.Message),
                new("Agent", "Sample assessment: preserve interaction while improving early mana.", run.LastActivity,
                    AgentConversationKind.StrategicRationale),
                new("Mana analysis", "Sample castability data is incomplete.", run.LastActivity, AgentConversationKind.ToolSummary)
            ])
        {
            CurrentRevisionId = currentRevisionId,
            CardDetailState = AgentCardDetailState.Available,
            Activity =
            [
                new()
                {
                    Operation = "Preview", State = "Completed", Time = run.LastActivity,
                    TimeLabel = $"Sample {run.LastActivity:g}", Outcome = "Sample preview recorded."
                }
            ],
            Comparisons =
            [
                new()
                {
                    First = "Revision 01",
                    Second = isTune ? "Revision 02" : "Sample alternative",
                    Relation = AgentAnalyzeRankingRelation.Incomparable,
                    Adds = [new(isTune ? "Sample Creature B" : "Sample Creature C", 1, AgentZone.MainDeck)],
                    Removes = [new(isTune ? "Sample Earlier Creature" : "Sample Creature B", 1, AgentZone.MainDeck)],
                    BracketEvidence = ["Sample bracket evidence is incomplete."]
                }
            ],
            DurationLimit = limits.Duration,
            DurationUsed = TimeSpan.FromMinutes(2),
            DurationRemaining = limits.Duration - TimeSpan.FromMinutes(2),
            Evidence =
            [
                new("Sample mana analysis", AgentProvider.Local, Guid.Parse("00000000-0000-0000-0000-000000000001"),
                    AgentEvidenceStatus.Partial, AgentEvidenceFreshness.Fresh, AgentEvidenceCompleteness.Partial,
                    false, run.LastActivity, true) {
                        ObservationTool = AgentObservationTool.Analysis,
                        ObservedRevisionLabel = run.CurrentRevisionLabel,
                        ObservedAtLabel = $"Sample {run.LastActivity:yyyy-MM-dd HH:mm} UTC"
                    }
            ]
        };
    }
}
