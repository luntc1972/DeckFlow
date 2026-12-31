using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using DeckFlow.CLI.Agent;
using DeckFlow.CLI.AgentTools;
using DeckFlow.CLI.AgentTools.Dto;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Tests.Agent.Fixtures;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DeckFlow.Core.Tests.Agent;

public sealed partial class AgentCommandTests
{
    private const string EdhrecBase = "https://json.edhrec.com/pages/";
    private static readonly Guid BoardCard = new("ba18064f-0f73-43a6-a3bf-8f407a7453c9");
    private static readonly Guid OtherBoardCard = new("6710b237-b144-410b-bba1-efad8cf43b1d");

    [Fact]
    public async Task Observe_AuthorizedCandidates_ReturnsRankedSourcesInCliEnvelope()
    {
        var transport = new CandidateTransport(Page(List("Top Cards", Row("Arcane Signet", 8, 10))));
        using var run = CandidateRun(transport, configure: spec => spec with
        {
            CandidateBoards =
            [
                Board(AgentCandidateBoardKind.Considering, BoardCard, OtherBoardCard),
                Board(AgentCandidateBoardKind.Maybeboard, OtherBoardCard)
            ]
        });
        await run.InitAsync();

        var evidence = await ObserveCandidatesAsync(run);
        var sources = Sources(evidence);
        Assert.Equal(new[] { "Considering", "Maybeboard", "Edhrec" }, sources.Select(source => Text(source, "kind")));
        Assert.Equal(new[] { 1, 2, 3 }, sources.Select(source => source.GetProperty("rank").GetInt32()));
        Assert.Equal(new[] { "Ok", "Empty", "Ok" }, sources.Select(source => Text(source, "status")));
        Assert.Equal(new[] { 1, 2 }, Candidates(sources[0]).Select(card => card.GetProperty("rank").GetInt32()));
        Assert.Equal(BoardCard, Candidates(sources[0])[0].GetProperty("canonicalCardId").GetGuid());
        var remote = Assert.Single(Candidates(sources[2]));
        Assert.Equal("Arcane Signet", Text(remote, "cardName"));
        Assert.Equal(1, remote.GetProperty("rank").GetInt32());
        Assert.True(!remote.TryGetProperty("canonicalCardId", out var id) || id.ValueKind == JsonValueKind.Null);
        Assert.Contains("color identity", Text(evidence.GetProperty("result"), "note"));
        Assert.Equal("Edhrec", Text(evidence, "provider"));
        Assert.Equal(EdhrecBase, Text(evidence.GetProperty("fingerprint"), "remoteEndpoint"));
    }

    [Fact]
    public async Task Observe_ProductionKnowledgeWithLocalBoards_UsesLocalEvidence()
    {
        var transport = new CandidateTransport(Page());
        using var run = CandidateRun(transport, authorized: false, knowledgeSource: AgentProvider.ProductionCategories,
            configure: spec => spec with
            {
                Providers =
                [
                    new AgentProviderPermission
                    {
                        Provider = AgentProvider.ProductionCategories,
                        AllowedData = []
                    }
                ]
            });
        await run.InitAsync();

        var evidence = await ObserveCandidatesAsync(run);
        Assert.Single(Candidates(Sources(evidence)[0]));
        Assert.Equal("Local", Text(evidence, "provider"));
        Assert.True(!evidence.GetProperty("fingerprint").TryGetProperty("remoteEndpoint", out var endpoint)
            || endpoint.ValueKind == JsonValueKind.Null);
        Assert.Empty(transport.Requests);
    }

    [Fact]
    public async Task Observe_AuthorizedCandidates_ReusesEvidenceOnlyWithinRemoteWindow()
    {
        var transport = new CandidateTransport(Page(List("Top Cards", Row("Arcane Signet", 8, 10))));
        using var run = CandidateRun(transport);
        await run.InitAsync();

        var first = await ObserveCandidatesAsync(run);
        run.Clock.Now = run.Clock.Now.AddSeconds(30);
        var second = await ObserveCandidatesAsync(run);
        Assert.Equal(first.GetProperty("result").GetRawText(), second.GetProperty("result").GetRawText());
        Assert.Equal(Text(first, "evidenceId"), Text(second, "reusedEvidenceId"));
        Assert.Single(transport.Requests);

        run.Clock.Now = run.Clock.Now.AddSeconds(31);
        var third = await ObserveCandidatesAsync(run);
        Assert.Equal(first.GetProperty("result").GetRawText(), third.GetProperty("result").GetRawText());
        Assert.NotEqual(Text(first, "observedAt"), Text(third, "observedAt"));
        Assert.Equal(2, transport.Requests.Count);
    }

