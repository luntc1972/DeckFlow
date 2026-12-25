using System.Text.Json;
using System.Text.Json.Nodes;
using Bunit;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Studio.Models.Agent;
using DeckFlow.Studio.Services.Agent;
using Microsoft.Extensions.DependencyInjection;
using static DeckFlow.Studio.Tests.Services.Agent.AgentRunServiceTests;

namespace DeckFlow.Studio.Tests.Services.Agent;

/// <summary>Exercises read status and command completion through the Workbench coordinator.</summary>
public sealed class AgentWorkbenchCoordinatorReadTests : BunitContext, IDisposable
{
    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(15);

    private readonly string _root = Directory.CreateTempSubdirectory("deckflow-studio-coordinator-").FullName;
    private readonly FakeAgentCliRunner _runner = new();

    /// <summary>Registers real scoped Workbench services with a scripted CLI.</summary>
    public AgentWorkbenchCoordinatorReadTests()
    {
        Services.AddSingleton(RunClock);
        Services.AddStoreBackedAgentWorkbench(_root);
        Services.AddSingleton<IAgentCliRunner>(_runner);
    }

    /// <summary>Joins stored details by card ID while preserving status rows, quantities, and zones.</summary>
    [Fact]
    public async Task LoadAsync_CurrentStatusDeckWithStoredDetails_JoinsByIdAndGroupsByFrontFace()
    {
        var store = new AgentRunStore(_root, Services.GetRequiredService<IAgentRunRootProbe>(), RunClock, retryCount: 0);
        var (seedId, _) = WriteRun(_root, Services, AgentMode.Tune);
        var seed = Assert.IsType<AgentRunState>(store.Open(seedId.ToString("D")).Value).RunSpec;
        var runId = Guid.NewGuid();
        var spec = seed with { RunId = runId, Authorization = seed.Authorization with { RunFamilyId = runId } };
        var ids = Enumerable.Range(0, 5).Select(_ => Guid.NewGuid()).ToArray();
        var revision = new AgentDeckRevision
        {
            RevisionId = Guid.NewGuid(),
            DeckHash = spec.InitialDeckHash,
            IntentRevisionId = Guid.NewGuid(),
            CreatedAt = RunStartedAt,
            Entries = ids.Select(id => new AgentCardQuantity { CardId = id, Quantity = 1, Zone = AgentZone.MainDeck })
                .Append(new() { CardId = ids[0], Quantity = 1, Zone = AgentZone.CommandZone }).ToArray()
        };
        var catalog = new AgentRunCardCatalog(AgentRunCardCatalog.BlobKind, new Dictionary<Guid, AgentRunCatalogCard>
        {
            [ids[0]] = new()
            {
                Name = "Same",
                TypeLine = "Legendary Creature — Elf Druid",
                ManaCost = "{G}",
                Roles = ["Ramp"],
                Categories = ["Elves"]
            },
            [ids[1]] = new() { Name = "Same", TypeLine = "Artifact // Creature", ManaCost = "" },
            [ids[2]] = new() { Name = "Unknown type", TypeLine = "Unrecognized" },
            [ids[3]] = new() { Name = "Blank type", TypeLine = " " },
            [ids[4]] = new() { Name = "Missing type" }
        })
        {
            CardDetails = new AgentRunCardDetails { CategoryDataAvailable = true }
        };
        var blob = JsonSerializer.SerializeToElement(catalog, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.Null(store.Create(spec, revision, [blob]).Error);
        var status = JsonNode.Parse(StatusReply(runId, revision.RevisionId))!;
        status["data"]!["decklist"] = JsonSerializer.SerializeToNode(
            revision.Entries.Select((entry, index) => new
            {
                cardId = entry.CardId,
                name = index is 0 or 1 or 5 ? "Same" : catalog.Cards[entry.CardId].Name,
                quantity = index + 1,
                zone = entry.Zone.ToString()
            }));
        _runner.Enqueue(CliResult(AgentCliCompletion.Exited, 0, status.ToJsonString()));

        var snapshot = await Coordinator.LoadAsync(runId.ToString("D"));

        Assert.NotNull(snapshot);
        Assert.True(snapshot.HasCurrentDeck);
        Assert.Equal(AgentCardDetailState.Available, snapshot.CardDetailState);
        Assert.True(snapshot.CategoryDataAvailable);
        Assert.Equal(6, snapshot.Deck.Count);
        Assert.Equal(Enumerable.Range(1, 6), snapshot.Deck.Select(row => row.Quantity));
        var elfRows = snapshot.Deck.Where(row => row.CardId == ids[0]).ToArray();
        Assert.Equal(new[] { AgentZone.MainDeck, AgentZone.CommandZone }, elfRows.Select(row => row.Zone));
        Assert.All(elfRows, row =>
        {
            Assert.Equal("Same", row.Name);
            Assert.Equal("Creature", row.TypeGroup);
            Assert.Equal("Legendary Creature — Elf Druid", row.TypeLine);
            Assert.Equal("{G}", row.ManaCost);
            Assert.False(row.ManaCostUnknown);
            Assert.Equal(new[] { "Ramp" }, row.Roles);
            Assert.Equal(new[] { "Elves" }, row.Categories);
        });
        var transform = Assert.Single(snapshot.Deck, row => row.CardId == ids[1]);
        Assert.Equal("Same", transform.Name);
        Assert.Equal("Artifact", transform.TypeGroup);
        Assert.Equal("Artifact // Creature", transform.TypeLine);
        Assert.Equal("", transform.ManaCost);
        Assert.False(transform.ManaCostUnknown);
        var unknown = Assert.Single(snapshot.Deck, row => row.CardId == ids[2]);
        Assert.Equal("Other", unknown.TypeGroup);
        Assert.True(unknown.ManaCostUnknown);
        Assert.Equal("", Assert.Single(snapshot.Deck, row => row.CardId == ids[3]).TypeGroup);
        Assert.Equal("", Assert.Single(snapshot.Deck, row => row.CardId == ids[4]).TypeGroup);
    }

    /// <summary>Maps current and historical decks using their stored card details and preserves export text.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LoadRevisionExportAsync_RevisionsBeforeAndAfterCut_PreserveStoredDetailsAndText(bool hasMarker)
    {
        var store = new AgentRunStore(_root, Services.GetRequiredService<IAgentRunRootProbe>(), RunClock, retryCount: 0);
        var (seedId, _) = WriteRun(_root, Services, AgentMode.Tune);
        var seed = Assert.IsType<AgentRunState>(store.Open(seedId.ToString("D")).Value).RunSpec;
        var runId = Guid.NewGuid();
        var runKey = runId.ToString("D");
        var budget = seed.Authorization.Budget;
        var spec = seed with
        {
            RunId = runId,
            Authorization = seed.Authorization with
            {
                RunFamilyId = runId,
                Budget = budget with { Limits = budget.Limits with { AcceptedRevisions = 2 } }
            }
        };
        var cut = new AgentCardQuantity { CardId = Guid.NewGuid(), Quantity = 1, Zone = AgentZone.MainDeck };
        var kept = new AgentCardQuantity { CardId = Guid.NewGuid(), Quantity = 1, Zone = AgentZone.MainDeck };
        var added = new AgentCardQuantity { CardId = Guid.NewGuid(), Quantity = 1, Zone = AgentZone.MainDeck };
        var leader = added with { Zone = AgentZone.CommandZone };
        var initial = new AgentDeckRevision
        {
            RevisionId = Guid.NewGuid(),
            DeckHash = spec.InitialDeckHash,
            IntentRevisionId = Guid.NewGuid(),
            CreatedAt = RunStartedAt,
            Entries = [cut, kept]
        };
        var older = initial with
        {
            RevisionId = Guid.NewGuid(),
            BaseRevisionId = initial.RevisionId,
            DeckHash = Guid.NewGuid().ToString("D"),
            Entries = [cut, kept, added, leader]
        };
        var current = older with
        {
            RevisionId = Guid.NewGuid(),
            BaseRevisionId = older.RevisionId,
            DeckHash = Guid.NewGuid().ToString("D"),
            Entries = [kept, added, leader]
        };
        var initialCatalog = new AgentRunCardCatalog(AgentRunCardCatalog.BlobKind, new Dictionary<Guid, AgentRunCatalogCard>
        {
            [cut.CardId] = new() { Name = "Cut", TypeLine = "Artifact", ManaCost = "{2}" },
            [kept.CardId] = new() { Name = "Kept", TypeLine = "Land", ManaCost = "" }
        })
        {
            CardDetails = hasMarker ? new AgentRunCardDetails { CategoryDataAvailable = true } : null
        };
        var extension = new AgentRunCardCatalog(AgentRunCardCatalog.BlobKind, new Dictionary<Guid, AgentRunCatalogCard>
        {
            [added.CardId] = new()
            {
                Name = "Added",
                TypeLine = "Legendary Creature",
                ManaCost = "{G}",
                Roles = ["Ramp", "Draw"],
                Categories = ["Elves"]
            }
        });
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        Assert.Null(store.Create(spec, initial, [JsonSerializer.SerializeToElement(initialCatalog, json)]).Error);
        Assert.Null(store.AppendCatalogExtension(runKey, initial.RevisionId, JsonSerializer.SerializeToElement(extension, json)).Error);
        Assert.Null(store.Apply(runKey, initial.RevisionId, older).Error);
        Assert.Null(store.Apply(runKey, older.RevisionId, current).Error);
        var status = JsonNode.Parse(StatusReply(runId, current.RevisionId))!;
        status["data"]!["decklist"] = JsonSerializer.SerializeToNode(current.Entries.Select(entry => new
        {
            cardId = entry.CardId,
            name = entry.CardId == added.CardId ? "Added" : "Kept",
            quantity = entry.Quantity,
            zone = entry.Zone.ToString()
        }));
        _runner.Enqueue(CliResult(AgentCliCompletion.Exited, 0, status.ToJsonString()));

        var snapshot = await Coordinator.LoadAsync(runKey);
        Assert.NotNull(snapshot);
        var currentExport = await Coordinator.LoadRevisionExportAsync(snapshot, current.RevisionId.ToString("D"), CancellationToken.None);
        var olderExport = await Coordinator.LoadRevisionExportAsync(snapshot, older.RevisionId.ToString("D"), CancellationToken.None);
        Assert.NotNull(currentExport);
        Assert.NotNull(olderExport);

        var expectedState = hasMarker ? AgentCardDetailState.Available : AgentCardDetailState.NotStored;
        Assert.Equal(expectedState, snapshot.CardDetailState);
        Assert.Equal(hasMarker, snapshot.CategoryDataAvailable);
        Assert.Same(snapshot.Deck, currentExport.Deck);
        foreach (var export in new[] { currentExport, olderExport })
        {
            Assert.Equal(expectedState, export.CardDetailState);
            Assert.Equal(hasMarker, export.CategoryDataAvailable);
            var addedRows = export.Deck.Where(row => row.CardId == added.CardId).ToArray();
            Assert.Equal(2, addedRows.Length);
            Assert.Contains(addedRows, row => row.Zone == AgentZone.CommandZone);
            Assert.Contains(addedRows, row => row.Zone == AgentZone.MainDeck);
            Assert.All(addedRows, row =>
            {
                Assert.Equal("Legendary Creature", row.TypeLine);
                Assert.Equal("Creature", row.TypeGroup);
                Assert.Equal("{G}", row.ManaCost);
                Assert.Equal(new[] { "Ramp", "Draw" }, row.Roles);
                Assert.Equal(new[] { "Elves" }, row.Categories);
            });
            var keptRow = Assert.Single(export.Deck, row => row.CardId == kept.CardId);
            Assert.Equal(hasMarker ? "Land" : null, keptRow.TypeLine);
            Assert.Equal(!hasMarker, keptRow.ManaCostUnknown);
        }

        Assert.DoesNotContain(currentExport.Deck, row => row.CardId == cut.CardId);
        var cutRow = Assert.Single(olderExport.Deck, row => row.CardId == cut.CardId);
        Assert.Equal(hasMarker ? "Artifact" : null, cutRow.TypeLine);
        Assert.Equal(hasMarker ? "{2}" : "", cutRow.ManaCost);

        Assert.Equal("Commander:\n1 Added\n\n1 Added\n1 Kept".Replace("\n", Environment.NewLine), currentExport.GetMoxfieldText());
        Assert.Equal("Commander:\n1 Added\n\n1 Added\n1 Cut\n1 Kept".Replace("\n", Environment.NewLine), olderExport.GetMoxfieldText());
    }

    /// <summary>Preserves the sample deck rows and type groups when exporting a preview revision.</summary>
    [Fact]
    public async Task LoadRevisionExportAsync_PreviewRevision_PreservesSampleGroupsAndReportsAvailable()
    {
        var snapshot = PreviewAgentWorkbenchData.Find("sample-tune");
        Assert.NotNull(snapshot);
        var export = await Coordinator.LoadRevisionExportAsync(snapshot, "revision-01", CancellationToken.None);
        Assert.NotNull(export);

        Assert.Equal(AgentCardDetailState.Available, snapshot.CardDetailState);
        Assert.Equal(AgentCardDetailState.Available, export.CardDetailState);
        Assert.Equal(snapshot.CategoryDataAvailable, export.CategoryDataAvailable);
        Assert.Collection(snapshot.Deck,
            row => Assert.Equal(("Sample Commander A", "Creature"), (row.Name, row.TypeGroup)),
            row => Assert.Equal(("Sample Creature A", "Creature"), (row.Name, row.TypeGroup)),
            row => Assert.Equal(("Sample Creature B", "Creature"), (row.Name, row.TypeGroup)),
            row => Assert.Equal(("Sample Land A", "Land"), (row.Name, row.TypeGroup)));
        Assert.Collection(export.Deck,
            row => Assert.Equal(snapshot.Deck[0], row),
            row => Assert.Equal(snapshot.Deck[1], row),
            row => Assert.Equal(snapshot.Deck[2] with { Name = "Sample Earlier Creature" }, row),
            row => Assert.Equal(snapshot.Deck[3], row));
    }

    [Fact]
    public async Task LoadAsync_StoredRun_SetsCommanderDeckTarget()
    {
        var (runId, revisionId) = WriteRun(_root, Services, AgentMode.Tune);
        _runner.Enqueue(CliResult(AgentCliCompletion.Exited, 0, StatusReply(runId, revisionId)));

        var snapshot = await Coordinator.LoadAsync(runId.ToString("D"));

        Assert.NotNull(snapshot);
        Assert.Equal(DeckFlow.Core.Knowledge.DeckLegality.CommanderDeckSize, snapshot.Run.TargetCardCount);
    }

    [Fact]
    public async Task LoadAsync_StoredLockedCardsAndRequiredPackage_SetsDeckRowMarkers()
    {
        var (runId, initial) = WriteRunWithDeckMarkers(advanceRevision: false);

        var snapshot = await Coordinator.LoadAsync(runId.ToString("D"));

        Assert.NotNull(snapshot);
        AssertDeckMarkers(snapshot.Deck, initial);
    }

    [Fact]
    public async Task LoadRevisionExportAsync_OlderRevisionWithStoredConstraints_SetsDeckRowMarkers()
    {
        var (runId, initial) = WriteRunWithDeckMarkers(advanceRevision: true);
        var snapshot = await Coordinator.LoadAsync(runId.ToString("D"));
        Assert.NotNull(snapshot);
        Assert.NotEqual(initial.RevisionId.ToString("D"), snapshot.CurrentRevisionId);

        var export = await Coordinator.LoadRevisionExportAsync(snapshot, initial.RevisionId.ToString("D"), CancellationToken.None);

        Assert.NotNull(export);
        AssertDeckMarkers(export.Deck, initial);
    }

    [Fact]
    public async Task LoadAsync_UnreadableStoredSpec_LeavesDeckRowMarkersNull()
    {
        var (runId, initial) = WriteRunWithDeckMarkers(advanceRevision: false);
        Assert.NotNull(await Coordinator.LoadAsync(runId.ToString("D")));
        File.WriteAllText(StatePath(_root, runId), "garbage");
        QueueDeckStatus(runId, initial);

        var snapshot = await Coordinator.LoadAsync(runId.ToString("D"));

        Assert.NotNull(snapshot);
        Assert.Equal(3, snapshot.Deck.Count);
        Assert.All(snapshot.Deck, row =>
        {
            Assert.Null(row.IsProtected);
            Assert.Null(row.IsRequired);
        });
    }

    private (Guid RunId, AgentDeckRevision Initial) WriteRunWithDeckMarkers(bool advanceRevision)
    {
        var store = new AgentRunStore(_root, Services.GetRequiredService<IAgentRunRootProbe>(), RunClock, retryCount: 0);
        var (seedId, _) = WriteRun(_root, Services, AgentMode.Tune);
        var seed = Assert.IsType<AgentRunState>(store.Open(seedId.ToString("D")).Value).RunSpec;
        var runId = Guid.NewGuid();
        var locked = new AgentCardQuantity { CardId = Guid.NewGuid(), Quantity = 1, Zone = AgentZone.MainDeck };
        var required = locked with { CardId = Guid.NewGuid() };
        var unmarked = locked with { CardId = Guid.NewGuid() };
        var spec = seed with
        {
            RunId = runId,
            Authorization = seed.Authorization with { RunFamilyId = runId },
            Constraints = seed.Constraints with
            {
                LockedCards = [locked],
                RequiredPackages = [new() { Id = "package", Cards = [required] }]
            }
        };
        var initial = new AgentDeckRevision
        {
            RevisionId = Guid.NewGuid(),
            DeckHash = spec.InitialDeckHash,
            IntentRevisionId = Guid.NewGuid(),
            CreatedAt = RunStartedAt,
            Entries = [locked, required, unmarked]
        };
        Assert.Null(store.Create(spec, initial).Error);

        var current = initial;
        if (advanceRevision)
        {
            current = initial with
            {
                RevisionId = Guid.NewGuid(),
                BaseRevisionId = initial.RevisionId,
                DeckHash = Guid.NewGuid().ToString("D"),
                Entries = [locked, required]
            };
            Assert.Null(store.Apply(runId.ToString("D"), initial.RevisionId, current).Error);
        }

        QueueDeckStatus(runId, current);
        return (runId, initial);
    }

    private void QueueDeckStatus(Guid runId, AgentDeckRevision revision)
    {
        var status = JsonNode.Parse(StatusReply(runId, revision.RevisionId))!;
        status["data"]!["decklist"] = JsonSerializer.SerializeToNode(revision.Entries.Select(entry => new
        {
            cardId = entry.CardId,
            name = entry.CardId.ToString("D"),
            quantity = entry.Quantity,
            zone = entry.Zone.ToString()
        }));
        _runner.Enqueue(CliResult(AgentCliCompletion.Exited, 0, status.ToJsonString()));
    }

    private static void AssertDeckMarkers(IReadOnlyList<AgentDeckCardRow> rows, AgentDeckRevision revision)
    {
        Assert.Equal(3, rows.Count);
        foreach (var entry in revision.Entries)
        {
            var row = Assert.Single(rows, row => row.CardId == entry.CardId);
            Assert.Equal(entry.CardId == revision.Entries[0].CardId, row.IsProtected);
            Assert.Equal(entry.CardId == revision.Entries[1].CardId, row.IsRequired);
        }
    }

    /// <summary>Keeps the current status deck visible when its revision cannot be read.</summary>
    [Fact]
    public async Task LoadAsync_CurrentRevisionMissing_KeepsStatusDeckWithoutDetails()
    {
        var (runId, _) = WriteRun(_root, Services, AgentMode.Tune);
        _runner.Enqueue(CliResult(AgentCliCompletion.Exited, 0, StatusReply(runId, Guid.NewGuid())));

        var snapshot = await Coordinator.LoadAsync(runId.ToString("D"));

        Assert.NotNull(snapshot);
        Assert.True(snapshot.HasCurrentDeck);
        Assert.Equal(AgentCardDetailState.Unreadable, snapshot.CardDetailState);
        Assert.False(snapshot.CategoryDataAvailable);
        var row = Assert.Single(snapshot.Deck);
        Assert.Equal("Island", row.Name);
        Assert.Equal(3, row.Quantity);
        Assert.Equal(AgentZone.MainDeck, row.Zone);
        Assert.Equal("", row.TypeGroup);
        Assert.Null(row.TypeLine);
        Assert.Equal("", row.ManaCost);
        Assert.True(row.ManaCostUnknown);
        Assert.Null(row.Roles);
        Assert.Null(row.Categories);
    }

    /// <summary>Retains the existing snapshot and first read time when a later status call fails.</summary>
    [Fact]
    public async Task LoadAsync_StatusFailsAfterSuccessfulOpen_KeepsLastSnapshotMarkedStale()
    {
        var (runId, revisionId) = WriteRun(_root, Services, AgentMode.Tune);
        var key = runId.ToString();
        _runner.Enqueue(CliResult(AgentCliCompletion.Exited, 0, StatusReply(runId, revisionId)));
        var snapshot = await Coordinator.LoadAsync(key);
        Assert.NotNull(snapshot);
        Assert.Null(Coordinator.GetStaleSince(key));

        _runner.Enqueue(CliResult(AgentCliCompletion.TimedOut));
        var stale = await Coordinator.LoadAsync(key);

        Assert.Same(snapshot, stale);
        Assert.Same(snapshot, Coordinator.GetSnapshot(key));
        Assert.Equal(RunStartedAt, Coordinator.GetStaleSince(key));
        var failure = Assert.IsType<AgentCliFailure>(Coordinator.LastLoadFailure);
        Assert.Same(failure, Coordinator.GetLoadFailure(key));
        Assert.Same(failure, Services.GetRequiredService<AgentCliFailureJournal>().Find(failure.CorrelationId));
    }

    /// <summary>Keeps the failed status read visible after a readable listing and clears it on recovery.</summary>
    [Fact]
    public async Task LoadAsync_StatusFailsThenListRuns_KeepsSnapshotMarkedStale()
    {
        var (runId, revisionId) = WriteRun(_root, Services, AgentMode.Tune);
        var key = runId.ToString();
        _runner.Enqueue(CliResult(AgentCliCompletion.Exited, 0, StatusReply(runId, revisionId)));
        var snapshot = await Coordinator.LoadAsync(key);
        Assert.NotNull(snapshot);

        _runner.Enqueue(CliResult(AgentCliCompletion.TimedOut));
        Assert.Same(snapshot, await Coordinator.LoadAsync(key));
        var listed = Assert.Single(await Coordinator.ListRunsAsync());

        Assert.Equal(key, listed.RunId);
        Assert.Equal(RunStartedAt, Coordinator.GetStaleSince(key));
        Assert.Null(listed.StaleSince);
        Assert.Same(snapshot, Coordinator.GetSnapshot(key));

        _runner.Enqueue(CliResult(AgentCliCompletion.Exited, 0, StatusReply(runId, revisionId)));
        Assert.NotNull(await Coordinator.LoadAsync(key));
        Assert.Null(Coordinator.GetStaleSince(key));
    }

    /// <summary>Ignores the library mark and marks from revisions that are no longer current.</summary>
    [Fact]
    public async Task GetStaleSince_CurrentRevisionChanges_IgnoresSummaryAndPreviousRevision()
    {
        var (runId, revisionId) = WriteRun(_root, Services, AgentMode.Tune);
        var key = runId.ToString();
        var readStatus = Services.GetRequiredService<AgentWorkbenchReadStatus>();
        readStatus.MarkStale(runId, "summary", RunStartedAt);
        _runner.Enqueue(CliResult(AgentCliCompletion.Exited, 0, StatusReply(runId, revisionId)));
        Assert.NotNull(await Coordinator.LoadAsync(key));
        Assert.Null(Coordinator.GetStaleSince(key));

        readStatus.MarkStale(runId, $"revision:{revisionId:D}", RunStartedAt);
        Assert.Equal(RunStartedAt, Coordinator.GetStaleSince(key));

        var nextRevision = Guid.NewGuid();
        _runner.Enqueue(CliResult(AgentCliCompletion.Exited, 0, StatusReply(runId, nextRevision)));
        Assert.Equal(nextRevision.ToString(), (await Coordinator.LoadAsync(key))!.CurrentRevisionId);
        Assert.Null(Coordinator.GetStaleSince(key));
    }

    /// <summary>Keeps the failed load diagnostic while the library is displayed.</summary>
    [Fact]
    public async Task ListRunsAsync_AfterFailedLoad_KeepsLastLoadFailure()
    {
        var (runId, revisionId) = WriteRun(_root, Services, AgentMode.Tune);
        var key = runId.ToString();
        _runner.Enqueue(CliResult(AgentCliCompletion.TimedOut));

        Assert.Null(await Coordinator.LoadAsync(key));
        Assert.Null(Coordinator.GetSnapshot(key));
        var failure = Assert.IsType<AgentCliFailure>(Coordinator.LastLoadFailure);

        Assert.Single(await Coordinator.ListRunsAsync());
        Assert.Same(failure, Coordinator.LastLoadFailure);
        Assert.Same(failure, Coordinator.GetLoadFailure(key));

        var pending = new TaskCompletionSource<AgentCliRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _runner.Enqueue(pending.Task);
        var retry = Coordinator.LoadAsync(key);
        Assert.Null(Coordinator.LastLoadFailure);
        Assert.Null(Coordinator.GetLoadFailure(key));
        pending.SetResult(CliResult(AgentCliCompletion.Exited, 0, StatusReply(runId, revisionId)));
        Assert.NotNull(await retry);
    }

    /// <summary>Retains each run's diagnostic when the earlier load completes last.</summary>
    [Fact]
    public async Task LoadAsync_EarlierRunFailsAfterLaterRun_KeepsLaterLoadFailure()
    {
        var earlier = Guid.NewGuid();
        var later = Guid.NewGuid();
        var pending = new TaskCompletionSource<AgentCliRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _runner.Enqueue(pending.Task);
        _runner.Enqueue(CliResult(AgentCliCompletion.TimedOut));

        var earlierLoad = Coordinator.LoadAsync(earlier.ToString());
        Assert.Null(await Coordinator.LoadAsync(later.ToString()));
        var laterFailure = Assert.IsType<AgentCliFailure>(Coordinator.LastLoadFailure);
        Assert.Same(laterFailure, Coordinator.GetLoadFailure(later.ToString()));

        pending.SetResult(CliResult(AgentCliCompletion.Exited, 4, StatusReply(earlier, Guid.NewGuid(), ok: false,
            error: """{"code":"StateMissing","message":"Missing run"}""")));
        Assert.Null(await earlierLoad);

        Assert.Same(laterFailure, Coordinator.LastLoadFailure);
        Assert.Same(laterFailure, Coordinator.GetLoadFailure(later.ToString()));
        var earlierFailure = Assert.IsType<AgentCliFailure>(Coordinator.GetLoadFailure(earlier.ToString()));
        Assert.Equal("StateMissing", earlierFailure.CliErrorCode);
        Assert.NotEqual(laterFailure.CorrelationId, earlierFailure.CorrelationId);
    }

    /// <summary>Builds a diagnostic from the result when the service has no journal entry.</summary>
    [Fact]
    public async Task LoadAsync_FailedStatusWithoutJournalEntry_ReturnsFallbackDiagnostic()
    {
        var fake = new FakeAgentServices(AgentMode.Tune) { StatusMissing = true };
        Services.AddSingleton<IAgentRunService>(fake);

        Assert.Null(await Coordinator.LoadAsync(fake.RunId.ToString()));

        var failure = Assert.IsType<AgentCliFailure>(Coordinator.LastLoadFailure);
        Assert.Equal("Status missing", failure.Sentence);
        Assert.Equal("none", failure.CliErrorCode);
        Assert.Equal(Guid.Empty, failure.CorrelationId);
        Assert.Empty(failure.Details);
        Assert.Same(failure, Coordinator.GetLoadFailure(fake.RunId.ToString()));
    }

    /// <summary>Starts the second status read only after the first has finished.</summary>
    [Fact]
    public async Task LoadAsync_SameRunReadInProgress_StartsSecondReadAfterFirstEnds()
    {
        var (runId, revisionId) = WriteRun(_root, Services, AgentMode.Tune);
        var reply = CliResult(AgentCliCompletion.Exited, 0, StatusReply(runId, revisionId));
        var pending = new TaskCompletionSource<AgentCliRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _runner.Enqueue(pending.Task);
        _runner.Enqueue(reply);

        var first = Coordinator.LoadAsync(runId.ToString());
        var second = Coordinator.LoadAsync(runId.ToString("B"));
        Assert.Single(_runner.Invocations);
        Assert.False(second.IsCompleted);

        pending.SetResult(reply);
        Assert.All(await Task.WhenAll(first, second).WaitAsync(TestTimeout), snapshot => Assert.NotNull(snapshot));
        Assert.Equal(2, _runner.Invocations.Count);
    }

    /// <summary>Completes a read for a different run while the first status read is held.</summary>
    [Fact]
    public async Task LoadAsync_DifferentRunReadInProgress_DoesNotWait()
    {
        var pending = new TaskCompletionSource<AgentCliRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var (runId, revisionId) = WriteRun(_root, Services, AgentMode.Tune);
        _runner.Enqueue(pending.Task);
        _runner.Enqueue(CliResult(AgentCliCompletion.Exited, 0, StatusReply(runId, revisionId)));

        var first = Coordinator.LoadAsync(Guid.NewGuid().ToString());
        Assert.NotNull(await Coordinator.LoadAsync(runId.ToString()).WaitAsync(TestTimeout));
        Assert.False(first.IsCompleted);
        Assert.Equal(2, _runner.Invocations.Count);

        pending.SetResult(CliResult(AgentCliCompletion.TimedOut));
        Assert.Null(await first.WaitAsync(TestTimeout));
    }

    /// <summary>Cancels a queued load without starting its status read or releasing the gate.</summary>
    [Fact]
    public async Task LoadAsync_CancelledWhileWaiting_ThrowsAndNextReadRuns()
    {
        var key = Guid.NewGuid().ToString();
        var pending = new TaskCompletionSource<AgentCliRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _runner.Enqueue(pending.Task);
        _runner.Enqueue(CliResult(AgentCliCompletion.TimedOut));
        using var cancellation = new CancellationTokenSource();

        var first = Coordinator.LoadAsync(key);
        var second = Coordinator.LoadAsync(key, cancellation.Token);
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second.WaitAsync(TestTimeout));
        Assert.Single(_runner.Invocations);
        Assert.False(first.IsCompleted);

        pending.SetResult(CliResult(AgentCliCompletion.TimedOut));
        Assert.Null(await first.WaitAsync(TestTimeout));
        Assert.Null(await Coordinator.LoadAsync(key).WaitAsync(TestTimeout));
        Assert.Equal(2, _runner.Invocations.Count);
    }

