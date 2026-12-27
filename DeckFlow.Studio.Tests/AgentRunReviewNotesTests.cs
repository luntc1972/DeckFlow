using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Studio.ViewModels.Agent;

namespace DeckFlow.Studio.Tests;

/// <summary>Checks the copy, conditions and ordering of the initialization review.</summary>
public sealed class AgentRunReviewNotesTests
{
    private const string NoGoals = "This run has no goals. Proposals will not be measured against any goal.";
    private const string PermanentLimits = "You cannot raise the budget or the deadline after initialization. The clock starts when you select Initialize run.";
    private const string NoObservations = "Observations is 0. Goals are not measured.";
    private const string NoProposals = "Proposals is 0. No proposal can be created or imported.";
    private const string NoAcceptedRevisions = "Accepted revisions is 0. No proposal can be accepted.";
    private const string BlockedOperations = "With any limit at 0, observing, card discovery, revision comparison and agent rollback are blocked.";
    private const string BudgetExhausted = "The run will start as Budget exhausted.";
    private const string SpellbookRefused = "Cut Lab, mana base, analysis, comparison, bracket and combo lookup need the Card name permission for both Spellbook and Scryfall. Without both, the agent's requests for them will be refused in this run.";
    private const string ScryfallRefused = "Card discovery needs the Card name or Commander name permission for Scryfall. Without one, the agent's card discovery requests will be refused in this run.";
    private const string ApiNotice = "Initialize may send this deck's card names to the DeckFlow API to find card categories.";

    private static readonly AgentBudget PositiveBudget = new()
    {
        Observations = 1,
        Proposals = 1,
        AcceptedRevisions = 1,
        Duration = TimeSpan.FromMinutes(1)
    };

    private readonly AgentWorkbenchRunSpec _spec = AgentRunSetupWizardTests.SuccessfulDraft().Value!.Spec;

    /// <summary>Checks the notice disappears when the built spec has a goal.</summary>
    [Fact]
    public void GetLines_NoGoals_ShowsNoGoalNotice()
    {
        var specWithGoal = _spec with
        {
            Goals =
            [
                new()
                {
                    Kind = AgentGoalKind.Castability,
                    Unit = AgentGoalUnit.PercentagePoints,
                    Direction = AgentGoalDirection.Increase
                }
            ]
        };
        Assert.Contains(NoGoals, AgentRunReviewNotes.GetLines(_spec, PositiveBudget, false));
        Assert.DoesNotContain(NoGoals, AgentRunReviewNotes.GetLines(specWithGoal, PositiveBudget, false));
        Assert.Equal(new[] { PermanentLimits, SpellbookRefused, ScryfallRefused }, AgentRunReviewNotes.GetLines(specWithGoal, PositiveBudget, false));
    }

    /// <summary>Checks the permanent limits notice with positive and zero counters.</summary>
    [Fact]
    public void GetLines_PositiveOrZeroLimits_AlwaysShowsPermanentLimits()
    {
        Assert.Contains(PermanentLimits, AgentRunReviewNotes.GetLines(_spec, PositiveBudget, false));
        Assert.Contains(PermanentLimits, AgentRunReviewNotes.GetLines(_spec, PositiveBudget with { Observations = 0 }, false));
    }

    /// <summary>Checks the observation notice and catalog gates at zero.</summary>
    [Fact]
    public void GetLines_ZeroObservations_ShowsObservationNoticeAndMatchesCatalog()
    {
        var budget = PositiveBudget with { Observations = 0 };
        Assert.Contains(NoObservations, AgentRunReviewNotes.GetLines(_spec, budget, false));
        Assert.DoesNotContain(NoObservations, AgentRunReviewNotes.GetLines(_spec, PositiveBudget, false));
        AssertCounterGates(budget, AgentWorkbenchOperation.Observe, AgentWorkbenchOperation.Discover,
            AgentWorkbenchOperation.CompareRevisions, AgentWorkbenchOperation.Rollback);
    }

    /// <summary>Checks the proposal notice independently of the pre-call preview gate.</summary>
    [Fact]
    public void GetLines_ZeroProposals_ShowsProposalNotice()
    {
        Assert.Contains(NoProposals, AgentRunReviewNotes.GetLines(_spec, PositiveBudget with { Proposals = 0 }, false));
        Assert.DoesNotContain(NoProposals, AgentRunReviewNotes.GetLines(_spec, PositiveBudget, false));
    }

    /// <summary>Checks the acceptance notice and catalog gates at zero.</summary>
    [Fact]
    public void GetLines_ZeroAcceptedRevisions_ShowsAcceptanceNoticeAndMatchesCatalog()
    {
        var budget = PositiveBudget with { AcceptedRevisions = 0 };
        Assert.Contains(NoAcceptedRevisions, AgentRunReviewNotes.GetLines(_spec, budget, false));
        Assert.DoesNotContain(NoAcceptedRevisions, AgentRunReviewNotes.GetLines(_spec, PositiveBudget, false));
        AssertCounterGates(budget, AgentWorkbenchOperation.Observe, AgentWorkbenchOperation.Discover,
            AgentWorkbenchOperation.CompareRevisions, AgentWorkbenchOperation.Rollback, AgentWorkbenchOperation.Apply);
    }