    [Fact]
    public async Task Observe_InDeckAndCommanderCards_ExcludesUntilCut()
    {
        var transport = new CandidateTransport(Page(List("Top Cards",
            Row("fixture commander"), Row("FIXTURE CUT"), Row("Sol Ring"))));
        using var run = CandidateRun(transport, configure: spec => spec with
        {
            Goals = [AgentAnalyzeWorkflowFixture.RoleGoal()],
            CandidateBoards = [Board(AgentCandidateBoardKind.Maybeboard, Cut, BoardCard)]
        }, goalEvidenceProducer: new AgentGoalEvidenceProducerFixture());
        await run.InitAsync();

        var initial = Sources(await ObserveCandidatesAsync(run));
        Assert.Equal(new[] { "Fixture Maybe" }, Names(initial[0]));
        Assert.Equal(new[] { "Sol Ring" }, Names(initial[1]));

        var preview = AssertOk(await run.InvokeAsync(Change(run.InitialId, adds: [Card(Land)], removes: [Card(Cut)]),
            "preview", run.RunId), "preview");
        AssertOk(await run.InvokeAsync("", "apply", run.RunId, Text(preview, "previewId")), "apply");
        var later = Sources(await ObserveCandidatesAsync(run, run.State.CurrentRevisionId));
        Assert.Equal(new[] { "Fixture Cut", "Fixture Maybe" }, Names(later[0]));
        Assert.Equal(new[] { "Sol Ring" }, Names(later[1]));

        // Store a revision with no commander entry to isolate the exclusion from the sealed commander slot.
        var current = Require(run.Store.ReadRevision(run.RunId, run.State.CurrentRevisionId));
        var entries = current.Entries.Where(entry => entry.CardId != Commander).ToArray();
        Assert.DoesNotContain(entries, entry => entry.CardId == Commander);
        var withoutCommander = current with
        {
            RevisionId = Guid.NewGuid(),
            BaseRevisionId = current.RevisionId,
            Entries = entries,
            DeckHash = AgentRunStore.ComputeDeckContentHash(entries)
        };
        Require(run.Store.Apply(run.RunId, current.RevisionId, withoutCommander));

        var withoutCommanderSources = Sources(await ObserveCandidatesAsync(run, withoutCommander.RevisionId));
        Assert.Equal(new[] { "Sol Ring" }, Names(withoutCommanderSources[1]));
    }

    [Fact]
    public async Task Observe_MaybeboardCardAlsoOnEdhrec_KeepsBoardEntryOnly()
    {
        var transport = new CandidateTransport(Page(List("Top Cards", Row("fixture maybe"), Row("Sol Ring"))));
        using var run = CandidateRun(transport);
        await run.InitAsync();

        var sources = Sources(await ObserveCandidatesAsync(run));
        Assert.Equal(new[] { "Fixture Maybe" }, Names(sources[0]));
        Assert.Equal(new[] { "Sol Ring" }, Names(sources[1]));
    }

    [Fact]
    public async Task Observe_EdhrecUnauthorized_ReturnsBoardsWithoutRequests()
    {
        var transport = new CandidateTransport(Page());
        using var run = CandidateRun(transport, authorized: false);
        await run.InitAsync();

        var evidence = await ObserveCandidatesAsync(run);
        var sources = Sources(evidence);
        Assert.Single(Candidates(sources[0]));
        Assert.Equal("NotAuthorized", Text(sources[1], "status"));
        Assert.Empty(Candidates(sources[1]));
        Assert.False(Candidates(sources[0])[0].GetProperty("isNew").GetBoolean());
        Assert.Equal("Local", Text(evidence, "provider"));
        Assert.Empty(transport.Requests);
    }

    [Fact]
    public async Task Observe_TwoSealedCommanders_ReportsEdhrecUnavailableWithoutRequests()
    {
        var transport = new CandidateTransport(Page());
        using var run = CandidateRun(transport, configure: spec => spec with
        {
            Commanders = [.. spec.Commanders, new AgentCommanderSlot { Slot = 2, CardId = OtherBoardCard }],
            InitialDeck = [Card(Commander, zone: AgentZone.CommandZone), Card(OtherBoardCard, zone: AgentZone.CommandZone),
                Card(Land, 97), Card(Cut)]
        });
        await run.InitAsync();

        var sources = Sources(await ObserveCandidatesAsync(run));
        Assert.Single(Candidates(sources[0]));
        Assert.Equal("Unavailable", Text(sources[1], "status"));
        Assert.Equal("multi-commander runs are not supported", Text(sources[1], "note"));
        Assert.Empty(transport.Requests);
    }

    [Fact]
    public async Task Observe_EdhrecFails_ReturnsBoardsAndUnavailableSource()
    {
        var transport = new CandidateTransport((_, _) => Response("", HttpStatusCode.ServiceUnavailable));
        using var run = CandidateRun(transport);
        await run.InitAsync();

        var sources = Sources(await ObserveCandidatesAsync(run));
        Assert.Single(Candidates(sources[0]));
        Assert.Equal("Unavailable", Text(sources[1], "status"));
        Assert.Empty(Candidates(sources[1]));
        Assert.Single(transport.Requests);
    }

    [Fact]
    public async Task Observe_CallerCancelsDuringEdhrecFetch_ReturnsObservationCancelled()
    {
        using var cancellation = new CancellationTokenSource();
        var transport = new CandidateTransport((_, token) =>
        {
            cancellation.Cancel();
            token.ThrowIfCancellationRequested();
            throw new InvalidOperationException("The HTTP token did not observe caller cancellation.");
        });
        using var run = CandidateRun(transport);
        await run.InitAsync();

        var error = await Assert.ThrowsAsync<AgentCommandException>(() =>
            ObserveCandidatesDirectAsync(run, run.Observe, cancellation.Token));
        Assert.Equal(AgentErrorCode.ObservationCancelled, error.Code);
        Assert.Single(transport.Requests);
    }