    /// <summary>Allows the next load to start when the first status read cancels or faults.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LoadAsync_FirstReadCancelledOrThrows_ReleasesNextRead(bool cancel)
    {
        var (runId, revisionId) = WriteRun(_root, Services, AgentMode.Tune);
        var key = runId.ToString();
        var pending = new TaskCompletionSource<AgentCliRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _runner.Enqueue(pending.Task);
        _runner.Enqueue(CliResult(AgentCliCompletion.Exited, 0, StatusReply(runId, revisionId)));

        var first = Coordinator.LoadAsync(key);
        var second = Coordinator.LoadAsync(key);
        Assert.Single(_runner.Invocations);

        if (cancel)
        {
            pending.SetCanceled();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first.WaitAsync(TestTimeout));
        }
        else
        {
            pending.SetException(new InvalidOperationException("Status read failed."));
            await Assert.ThrowsAsync<InvalidOperationException>(() => first.WaitAsync(TestTimeout));
        }

        Assert.NotNull(await second.WaitAsync(TestTimeout));
        Assert.Equal(2, _runner.Invocations.Count);
    }

    /// <summary>Keeps the global failure for the latest request while a preceding request resumes.</summary>
    [Fact]
    public async Task LoadAsync_WaitingReadOfRunA_KeepsLaterRunBFailure()
    {
        var runA = Guid.NewGuid().ToString();
        var runB = Guid.NewGuid().ToString();
        var pending = new TaskCompletionSource<AgentCliRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _runner.Enqueue(pending.Task);
        _runner.Enqueue(CliResult(AgentCliCompletion.TimedOut));
        _runner.Enqueue(CliResult(AgentCliCompletion.TimedOut));

        var first = Coordinator.LoadAsync(runA);
        var second = Coordinator.LoadAsync(runA);
        Assert.Single(_runner.Invocations);
        Assert.Null(await Coordinator.LoadAsync(runB).WaitAsync(TestTimeout));
        var failure = Assert.IsType<AgentCliFailure>(Coordinator.GetLoadFailure(runB));

        pending.SetResult(CliResult(AgentCliCompletion.TimedOut));
        await Task.WhenAll(first, second).WaitAsync(TestTimeout);
        Assert.Equal(3, _runner.Invocations.Count);
        Assert.NotNull(Coordinator.GetLoadFailure(runA));
        Assert.Same(failure, Coordinator.LastLoadFailure);
    }

    /// <summary>Keeps the timeout from the queued read after the preceding read fails.</summary>
    [Fact]
    public async Task LoadAsync_EarlierLoadForSameRunFailsFirst_KeepsNewerFailure()
    {
        var runId = Guid.NewGuid();
        var key = runId.ToString();
        var firstStatus = new TaskCompletionSource<AgentCliRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondStatus = new TaskCompletionSource<AgentCliRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _runner.Enqueue(firstStatus.Task);
        _runner.Enqueue(secondStatus.Task);

        var earlier = Coordinator.LoadAsync(key);
        var later = Coordinator.LoadAsync(key);
        Assert.Single(_runner.Invocations);

        firstStatus.SetResult(CliResult(AgentCliCompletion.Exited, 4, StatusReply(runId, Guid.NewGuid(), ok: false,
            error: """{"code":"StateMissing","message":"Missing run"}""")));
        Assert.Null(await earlier.WaitAsync(TestTimeout));

        secondStatus.SetResult(CliResult(AgentCliCompletion.TimedOut));
        Assert.Null(await later.WaitAsync(TestTimeout));
        var failure = Assert.IsType<AgentCliFailure>(Coordinator.GetLoadFailure(key));
        Assert.Equal("The agent request timed out.", failure.Sentence);
        Assert.Same(failure, Coordinator.LastLoadFailure);
    }

    /// <summary>Clears a preceding timeout when the queued read returns fresh data for the same run.</summary>
    [Fact]
    public async Task LoadAsync_QueuedReadSucceedsAfterTimeout_ClearsRunFailure()
    {
        var (runId, revisionId) = WriteRun(_root, Services, AgentMode.Tune);
        var key = runId.ToString();
        var firstStatus = new TaskCompletionSource<AgentCliRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondStatus = new TaskCompletionSource<AgentCliRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _runner.Enqueue(firstStatus.Task);
        _runner.Enqueue(secondStatus.Task);

        var first = Coordinator.LoadAsync(key);
        var second = Coordinator.LoadAsync(key);
        Assert.Single(_runner.Invocations);
        Assert.False(second.IsCompleted);

        firstStatus.SetResult(CliResult(AgentCliCompletion.TimedOut));
        Assert.Null(await first.WaitAsync(TestTimeout));

        secondStatus.SetResult(CliResult(AgentCliCompletion.Exited, 0, StatusReply(runId, revisionId)));
        var snapshot = await second.WaitAsync(TestTimeout);

        Assert.NotNull(snapshot);
        Assert.Equal("Island", Assert.Single(snapshot.Deck).Name);
        Assert.Same(snapshot, Coordinator.GetSnapshot(key));
        Assert.Null(Coordinator.GetLoadFailure(key));
    }

    /// <summary>Returns the updated deck and retains it with the stale marks after a queued timeout.</summary>
    [Fact]
    public async Task LoadAsync_WaitingReadTimesOut_KeepsUpdatedDeckAndFailure()
    {
        var (runId, revisionId) = WriteRun(_root, Services, AgentMode.Tune);
        var key = runId.ToString();
        var reply = StatusReply(runId, revisionId);
        var pending = new TaskCompletionSource<AgentCliRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _runner.Enqueue(CliResult(AgentCliCompletion.Exited, 0, reply));
        _runner.Enqueue(pending.Task);
        _runner.Enqueue(CliResult(AgentCliCompletion.TimedOut));
        Assert.NotNull(await Coordinator.LoadAsync(key));

        var older = Coordinator.LoadAsync(key);
        var newer = Coordinator.LoadAsync(key);
        Assert.Equal(2, _runner.Invocations.Count);
        pending.SetResult(CliResult(AgentCliCompletion.Exited, 0,
            reply.Replace("Island", "Updated Island", StringComparison.Ordinal)));
        var updated = await older.WaitAsync(TestTimeout);

        Assert.NotNull(updated);
        Assert.Equal("Updated Island", Assert.Single(updated.Deck).Name);
        Assert.Same(updated, await newer.WaitAsync(TestTimeout));
        Assert.Same(updated, Coordinator.GetSnapshot(key));
        Assert.NotNull(Coordinator.GetStaleSince(key));
        var failure = Assert.IsType<AgentCliFailure>(Coordinator.GetLoadFailure(key));
        Assert.Equal("The agent request timed out.", failure.Sentence);
        Assert.Same(failure, Coordinator.LastLoadFailure);
    }

    /// <summary>Keeps the cached revisions and their stale mark after a queued read finds unreadable history.</summary>
    [Fact]
    public async Task LoadAsync_WaitingReadFindsUnreadableHistory_KeepsCachedRevisionsMarkedStale()
    {
        var (runId, revisionId) = WriteRun(_root, Services, AgentMode.Tune);
        var key = runId.ToString();
        var reply = CliResult(AgentCliCompletion.Exited, 0, StatusReply(runId, revisionId));
        var olderStatus = new TaskCompletionSource<AgentCliRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var newerStatus = new TaskCompletionSource<AgentCliRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _runner.Enqueue(olderStatus.Task);
        _runner.Enqueue(newerStatus.Task);

        var older = Coordinator.LoadAsync(key);
        var newer = Coordinator.LoadAsync(key);
        Assert.Single(_runner.Invocations);
        olderStatus.SetResult(reply);
        var previous = await older.WaitAsync(TestTimeout);
        Assert.NotNull(previous);
        Assert.NotEmpty(previous.Revisions);

        File.WriteAllText(StatePath(_root, runId), "garbage");
        newerStatus.SetResult(reply);
        var cached = await newer.WaitAsync(TestTimeout);
        Assert.NotNull(cached);
        Assert.Equal(2, _runner.Invocations.Count);
        Assert.Same(cached, Coordinator.GetSnapshot(key));
        Assert.Equal(previous.Revisions.ToArray(), cached.Revisions.ToArray());
        Assert.NotNull(Coordinator.GetStaleSince(key));
        Assert.True(Services.GetRequiredService<AgentWorkbenchReadStatus>().IsStale(runId, AgentRunService.HistoryKind));
    }

    /// <summary>Preserves the history failure when the status refresh after an observation times out.</summary>
    [Fact]
    public async Task LoadAsync_ObservationWhileHistoryUnreadable_KeepsHistoryFailure()
    {
        Services.AddSingleton<IAgentObservationService>(new StatusObservationService());
        var (runId, revisionId) = WriteRun(_root, Services, AgentMode.Tune);
        var key = runId.ToString();
        MakeHistoryUnreadable(runId);
        var refresh = new TaskCompletionSource<AgentCliRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var reply = StatusReply(runId, revisionId)
            .Replace("2026-12-11T16:05:00+00:00", "9999-12-31T00:00:00Z", StringComparison.Ordinal);
        _runner.Enqueue(CliResult(AgentCliCompletion.Exited, 0, reply));
        _runner.Enqueue(refresh.Task);
        Assert.NotNull(await Coordinator.LoadAsync(key));
        var failures = Coordinator.GetRevisionFailures(key);
        Assert.NotNull(failures.History);

        var observation = Coordinator.ObserveAsync(new AgentObserveRequest
        {
            RunId = runId,
            RevisionId = revisionId,
            Tool = AgentObservationTool.CommanderCategories
        });
        Assert.Equal(2, _runner.Invocations.Count);
        Assert.Equal(failures, Coordinator.GetRevisionFailures(key));

        refresh.SetResult(CliResult(AgentCliCompletion.TimedOut));
        await observation.WaitAsync(TestTimeout);
        Assert.Equal(failures, Coordinator.GetRevisionFailures(key));
    }

    /// <summary>Updates the deadline and typed and displayed states together on a same-revision refresh.</summary>
    [Theory]
    [InlineData(AgentWorkbenchRunState.BudgetExhausted, "Budget exhausted")]
    [InlineData(AgentWorkbenchRunState.Finalized, "Finalized")]
    public async Task ObserveAsync_SameRevisionReportsTerminalState_UpdatesHeaderAndStopsCountdown(
        AgentWorkbenchRunState state, string expectedState)
    {
        var clock = new ManualAgentTimeProvider { Zone = TimeZoneInfo.Utc };
        clock.Advance(RunStartedAt - clock.GetUtcNow());
        Services.AddSingleton<TimeProvider>(clock);
        var counter = new AgentBudgetCounterSnapshot { Limit = 1, Remaining = 1 };
        var observations = new StatusObservationService();
        Services.AddSingleton<IAgentObservationService>(observations);

        var (runId, revisionId) = WriteRun(_root, Services, AgentMode.Tune);
        var runKey = runId.ToString();
        var reply = StatusReply(runId, revisionId).Replace("\"Finalized\"", "\"Active\"", StringComparison.Ordinal);
        _runner.Enqueue(CliResult(AgentCliCompletion.Exited, 0, reply));
        var initial = Assert.IsType<AgentWorkbenchSnapshot>(await Coordinator.LoadAsync(runKey));
        Assert.Equal(AgentWorkbenchRunState.Active, initial.Run.RunState);
        Assert.Equal("Active", initial.Run.State);
        Assert.Equal<DateTimeOffset?>(clock.GetUtcNow().AddMinutes(5), initial.Run.Deadline);

        var status = new AgentRunStatusSummary
        {
            CurrentRevisionId = revisionId,
            State = state,
            Deadline = clock.GetUtcNow().AddMinutes(6),
            Budget = new AgentBudgetSnapshot
            {
                Observations = counter,
                Proposals = counter,
                AcceptedRevisions = counter
            }
        };

        observations.Status = status;
        var startedAt = clock.GetUtcNow();

        await Coordinator.ObserveAsync(new AgentObserveRequest
        {
            RunId = runId,
            RevisionId = revisionId,
            Tool = AgentObservationTool.CommanderCategories
        });

        var updated = Assert.IsType<AgentWorkbenchSnapshot>(Coordinator.GetSnapshot(runKey));
        Assert.Equal(initial.CurrentRevisionId, updated.CurrentRevisionId);
        Assert.Equal(state, updated.Run.RunState);
        Assert.Equal(expectedState, updated.Run.State);
        Assert.Equal(new[] { "Observations", "Proposals", "Accepted revisions" },
            updated.Budget.Select(counter => counter.Label));
        Assert.Equal(startedAt, Assert.Single(updated.Activity).Time);
        Assert.Equal<DateTimeOffset?>(status.Deadline, updated.Run.Deadline);
        Assert.Single(_runner.Invocations);
        Assert.Equal("Deadline 16:06", AgentRunClockText.Format(updated.Run.Deadline, updated.Run.RunState,
            clock.GetUtcNow(), clock.LocalTimeZone));
    }

    private sealed class StatusObservationService : IAgentObservationService
    {
        public AgentRunStatusSummary? Status { get; set; }

        public Task<AgentWorkbenchResult<AgentObservationResult>> ObserveAsync(AgentObserveRequest request,
            AgentWorkbenchOperationContext context, CancellationToken cancellationToken = default) =>
            Task.FromResult(AgentWorkbenchResult<AgentObservationResult>.Rejected(Guid.Empty, "Observation rejected.", null, Status));

        public Task<AgentWorkbenchResult<AgentObservationResult>> DiscoverAsync(AgentDiscoverRequest request,
            AgentWorkbenchOperationContext context, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private void MakeHistoryUnreadable(Guid runId)
    {
        var statePath = StatePath(_root, runId);
        foreach (var path in Directory.GetFiles(Path.GetDirectoryName(statePath)!, "*", SearchOption.AllDirectories))
        {
            if (path != statePath)
            {
                File.WriteAllText(path, "garbage");
            }
        }
    }

    /// <summary>Returns either mark on its own and the earlier mark when both exist.</summary>
    [Theory]
    [InlineData(1, null, 1)]
    [InlineData(null, 1, 1)]
    [InlineData(2, 1, 1)]
    public async Task GetStaleSince_SettingsOrHistoryIsStale_ReturnsEarliestMark(
        int? settingsMinutes, int? historyMinutes, int expectedMinutes)
    {
        var (runId, revisionId) = WriteRun(_root, Services, AgentMode.Tune);
        var key = runId.ToString();
        _runner.Enqueue(CliResult(AgentCliCompletion.Exited, 0, StatusReply(runId, revisionId)));
        Assert.NotNull(await Coordinator.LoadAsync(key));
        var readStatus = Services.GetRequiredService<AgentWorkbenchReadStatus>();
        if (settingsMinutes is int settings)
        {
            readStatus.MarkStale(runId, AgentRunService.SettingsKind, RunStartedAt.AddMinutes(settings));
        }

        if (historyMinutes is int history)
        {
            readStatus.MarkStale(runId, AgentRunService.HistoryKind, RunStartedAt.AddMinutes(history));
        }

        Assert.Equal(RunStartedAt.AddMinutes(expectedMinutes), Coordinator.GetStaleSince(key));
    }

    /// <summary>Surfaces stale summary times and skipped folder counts on the library path.</summary>
    [Fact]
    public async Task ListRunsAsync_StaleAndUnseenUnreadableRuns_SurfacesStaleTimeAndSkippedCount()
    {
        var (cached, _) = WriteRun(_root, Services, AgentMode.Tune);
        Assert.Null(Assert.Single(await Coordinator.ListRunsAsync()).StaleSince);
        var (unseen, _) = WriteRun(_root, Services, AgentMode.Tune);
        File.WriteAllText(StatePath(_root, cached), "garbage");
        File.WriteAllText(StatePath(_root, unseen), "garbage");

        var summary = Assert.Single(await Coordinator.ListRunsAsync());

        Assert.Equal(cached.ToString(), summary.RunId);
        Assert.NotNull(summary.StaleSince);
        Assert.Null(Coordinator.GetStaleSince(summary.RunId));
        Assert.Equal(1, Coordinator.SkippedRunFolders);
    }

    /// <summary>Reports running commands and invokes the subscription only while it is active.</summary>
    [Fact]
    public void SubscribeRunningCommandEnded_CommandReleased_InvokesCallbackOnce()
    {
        var registry = Services.GetRequiredService<AgentCliInFlightRegistry>();
        var runId = Guid.NewGuid();
        var call = new AgentCliInFlightCall(Guid.NewGuid(), runId, "apply", RunStartedAt);
        var ended = 0;

        using (Coordinator.SubscribeRunningCommandEnded(runId.ToString(), () => ended++))
        {
            using (var reservation = registry.TryBegin(call, out _))
            {
                Assert.NotNull(reservation);
                Assert.Equal(call, Assert.Single(Coordinator.GetRunningCommands(runId.ToString())));
                Assert.Equal(0, ended);
            }

            Assert.Equal(1, ended);
            Assert.Empty(Coordinator.GetRunningCommands(runId.ToString()));
        }

        using var invalid = Coordinator.SubscribeRunningCommandEnded("sample-run", () => ended++);
        using (var reservation = registry.TryBegin(call with { OperationId = Guid.NewGuid() }, out _))
        {
            Assert.NotNull(reservation);
            Assert.Empty(Coordinator.GetRunningCommands("sample-run"));
        }

        Assert.Equal(1, ended);
    }

    void IDisposable.Dispose()
    {
        try
        {
            base.Dispose();
        }
        finally
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private AgentWorkbenchCoordinator Coordinator => Services.GetRequiredService<AgentWorkbenchCoordinator>();
}