    /// <summary>Checks each counter independently triggers the shared notice.</summary>
    [Fact]
    public void GetLines_AnySingleZeroLimit_ShowsBlockedOperationsNotice()
    {
        Assert.Contains(BlockedOperations, AgentRunReviewNotes.GetLines(_spec, PositiveBudget with { Observations = 0 }, false));
        Assert.Contains(BlockedOperations, AgentRunReviewNotes.GetLines(_spec, PositiveBudget with { Proposals = 0 }, false));
        Assert.Contains(BlockedOperations, AgentRunReviewNotes.GetLines(_spec, PositiveBudget with { AcceptedRevisions = 0 }, false));
        Assert.DoesNotContain(BlockedOperations, AgentRunReviewNotes.GetLines(_spec, PositiveBudget, false));
    }

    /// <summary>Checks that starting exhausted requires both relevant counters at zero.</summary>
    [Fact]
    public void GetLines_ZeroProposalsAndAcceptedRevisions_ShowsBudgetExhaustedNotice()
    {
        var exhausted = PositiveBudget with
        {
            Proposals = 0,
            AcceptedRevisions = 0
        };
        Assert.Contains(BudgetExhausted, AgentRunReviewNotes.GetLines(_spec, exhausted, false));
        Assert.DoesNotContain(BudgetExhausted, AgentRunReviewNotes.GetLines(_spec, PositiveBudget with { Proposals = 0 }, false));
        Assert.DoesNotContain(BudgetExhausted, AgentRunReviewNotes.GetLines(_spec, PositiveBudget with { AcceptedRevisions = 0 }, false));
    }

    /// <summary>Checks that a missing private folder shows the setup notice.</summary>
    [Fact]
    public void GetLines_PrivateFolderMissing_ShowsSetupNotice()
    {
        var notes = AgentRunReviewNotes.GetLines(_spec, PositiveBudget, false, hasPrivateDir: false);

        var notice = Assert.Single(notes, line => line.Contains("AgentWorkbench:AgentPrivateDir"));
        Assert.Matches(@"(?i)\bset\b", notice);
        Assert.Contains("restart Studio", notice, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("before initializ", notice, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void GetLines_PrivateFolderConfigured_HidesSetupNotice()
    {
        var notes = AgentRunReviewNotes.GetLines(_spec, PositiveBudget, false, hasPrivateDir: true);

        Assert.DoesNotContain(notes, line => line.Contains("AgentWorkbench:AgentPrivateDir"));
    }

    /// <summary>Checks that key file presence controls the API notice.</summary>
    [Fact]
    public void GetLines_KeyFilePresence_ControlsApiNotice()
    {
        Assert.Contains(ApiNotice, AgentRunReviewNotes.GetLines(_spec, PositiveBudget, true));
        Assert.DoesNotContain(ApiNotice, AgentRunReviewNotes.GetLines(_spec, PositiveBudget, false));
    }

    /// <summary>Checks the complete list against the review copy in order.</summary>
    [Fact]
    public void GetLines_NoPermissions_ShowsRefusalNotesBetweenBudgetAndApiNotes()
    {
        string[] expected = [NoGoals, PermanentLimits, NoObservations, NoProposals, NoAcceptedRevisions,
            BlockedOperations, BudgetExhausted, SpellbookRefused, ScryfallRefused, ApiNotice];

        var budget = new AgentBudget { Duration = PositiveBudget.Duration };
        Assert.Equal(expected, AgentRunReviewNotes.GetLines(_spec with { Providers = [] }, budget, true));
    }

    /// <summary>Checks which provider and data grants suppress each refusal notice.</summary>
    [Theory]
    [InlineData(AgentProviderData.CardName, null, true, true)]
    [InlineData(null, AgentProviderData.CardName, true, false)]
    [InlineData(AgentProviderData.CardName, AgentProviderData.CommanderName, true, false)]
    [InlineData(AgentProviderData.CardName, AgentProviderData.CardName, false, false)]
    [InlineData(AgentProviderData.CommanderName, AgentProviderData.CardName, true, false)]
    [InlineData(AgentProviderData.CardName, AgentProviderData.CardId, true, true)]
    public void GetLines_ProviderDataGrants_ShowsOnlyApplicableRefusalNotes(
        AgentProviderData? spellbookData, AgentProviderData? scryfallData, bool spellbookRefused, bool scryfallRefused)
    {
        var providers = new List<AgentProviderPermission>();
        if (spellbookData is { } spellbook)
        {
            providers.Add(new() { Provider = AgentProvider.Spellbook, AllowedData = [spellbook] });
        }

        if (scryfallData is { } scryfall)
        {
            providers.Add(new() { Provider = AgentProvider.Scryfall, AllowedData = [scryfall] });
        }

        var notes = AgentRunReviewNotes.GetLines(_spec with { Providers = providers }, PositiveBudget, false).ToArray();

        Assert.Equal(spellbookRefused, notes.Contains(SpellbookRefused));
        Assert.Equal(scryfallRefused, notes.Contains(ScryfallRefused));
    }

    private static void AssertCounterGates(AgentBudget budget, params AgentWorkbenchOperation[] expected)
    {
        var snapshot = new AgentBudgetSnapshot
        {
            Observations = new() { Exhausted = budget.Observations == 0 },
            Proposals = new() { Exhausted = budget.Proposals == 0 },
            AcceptedRevisions = new() { Exhausted = budget.AcceptedRevisions == 0 }
        };
        var blocked = Enum.GetValues<AgentWorkbenchOperation>().Where(operation =>
            AgentWorkbenchOperationCatalog.IsBlockedByBudget(operation, snapshot, deadlinePassed: false, ownerAuthorized: false));
        Assert.Equal(expected.OrderBy(operation => operation), blocked);
    }
}