    [Fact]
    public async Task Observe_CandidatesDeadlinePassed_ReturnsDeadlineExpired()
    {
        var transport = new CandidateTransport(Page());
        using var run = CandidateRun(transport);
        await run.InitAsync();
        run.Clock.Now = run.State.RunSpec.Authorization.Budget.Deadline;

        AssertError(await InvokeCandidatesAsync(run), "observe", nameof(AgentErrorCode.DeadlineExpired),
            AgentCommandExitCodes.Exhausted);
        Assert.Empty(transport.Requests);
    }

    [Fact]
    public async Task Observe_SealedBracketFour_UsesOptimizedPage()
    {
        var transport = new CandidateTransport(Page(List("Top Cards", Row("Sol Ring"))));
        using var run = CandidateRun(transport, bracket: 4);
        await run.InitAsync();

        var source = Sources(await ObserveCandidatesAsync(run))[^1];
        Assert.EndsWith("/optimized.json", Assert.Single(transport.Requests).AbsolutePath);
        Assert.Equal("optimized", Text(source, "page"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(9)]
    public async Task Observe_NoSupportedSealedBracket_UsesUnfilteredPage(int? bracket)
    {
        var transport = new CandidateTransport(Page(List("Top Cards", Row("Sol Ring"))));
        using var run = CandidateRun(transport, bracket: bracket);
        await run.InitAsync();

        var source = Sources(await ObserveCandidatesAsync(run))[^1];
        Assert.Equal("/pages/commanders/fixture-commander.json", Assert.Single(transport.Requests).AbsolutePath);
        Assert.Equal("unfiltered", Text(source, "page"));
    }

    [Fact]
    public async Task Observe_BracketPageMissing_ReportsUnfilteredFallback()
    {
        var transport = new CandidateTransport((uri, _) => uri.AbsolutePath.EndsWith("/optimized.json", StringComparison.Ordinal)
            ? Response("", HttpStatusCode.NotFound)
            : Response(Page(List("Top Cards", Row("Sol Ring")))));
        using var run = CandidateRun(transport, bracket: 4);
        await run.InitAsync();

        var source = Sources(await ObserveCandidatesAsync(run))[^1];
        Assert.Equal(2, transport.Requests.Count);
        Assert.Equal("unfiltered", Text(source, "page"));
        Assert.Equal("bracket page failed", Text(source, "fallbackReason"));
    }

    [Fact]
    public async Task Observe_OriginalOnlyPool_ReturnsUnsupportedPoolWithoutRequests()
    {
        var transport = new CandidateTransport(Page());
        using var run = CandidateRun(transport, pool: AgentPoolMode.OriginalOnly);
        await run.InitAsync();

        var chargedBefore = run.State.GetChargedCost();
        AssertError(await InvokeCandidatesAsync(run), "observe", nameof(AgentErrorCode.UnsupportedPool),
            AgentCommandExitCodes.Rejected);
        Assert.Equal(chargedBefore, run.State.GetChargedCost());
        Assert.Empty(transport.Requests);
    }

    [Fact]
    public async Task Observe_ApprovedListPool_MarksOnlyApprovedIdsAndNormalizedNames()
    {
        var transport = new CandidateTransport(Page(List("Top Cards", Row("FIXTURE CONSIDER"), Row("Sol Ring"))));
        using var run = CandidateRun(transport, pool: AgentPoolMode.ApprovedList, configure: spec => spec with
        {
            ApprovedPool = [Card(BoardCard), Card(OtherBoardCard), Card(Land, 99), Card(Cut)],
            CandidateBoards = [Board(AgentCandidateBoardKind.Maybeboard, BoardCard, UnapprovedBoardCard)]
        });
        await run.InitAsync();

        var evidence = await ObserveCandidatesAsync(run);
        Assert.Equal("canonical-card-ids-v2", Text(evidence.GetProperty("fingerprint"), "localVersion"));
        var sources = Sources(evidence);
        Assert.Equal(new[] { true, false }, Candidates(sources[0]).Select(card => card.GetProperty("inPool").GetBoolean()));
        Assert.Equal(new[] { "FIXTURE CONSIDER", "Sol Ring" }, Names(sources[1]));
        Assert.Equal(new[] { true, false }, Candidates(sources[1]).Select(card => card.GetProperty("inPool").GetBoolean()));
    }

    [Fact]
    public async Task Observe_AllLegalPool_MarksAllCandidatesInPool()
    {
        var transport = new CandidateTransport(Page(List("Top Cards", Row("Sol Ring"))));
        using var run = CandidateRun(transport);
        await run.InitAsync();

        var sources = Sources(await ObserveCandidatesAsync(run));
        Assert.All(sources, source => Assert.True(Assert.Single(Candidates(source)).GetProperty("inPool").GetBoolean()));
    }

    [Fact]
    public async Task Observe_MoreThan75MainCandidates_CapsRankedMainGroupAfterExclusion()
    {
        var transport = new CandidateTransport(Page(
            List("Top Cards", [Row("Fixture Cut", 1001, 1000), .. MainRows()]),
            List("New Cards", Row("New Arrival"))));
        using var run = CandidateRun(transport);
        await run.InitAsync();

        var remote = Sources(await ObserveCandidatesAsync(run))[^1];
        Assert.Equal(Enumerable.Range(2, 75).Reverse().Select(number => $"Main {number:D2}"),
            Names(remote).Take(75));
        Assert.Equal(new[] { "New Arrival" }, Names(remote).Skip(75));
    }

    [Fact]
    public async Task Observe_EdhrecClientTargetsUnapprovedHost_BlocksBeforeTransport()
    {
        var transport = new CandidateTransport(Page());
        using var run = CandidateRun(transport);
        await run.InitAsync();

        AgentObservationSession Session(AgentRunStore store, string runId, string root) =>
            new(store, runId, root, root, run.Clock, _ => null, async (_, _, budget, token) =>
            {
                var options = new AgentToolHostOptions(AgentKnowledgeSource.Local, root, root, Api: null);
                using var host = AgentToolHost.Build(options, budget, run.State.RunSpec.ToolSettings.FeatureFlags,
                    needsLocalKnowledge: false);
                using var client = host.GetRequiredService<IHttpClientFactory>().CreateClient("edhrec");
                await client.GetStringAsync("https://outside.example/pages/commanders/fixture-commander.json", token);
                return new AgentToolEnvelope
                {
                    Ok = true,
                    Tool = "candidates",
                    KnowledgeSource = "local",
                    Data = new ObservedCandidates { Sources = [], Note = "No candidates." }
                };
            }, transportHandlerFactory: () => transport);

        var error = await Assert.ThrowsAsync<AgentCommandException>(() => ObserveCandidatesDirectAsync(run, Session));
        Assert.Equal(AgentErrorCode.ObservationFailed, error.Code);
        Assert.Equal(AgentObservationRequestBudget.BlockedRequestReason, Assert.Single(run.State.ObservationHealth).Reason);
        Assert.Empty(transport.Requests);
    }

    [Fact]
    public async Task Observe_BracketFallbackBeyondNestedRequestCap_FailsBeforeSecondTransportCall()
    {
        var transport = new CandidateTransport((_, _) => Response("", HttpStatusCode.NotFound));
        using var run = CandidateRun(transport, bracket: 4, requestCap: 1);
        await run.InitAsync();

        var response = await InvokeCandidatesAsync(run);
        AssertError(response, "observe", nameof(AgentErrorCode.NestedRequestCap),
            AgentCommandExitCodes.Rejected);
        Assert.Equal("Provider request cap exceeded.", Text(response.Json.GetProperty("error"), "message"));
        Assert.EndsWith("/optimized.json", Assert.Single(transport.Requests).AbsolutePath);
    }

    [Fact]
    public async Task Observe_NoBoardsAndEdhrecUnauthorized_ReturnsEmptyUnauthorizedSource()
    {
        var transport = new CandidateTransport(Page());
        using var run = CandidateRun(transport, authorized: false, configure: spec => spec with { CandidateBoards = null });
        await run.InitAsync();

        var source = Assert.Single(Sources(await ObserveCandidatesAsync(run)));
        Assert.Equal("Edhrec", Text(source, "kind"));
        Assert.Equal(1, source.GetProperty("rank").GetInt32());
        Assert.Equal("NotAuthorized", Text(source, "status"));
        Assert.Contains("no boards are sealed", Text(source, "note"), StringComparison.OrdinalIgnoreCase);
        Assert.Empty(Candidates(source));
        Assert.Empty(transport.Requests);
    }

    [Fact]
    public async Task Observe_MainCardsAcrossLists_RanksByShareThenDecksThenName()
    {
        var transport = new CandidateTransport(Page(
            List("Early", Row("Low", 1, 10, lift: 99), Row("Zulu", 10, 20), Row("Winner", 1, 10)),
            List("Late", Row("Alpha", 10, 20), Row("Fewer Decks", 5, 10),
                Row("Winner", 9, 10, lift: 0.5, synergy: -0.2))));
        using var run = CandidateRun(transport);
        await run.InitAsync();

        var remote = Sources(await ObserveCandidatesAsync(run))[^1];
        Assert.Equal(new[] { "Winner", "Alpha", "Zulu", "Fewer Decks", "Low" }, Names(remote));
        var winner = Candidates(remote)[0];
        Assert.Equal("Late", Text(winner, "listHeader"));
        Assert.Equal(9, winner.GetProperty("decks").GetInt32());
        Assert.Equal(10, winner.GetProperty("potentialDecks").GetInt32());
        Assert.Equal(0.5, winner.GetProperty("lift").GetDouble());
        Assert.Equal(-0.2, winner.GetProperty("synergy").GetDouble());
    }

    [Fact]
    public async Task Observe_NewOnlyCard_AppendsFlaggedInNewListOrder()
    {
        var transport = new CandidateTransport(Page(List("Top Cards", MainRows()),
            List("New Cards", Row("Zulu New"), Row("Alpha New"))));
        using var run = CandidateRun(transport);
        await run.InitAsync();

        var cards = Candidates(Sources(await ObserveCandidatesAsync(run))[^1]);
        Assert.Equal(77, cards.Length);
        Assert.Equal(new[] { "Zulu New", "Alpha New" }, cards.Skip(75).Select(card => Text(card, "cardName")));
        Assert.All(cards.Skip(75), card => AssertNew(card, "New Cards"));
    }

    [Fact]
    public async Task Observe_NewCardInsideMainCap_KeepsMainRankAndFlagsOnce()
    {
        var transport = new CandidateTransport(Page(List("Top Cards", MainRows()),
            List("New Cards", Row("MAIN 75"))));
        using var run = CandidateRun(transport);
        await run.InitAsync();

        var cards = Candidates(Sources(await ObserveCandidatesAsync(run))[^1]);
        Assert.Equal(75, cards.Length);
        var card = Assert.Single(cards, entry => entry.GetProperty("isNew").GetBoolean());
        Assert.Equal("Main 75", Text(card, "cardName"));
        Assert.Equal(2, card.GetProperty("rank").GetInt32());
        AssertNew(card, "Top Cards");
    }

    [Fact]
    public async Task Observe_NewCardCutByMainCap_AppendsAndFlagsOnce()
    {
        var transport = new CandidateTransport(Page(List("Top Cards", MainRows()),
            List("New Cards", Row("Main 01", 3, 11))));
        using var run = CandidateRun(transport);
        await run.InitAsync();

        var cards = Candidates(Sources(await ObserveCandidatesAsync(run))[^1]);
        Assert.Equal(76, cards.Length);
        var card = Assert.Single(cards, entry => Text(entry, "cardName") == "Main 01");
        Assert.Equal(76, card.GetProperty("rank").GetInt32());
        Assert.Equal(3, card.GetProperty("decks").GetInt32());
        AssertNew(card, "New Cards");
    }

    [Fact]
    public async Task Observe_NewCardOnMaybeboard_FlagsBoardEntryWithoutRepeatingIt()
    {
        var transport = new CandidateTransport(Page(List("Top Cards", Row("Fixture Maybe")),
            List("New Cards", Row("fixture maybe"))));
        using var run = CandidateRun(transport);
        await run.InitAsync();

        var sources = Sources(await ObserveCandidatesAsync(run));
        Assert.True(Assert.Single(Candidates(sources[0])).GetProperty("isNew").GetBoolean());
        Assert.Empty(Candidates(sources[1]));
    }

    [Fact]
    public async Task Observe_RepeatedNewCardsAndInDeckEntries_ReturnsEachEligibleCardExactlyOnce()
    {
        var transport = new CandidateTransport(Page(
            List("Top Cards", [.. MainRows(), Row("Fixture Maybe"), Row("Fixture Cut")]),
            List("New Cards", Row("fixture maybe"), Row("Main 75"), Row("Main 01"), Row("New Only"), Row("Fixture Cut")),
            List("New Cards", Row("new only"), Row("MAIN 01"))));
        using var run = CandidateRun(transport);
        await run.InitAsync();

        var sources = Sources(await ObserveCandidatesAsync(run));
        var cards = sources.SelectMany(Candidates).ToArray();
        Assert.DoesNotContain(cards, card => Text(card, "cardName") == "Fixture Cut");
        Assert.Equal(new[] { "Fixture Maybe", "Main 75", "Main 01", "New Only" },
            cards.Where(card => card.GetProperty("isNew").GetBoolean()).Select(card => Text(card, "cardName")));
        Assert.Equal(cards.Length, cards.Select(card => Text(card, "cardName")).Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public async Task Observe_ZeroOrMissingPotentialDecks_RanksAfterValidZeroShare()
    {
        var transport = new CandidateTransport(Page(List("Top Cards",
            Row("Missing Potential", 500), Row("Zero Potential", 999, 0), Row("Valid Zero Share", 0, 100))));
        using var run = CandidateRun(transport);
        await run.InitAsync();

        Assert.Equal(new[] { "Valid Zero Share", "Zero Potential", "Missing Potential" },
            Names(Sources(await ObserveCandidatesAsync(run))[^1]));
    }

    [Fact]
    public async Task Observe_EdhrecNameInCatalog_UsesCatalogIdWithoutScryfall()
    {
        var transport = new CandidateTransport(Page(List("Top Cards", Row("fixture CONSIDER", 8, 10))));
        using var run = CandidateRun(transport, scryfallData: [AgentProviderData.CardId, AgentProviderData.CardName]);
        await run.InitAsync();

        var source = Sources(await ObserveCandidatesAsync(run))[^1];
        Assert.Equal(OtherBoardCard, CandidateId(Assert.Single(Candidates(source))));
        Assert.Equal("json.edhrec.com", Assert.Single(transport.Requests).Host);
    }

    [Fact]
    public async Task Observe_AuthorizedScryfallNameLookup_ResolvesFullAndFrontFaceNames()
    {
        var ids = new[] { BoardCard, OtherBoardCard, UnapprovedBoardCard };
        var transport = new CandidateTransport((uri, _) => uri.Host == "api.scryfall.com"
            ? Response(Collection([("Front // Back", ids[0]), ("One // Two", ids[1]), ("SP//dr, Piloted by Peni", ids[2])]))
            : Response(Page(List("Top Cards", Row("front / Back"), Row("One"), Row("SP//dr, Piloted by Peni")))));
        using var run = CandidateRun(transport, scryfallData: [AgentProviderData.CardId, AgentProviderData.CardName]);
        await run.InitAsync();

        var evidence = await ObserveCandidatesAsync(run);
        var cards = Candidates(Sources(evidence)[^1]);
        Assert.Equal(nameof(AgentEvidenceCompleteness.Complete), Text(evidence, "completeness"));
        Assert.Equal(nameof(AgentProvider.Edhrec), Text(evidence, "provider"));
        Assert.Contains(evidence.GetProperty("warnings").EnumerateArray(),
            warning => warning.GetString() == "Contacted providers include Scryfall, Edhrec.");
        Assert.Equal(ids.Select(id => (Guid?)id), cards.Select(CandidateId));
        Assert.Equal("/cards/collection", Assert.Single(transport.Requests, uri => uri.Host == "api.scryfall.com").AbsolutePath);
        Assert.Equal(new[] { "front", "One", "SP//dr, Piloted by Peni" }, CollectionNames(transport));
    }

    [Fact]
    public async Task Observe_ScryfallNameNotFound_LeavesOnlyMissingIdNull()
    {
        var transport = new CandidateTransport((uri, _) => uri.Host == "api.scryfall.com"
            ? Response(Collection([("Found", OtherBoardCard)], "Missing"))
            : Response(Page(List("Top Cards", Row("Found"), Row("Missing")))));
        using var run = CandidateRun(transport, scryfallData: [AgentProviderData.CardId, AgentProviderData.CardName]);
        await run.InitAsync();

        var source = Sources(await ObserveCandidatesAsync(run))[^1];
        Assert.Equal("Ok", Text(source, "status"));
        Assert.Equal(new Guid?[] { OtherBoardCard, null }, Candidates(source).Select(CandidateId));
    }

    [Theory]
    [InlineData(AgentProviderData.CardId)]
    [InlineData(AgentProviderData.CardName)]
    public async Task Observe_ScryfallPermissionMissing_LeavesIdsNullWithoutScryfallRequests(AgentProviderData allowed)
    {
        var transport = new CandidateTransport(Page(List("Top Cards", Row("Unresolved"))));
        using var run = CandidateRun(transport, scryfallData: [allowed]);
        await run.InitAsync();

        var evidence = await ObserveCandidatesAsync(run);
        var source = Sources(evidence)[^1];
        Assert.Equal(nameof(AgentEvidenceCompleteness.Complete), Text(evidence, "completeness"));
        Assert.DoesNotContain(evidence.GetProperty("warnings").EnumerateArray(),
            warning => warning.GetString()?.Contains(nameof(AgentProvider.Scryfall), StringComparison.Ordinal) == true);
        Assert.Null(CandidateId(Assert.Single(Candidates(source))));
        Assert.Contains("Scryfall name resolution is not authorized.", Text(source, "note"));
        Assert.Equal("json.edhrec.com", Assert.Single(transport.Requests).Host);
    }

    [Fact]
    public async Task Observe_BracketFallbackAndScryfallBatchesAtCap_ReportsUnresolvedNames()
    {
        var batchSize = AgentCostTable.MaxScryfallCollectionIds;
        var names = Enumerable.Range(1, 2 * batchSize + 1).Select(number => $"Suggestion {number:D3}").ToArray();
        var batches = 0;
        var page = Page(List("Top Cards", names.Take(batchSize).Select(name => Row(name)).ToArray()),
            List("New Cards", names.Skip(batchSize).Select(name => Row(name)).ToArray()));
        var transport = new CandidateTransport((uri, _) => uri.Host == "api.scryfall.com"
            ? Response(Collection(names.Skip(batches++ * batchSize).Take(batchSize)
                .Where(name => name != names[0]).Select(name => (name, OtherBoardCard)).ToArray()))
            : Response(uri.AbsolutePath.EndsWith("/fixture-commander.json", StringComparison.Ordinal) ? page : Page()));
        using var run = CandidateRun(transport, bracket: 4,
            scryfallData: [AgentProviderData.CardId, AgentProviderData.CardName]);
        await run.InitAsync();

        var evidence = await ObserveCandidatesAsync(run);
        var source = Sources(evidence)[^1];
        var cards = Candidates(source);
        AssertCompleteUnreusedCandidateEvidence(evidence);
        Assert.Equal("Ok", Text(source, "status"));
        Assert.Equal(names, Names(source));
        Assert.Equal(AgentCostTable.MaxNestedRequests, transport.Requests.Count);
        Assert.Equal(2, batches);
        Assert.Equal(names[..^1], transport.CollectionRequests.SelectMany(CollectionNames).ToArray());
        Assert.Null(CandidateId(cards[0]));
        Assert.All(cards[1..^1], card => Assert.Equal(OtherBoardCard, CandidateId(card)));
        Assert.Null(CandidateId(cards[^1]));
        Assert.Contains("Unresolved name count is 2.", Text(source, "note"));
        Assert.Contains("Names stopped by cap: 1. Names left unresolved by earlier batches: 1.", Text(source, "note"));

        batches = 0;
        AssertCompleteUnreusedCandidateEvidence(await ObserveCandidatesAsync(run));
        Assert.Equal(2, batches);
        Assert.Equal(names[..^1], transport.CollectionRequests.Skip(2).SelectMany(CollectionNames).ToArray());
        Assert.Empty(run.State.ObservationHealth);
    }

    [Fact]
    public async Task Observe_ScryfallRetryExhaustsCap_LaterBatchIsNotSent()
    {
        var batchSize = AgentCostTable.MaxScryfallCollectionIds;
        var names = Enumerable.Range(1, batchSize + 1).Select(number => $"Suggestion {number:D3}").ToArray();
        var page = Page(List("Top Cards", names[..^1].Select(name => Row(name)).ToArray()),
            List("New Cards", Row(names[^1])));
        var attempts = 0;
        // Why: The first batch succeeds on retry, using the last request before the second batch.
        var transport = new CandidateTransport((uri, _) => uri.Host != "api.scryfall.com"
            ? Response(page)
            : ++attempts == 1 ? Response("", HttpStatusCode.InternalServerError)
            : Response(Collection(names[..^1].Select(name => (name, OtherBoardCard)).ToArray())));
        using var run = CandidateRun(transport, requestCap: 3,
            scryfallData: [AgentProviderData.CardId, AgentProviderData.CardName]);
        await run.InitAsync();

        var evidence = await ObserveCandidatesAsync(run);
        var source = Sources(evidence)[^1];
        Assert.Equal("Ok", Text(source, "status"));
        AssertCompleteUnreusedCandidateEvidence(evidence);
        Assert.Equal(3, transport.Requests.Count);
        Assert.Equal(2, transport.CollectionRequests.Count);
        Assert.All(transport.CollectionRequests, request => Assert.Equal(names[..^1], CollectionNames(request)));
        Assert.Equal(Enumerable.Repeat<Guid?>(OtherBoardCard, batchSize).Append(null), Candidates(source).Select(CandidateId));
        Assert.Contains("Unresolved name count is 1.", Text(source, "note"));

        attempts = 0;
        AssertCompleteUnreusedCandidateEvidence(await ObserveCandidatesAsync(run));
        Assert.Equal(4, transport.CollectionRequests.Count);
        Assert.All(transport.CollectionRequests.Skip(2), request => Assert.Equal(names[..^1], CollectionNames(request)));
        Assert.Empty(run.State.ObservationHealth);
    }

    [Fact]
    public async Task Observe_ScryfallReturnsMismatchedNames_LeavesIdsNull()
    {
        var transport = new CandidateTransport((uri, _) => uri.Host == "api.scryfall.com"
            ? Response(Collection([("Different", OtherBoardCard), ("Front // Wrong Back", BoardCard)]))
            : Response(Page(List("Top Cards", Row("Expected"), Row("Front // Back")))));
        using var run = CandidateRun(transport, scryfallData: [AgentProviderData.CardId, AgentProviderData.CardName]);
        await run.InitAsync();

        var source = Sources(await ObserveCandidatesAsync(run))[^1];
        Assert.Equal("Ok", Text(source, "status"));
        Assert.All(Candidates(source), card => Assert.Null(CandidateId(card)));
        Assert.Equal(new[] { "Expected", "Front" }, CollectionNames(transport));
    }

    [Fact]
    public async Task Observe_ScryfallCollectionFails_ReturnsEdhrecCandidatesWithNote()
    {
        var transport = new CandidateTransport((uri, _) => uri.Host == "api.scryfall.com"
            ? Response("", HttpStatusCode.BadRequest)
            : Response(Page(List("Top Cards", Row("Unresolved")))));
        using var run = CandidateRun(transport, scryfallData: [AgentProviderData.CardId, AgentProviderData.CardName]);
        await run.InitAsync();

        var first = await ObserveCandidatesAsync(run);
        var second = await ObserveCandidatesAsync(run);
        foreach (var evidence in new[] { first, second })
        {
            var source = Sources(evidence)[^1];
            AssertCompleteUnreusedCandidateEvidence(evidence);
            Assert.Equal("Ok", Text(source, "status"));
            Assert.Null(CandidateId(Assert.Single(Candidates(source))));
            Assert.Contains("Scryfall name resolution failed. Unresolved name count is 1.", Text(source, "note"));
        }

        Assert.Equal(2, transport.CollectionRequests.Count);
        Assert.Empty(run.State.ObservationHealth);
    }

    private static void AssertCompleteUnreusedCandidateEvidence(JsonElement evidence)
    {
        Assert.Equal(nameof(AgentEvidenceCompleteness.Complete), Text(evidence, "completeness"));
        Assert.False(evidence.GetProperty("truncated").GetBoolean());
        Assert.Equal(JsonValueKind.Null, evidence.GetProperty("diagnostic").ValueKind);
        Assert.Equal(JsonValueKind.Null, evidence.GetProperty("reusedEvidenceId").ValueKind);
        Assert.DoesNotContain(evidence.GetProperty("warnings").EnumerateArray(),
            warning => warning.GetString()!.Contains("truncated", StringComparison.OrdinalIgnoreCase));
    }

    private static Guid? CandidateId(JsonElement card) =>
        card.TryGetProperty("canonicalCardId", out var id) && id.ValueKind != JsonValueKind.Null ? id.GetGuid() : null;

    private static string Collection((string Name, Guid Id)[] cards, params string[] missing) =>
        JsonSerializer.Serialize(new
        {
            @object = "list",
            data = cards.Select(card => new { name = card.Name, id = card.Id }),
            not_found = missing.Select(name => new { name }),
        });

    private static string[] CollectionNames(CandidateTransport transport) =>
        CollectionNames(Assert.Single(transport.CollectionRequests));

    private static string[] CollectionNames((HttpMethod Method, string Body) request)
    {
        var (method, body) = request;
        Assert.Equal(HttpMethod.Post, method);
        using var json = JsonDocument.Parse(body);
        return json.RootElement.GetProperty("identifiers").EnumerateArray().Select(item => Text(item, "name")).ToArray();
    }

    private static readonly Guid UnapprovedBoardCard = new("6c4925ae-7076-4a3b-af8e-a9f470b3c19b");

    private static Fixture CandidateRun(CandidateTransport transport, bool authorized = true, int? bracket = null,
        AgentProvider knowledgeSource = AgentProvider.Local, AgentPoolMode pool = AgentPoolMode.AllLegal,
        Func<AgentCommandRunSpec, AgentCommandRunSpec>? configure = null, int requestCap = AgentCostTable.MaxNestedRequests,
        AgentGoalEvidenceProducerFixture? goalEvidenceProducer = null, AgentProviderData[]? scryfallData = null) =>
        new(complete: pool != AgentPoolMode.OriginalOnly, knowledgeSource: knowledgeSource,
            providers:
            [
                .. authorized ? new[] { new AgentProviderPermission
                {
                    Provider = AgentProvider.Edhrec,
                    AllowedData = [AgentProviderData.CommanderName]
                } } : [],
                .. scryfallData is null ? [] : new[] { new AgentProviderPermission
                {
                    Provider = AgentProvider.Scryfall,
                    AllowedData = scryfallData
                } },
            ],
            candidateTransport: () => transport, candidateRequestCap: requestCap,
            goalEvidenceProducer: goalEvidenceProducer,
            configureSpec: spec =>
            {
                var cards = new Dictionary<Guid, AgentCommandRunSpec.CardIdentity>(spec.CanonicalCards)
                {
                    [BoardCard] = new() { Name = "Fixture Maybe" },
                    [OtherBoardCard] = new() { Name = "Fixture Consider" },
                    [UnapprovedBoardCard] = new() { Name = "Fixture Outside" }
                };
                var candidatesSpec = spec with
                {
                    PoolMode = pool,
                    ApproveAllLegal = pool == AgentPoolMode.AllLegal,
                    CanonicalCards = cards,
                    CandidateBoards = [Board(AgentCandidateBoardKind.Maybeboard, BoardCard)],
                    ToolSettings = spec.ToolSettings with { Bracket = bracket }
                };
                return configure?.Invoke(candidatesSpec) ?? candidatesSpec;
            });

    private static AgentCandidateBoard Board(AgentCandidateBoardKind kind, params Guid[] ids) =>
        new() { Kind = kind, CardIds = ids };

    private static Task<CommandResult> InvokeCandidatesAsync(Fixture run, Guid? revision = null) =>
        run.InvokeAsync("", "observe", run.RunId, (revision ?? run.InitialId).ToString("D"), "candidates");

    private static async Task<JsonElement> ObserveCandidatesAsync(Fixture run, Guid? revision = null) =>
        AssertOk(await InvokeCandidatesAsync(run, revision), "observe").GetProperty("data");

    private static Task<object?> ObserveCandidatesDirectAsync(Fixture run,
        Func<AgentRunStore, string, string, AgentObservationSession> session, CancellationToken cancellationToken = default) =>
        new AgentCommandSession(name => name == "MTG_DATA_DIR" ? run.Root : null, TextReader.Null,
            run.Clock, new Probe(), session, unbudgetedCardResolutionServices: null).ObserveAsync(new AgentCommands.Request { RunId = run.RunId, State = run.State },
            "candidates", run.InitialId, null, cancellationToken);

    private static JsonElement[] Sources(JsonElement evidence) =>
        evidence.GetProperty("result").GetProperty("sources").EnumerateArray().ToArray();

    private static JsonElement[] Candidates(JsonElement source) => source.GetProperty("candidates").EnumerateArray().ToArray();

    private static string[] Names(JsonElement source) => Candidates(source).Select(card => Text(card, "cardName")).ToArray();

    private static void AssertNew(JsonElement card, string listHeader)
    {
        Assert.True(card.GetProperty("isNew").GetBoolean());
        Assert.Equal(listHeader, Text(card, "listHeader"));
    }

    private static object[] MainRows() =>
        Enumerable.Range(1, 76).Select(number => Row($"Main {number:D2}", number, 100)).ToArray();

    private static object Row(string name, int? decks = null, int? potential = null, double? lift = null, double? synergy = null) =>
        new { name, inclusion = decks, potential_decks = potential, lift, synergy };

    private static object List(string header, params object[] cardviews) => new { header, cardviews };

    private static string Page(params object[] cardlists) =>
        JsonSerializer.Serialize(new { container = new { json_dict = new { cardlists } } });

    private static HttpResponseMessage Response(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private sealed class CandidateTransport(Func<Uri, CancellationToken, HttpResponseMessage> respond) : HttpMessageHandler
    {
        internal CandidateTransport(string json) : this((_, _) => Response(json))
        {
        }

        internal ConcurrentQueue<Uri> Requests { get; } = new();

        internal ConcurrentQueue<(HttpMethod Method, string Body)> CollectionRequests { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            Requests.Enqueue(uri);
            if (uri.Host == "api.scryfall.com" && request.Content is { } content)
            {
                CollectionRequests.Enqueue((request.Method, await content.ReadAsStringAsync(cancellationToken)));
            }

            return respond(uri, cancellationToken);
        }
    }
}
