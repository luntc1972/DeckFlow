using Bunit;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Studio.Shared.Agent;
using DeckFlow.Studio.ViewModels.Agent;
using DeckFlow.Web.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;

namespace DeckFlow.Studio.Tests;

public sealed class AvailableCardsEditorTests : BunitContext
{
    private const string Focus = "Blazor._internal.domWrapper.focus";
    private const string Unavailable = "Card search is unavailable. You can still use your side boards and continue.";
    private static readonly CommanderCardChoice Sword = new(Guid.Parse("5f2cf485-f97b-4302-b384-1a603a8a86b7"), "Sword of the Animist");
    private static readonly CommanderCardChoice Other = new(Guid.Parse("67e93b92-f5bc-4a6c-b853-d41f74c1aba3"), "Swiftfoot Boots");

    private readonly ManualAgentTimeProvider _clock = new();
    private readonly FakeCommanderCardFinder _finder = new();
    private readonly AgentRunDraftState _draft = new() { Import = AgentRunSetupWizardTests.SuccessfulDraft() };
    private readonly List<bool> _busy = [];
    private int _changes;
    private Task _save = Task.CompletedTask;

    public AvailableCardsEditorTests()
    {
        Services.AddSingleton<TimeProvider>(_clock);
        Services.AddSingleton<ICommanderCardFinder>(_finder);
        JSInterop.SetupVoid(Focus, _ => true).SetVoidResult();
    }

    private AgentWorkbenchRunSpec Spec => _draft.Import!.Value!.Spec;

    [Fact]
    public async Task Type_OneLetter_NoSearch()
    {
        var editor = Open();
        await Type(editor, " s ");
        await Advance(editor, 300);
        Assert.Equal(0, _finder.Colors.Count);
        Assert.Equal(0, _finder.Suggestions.Count);
        Assert.DoesNotContain("Searching", editor.Markup);
    }

    [Fact]
    public async Task Type_TwoLetters_SearchesOnceAfterWait()
    {
        var editor = Open();
        var first = Type(editor, "sw");
        await Advance(editor, 299);
        Assert.Equal(0, _finder.Colors.Count);
        Assert.Equal(0, _finder.Suggestions.Count);

        var latest = Type(editor, " swo ");
        await Advance(editor, 299);
        Assert.Equal(0, _finder.Colors.Count);
        Assert.Equal(0, _finder.Suggestions.Count);
        await Advance(editor, 1);
        (await _finder.Colors.NextAsync()).Completion.SetResult(["G"]);
        var search = await _finder.Suggestions.NextAsync();
        Assert.Equal("swo", search.Input.Text);
        Assert.Equal(new[] { "G" }, search.Input.Colors);
        Assert.Equal(1, _finder.Suggestions.Count);
        search.Completion.SetResult([]);
        await Task.WhenAll(first, latest);
        Assert.Contains("No cards found.", editor.Markup);
    }

    [Fact]
    public async Task Suggestions_LeaveOutDeckAndAddedCards()
    {
        _draft.AddedCards.Add(new AgentAddedCard(Other.CardId, Other.Name));
        var commander = Spec.Commanders[0].CardId;
        var deckCard = new CommanderCardChoice(Guid.NewGuid(), "Déck card");
        ReplaceSpec(Spec with
        {
            CanonicalCards = new Dictionary<Guid, AgentWorkbenchCardIdentity>(Spec.CanonicalCards)
            {
                [deckCard.CardId] = new() { Name = deckCard.Name }
            },
            InitialDeck = [.. Spec.InitialDeck, new() { CardId = deckCard.CardId, Quantity = 1, Zone = AgentZone.MainDeck }]
        });
        var editor = OpenWithColors();
        await Show(editor,
        [
            Sword, Other, deckCard, new(commander, "Commander"),
            new(Guid.NewGuid(), Other.Name),
            new(Guid.NewGuid(), "Deck card"),
            new(Guid.NewGuid(), Spec.CanonicalCards[commander].Name)
        ]);

        Assert.Equal("Add Sword of the Animist", Assert.Single(editor.FindAll("li button"), button =>
            button.TextContent.StartsWith("Add ", StringComparison.Ordinal)).TextContent);
        Assert.Contains("1 card", editor.Markup);

        await Type(editor, "s");
        Assert.DoesNotContain("Add Sword of the Animist", editor.Markup);
        Assert.DoesNotContain("1 card", editor.Markup);
    }

    [Fact]
    public Task Suggestions_OldResultArrivesLate_Ignored() => AssertStaleSearchAsync(false, false);

    [Fact]
    public Task Suggestions_SameTextAgain_FirstResultIgnored() => AssertStaleSearchAsync(true, false);

    [Fact]
    public Task Suggestions_OldFailureArrivesLate_Ignored() => AssertStaleSearchAsync(false, true);

    private async Task AssertStaleSearchAsync(bool repeatText, bool failOld)
    {
        _finder.IgnoreCancellation = true;
        var editor = OpenWithColors();
        var first = Type(editor, "sw");
        await Advance(editor, 300);
        var stale = await _finder.Suggestions.NextAsync();

        var latest = Type(editor, "swo");
        await Advance(editor, 300);
        var fresh = await _finder.Suggestions.NextAsync();
        if (repeatText)
        {
            var intermediate = latest;
            latest = Type(editor, "sw");
            await Advance(editor, 300);
            var repeated = await _finder.Suggestions.NextAsync();
            fresh.Completion.SetResult([]);
            await intermediate;
            fresh = repeated;
        }

        fresh.Completion.SetResult([Sword]);
        await latest;
        Assert.True(stale.Token.IsCancellationRequested);
        if (failOld)
        {
            stale.Completion.SetException(new HttpRequestException());
        }
        else
        {
            stale.Completion.SetResult([Other]);
        }

        await first;
        Assert.Contains("Add Sword of the Animist", editor.Markup);
        Assert.DoesNotContain("Add Swiftfoot Boots", editor.Markup);
        Assert.DoesNotContain(Unavailable, editor.Markup);
    }

    [Fact]
    public async Task Colors_LookedUpOnce()
    {
        var editor = Open();
        var first = Type(editor, "sw");
        await Advance(editor, 300);
        var colors = await _finder.Colors.NextAsync();
        Assert.Equal(new[] { "Commander" }, colors.Input);

        var latest = Type(editor, "swo");
        await Advance(editor, 300);
        var paste = Paste(editor, "Swiftfoot Boots");
        Assert.Equal(1, _finder.Colors.Count);
        Assert.False(colors.Token.IsCancellationRequested);
        colors.Completion.SetResult(["G"]);

        (await _finder.Suggestions.NextAsync()).Completion.SetResult([Sword]);
        var resolve = await _finder.Resolutions.NextAsync();
        Assert.Equal(new[] { "G" }, resolve.Input.Colors);
        resolve.Completion.SetResult(new([Other], []));
        await Task.WhenAll(first, latest, paste);

        await this.DisposeComponentsOnDispatcherAsync();
        var reopened = Open();
        await Show(reopened, [Sword]);
        Assert.Equal(1, _finder.Colors.Count);
        Assert.Equal(new[] { "G" }, _draft.CommanderColors);
    }

    [Fact]
    public async Task Colors_ImportReplacedDuringLookup_DoesNotStoreColors()
    {
        var editor = Open();
        var search = Type(editor, "sw");
        await Advance(editor, 300);
        var colors = await _finder.Colors.NextAsync();

        // The draft changes before the parent supplies the replacement Spec to the editor.
        ReplaceSpec(Spec with { });
        colors.Completion.SetResult(["G"]);
        (await _finder.Suggestions.NextAsync()).Completion.SetResult([]);
        await search;

        Assert.Null(_draft.CommanderColors);
    }

    [Fact]
    public async Task Colors_FailureThenRetry()
    {
        var editor = Open();
        var first = Type(editor, "sw");
        await Advance(editor, 300);
        (await _finder.Colors.NextAsync()).Completion.SetException(new InvalidOperationException());
        await first;
        Assert.Contains(Unavailable, editor.Markup);
        Assert.Equal(0, _finder.Suggestions.Count);

        var retry = Type(editor, "swo");
        await Advance(editor, 300);
        (await _finder.Colors.NextAsync()).Completion.SetResult([]);
        (await _finder.Suggestions.NextAsync()).Completion.SetResult([Sword]);
        await retry;
        Assert.DoesNotContain(Unavailable, editor.Markup);
        Assert.Contains("Add Sword of the Animist", editor.Markup);
    }

    [Fact]
    public async Task Colors_BlankCommanderName_NoCall()
    {
        ReplaceSpec(Spec with
        {
            CanonicalCards = new Dictionary<Guid, AgentWorkbenchCardIdentity>
            {
                [Spec.Commanders[0].CardId] = new() { Name = " " }
            }
        });
        var editor = Open();
        var search = Type(editor, "sw");
        await Advance(editor, 300);
        Assert.Equal(0, _finder.Colors.Count);
        await search;
        Assert.Contains(Unavailable, editor.Markup);
    }

    [Fact]
    public async Task Choose_AddsAndRemoveDeletes()
    {
        var editor = OpenWithColors();
        await Show(editor, [Sword]);
        Button(editor, $"Add {Sword.Name}").Click();

        Assert.Equal(new AgentAddedCard(Sword.CardId, Sword.Name), Assert.Single(_draft.AddedCards));
        Assert.Equal("", editor.Find("input[type=search]").GetAttribute("value"));
        Assert.DoesNotContain($"Add {Sword.Name}", editor.Markup);
        Assert.Equal(1, _changes);
        Assert.Single(JSInterop.Invocations[Focus]);

        editor.Find($"button[aria-label='Remove {Sword.Name}']").Click();
        Assert.Empty(_draft.AddedCards);
        Assert.Equal(2, _changes);
        Assert.Equal(2, JSInterop.Invocations[Focus].Count);
    }

    [Fact]
    public async Task Choose_SlowSave_KeepsNewText()
    {
        var editor = OpenWithColors();
        await Show(editor, [Sword]);
        var save = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _save = save.Task;
        var choose = Button(editor, $"Add {Sword.Name}").ClickAsync(new MouseEventArgs());
        Task search;
        try
        {
            await editor.InvokeAsync(() => { });
            Assert.Equal(1, _changes);
            Assert.False(choose.IsCompleted);
            Assert.Equal("", editor.Find("input[type=search]").GetAttribute("value"));
            Assert.DoesNotContain("No cards found.", editor.Markup);
            search = Type(editor, "swift");
            await editor.InvokeAsync(() => { });
            Assert.Equal("swift", editor.Find("input[type=search]").GetAttribute("value"));
        }
        finally
        {
            save.SetResult();
        }

        await choose;
        Assert.Equal("swift", editor.Find("input[type=search]").GetAttribute("value"));
        await Advance(editor, 300);
        var suggestion = await _finder.Suggestions.NextAsync();
        Assert.Equal("swift", suggestion.Input.Text);
        suggestion.Completion.SetResult([Other]);
        await search;
        Assert.Equal($"Add {Other.Name}", Button(editor, $"Add {Other.Name}").TextContent.Trim());
    }

    [Fact]
    public async Task Choose_CardOnSideBoard_TicksIt()
    {
        var editor = OpenWithColors();
        var candidate = Spec.CandidateBoards![0].CardIds[0];
        await Show(editor, [new(candidate, Spec.CanonicalCards[candidate].Name)]);
        Button(editor, "Add Candidate").Click();
        Assert.Equal(candidate, Assert.Single(_draft.ApprovedCards));
        Assert.Empty(_draft.AddedCards);
        Assert.Equal(1, _changes);
    }

    [Fact]
    public async Task Paste_OneBadName_AddsRestAndNamesBad()
    {
        var editor = OpenWithColors();
        var paste = Paste(editor, $"1 {Sword.Name}\nMystery\n{Other.Name}");
        var resolve = await _finder.Resolutions.NextAsync();
        Assert.Equal(new[] { Sword.Name, "Mystery", Other.Name }, resolve.Input.Names);
        resolve.Completion.SetResult(new([Sword, Other], [new("Mystery", "Unknown card.")]));
        await paste;
        Assert.Equal(new[] { Sword.CardId, Other.CardId }, _draft.AddedCards.Select(card => card.CardId));
        Assert.Contains("Not added:", editor.Markup);
        Assert.Contains("Mystery: Unknown card.", editor.Markup);
        Assert.Equal(1, _changes);
        Assert.Equal("", editor.Find("textarea").GetAttribute("value") ?? "");
        Assert.Equal(new[] { true, false }, _busy);
    }

    [Fact]
    public async Task Added_ListHasVisibleHeading()
    {
        var editor = OpenWithColors();
        Assert.DoesNotContain(editor.FindAll("h4"), heading => heading.TextContent.Trim() == "Added cards");

        var paste = Paste(editor, $"{Sword.Name}\nMystery");
        (await _finder.Resolutions.NextAsync()).Completion.SetResult(new([Sword], [new("Mystery", "Unknown card.")]));
        await paste;

        var heading = Assert.Single(editor.FindAll("h4"), element => element.TextContent.Trim() == "Added cards");
        var rejections = heading.PreviousElementSibling;
        Assert.Equal("Not added:", rejections?.QuerySelector("p")?.TextContent.Trim());
        Assert.Contains("Mystery: Unknown card.", rejections?.TextContent ?? "");

        Assert.False(string.IsNullOrEmpty(heading.Id));
        var list = editor.Find($"ul[aria-labelledby='{heading.Id}']");
        Assert.True(heading.NextElementSibling?.Matches($"ul[aria-labelledby='{heading.Id}']") is true);
        Assert.Equal($"Remove {Sword.Name}", list.QuerySelector("button")?.GetAttribute("aria-label"));
    }

    [Fact]
    public async Task Paste_CardInDeck_ListedAsNotAdded()
    {
        var editor = OpenWithColors();
        var paste = Paste(editor, "Commander");
        (await _finder.Resolutions.NextAsync()).Completion.SetResult(new([new(Spec.Commanders[0].CardId, "Commander")], []));
        await paste;
        Assert.Contains("Commander: Already in the deck.", editor.Markup);
        Assert.Empty(_draft.AddedCards);
        Assert.Equal(0, _changes);
    }

    [Fact]
    public async Task Paste_OverLimit_FillsTo250AndShowsMessage()
    {
        var editor = OpenWithColors();
        var board = Spec.CandidateBoards![0];
        var candidate = board.CardIds[0];
        CommanderCardChoice[] choices =
            [..Enumerable.Range(1, 250).Select(index => new CommanderCardChoice(Guid.NewGuid(), $"Card {index}")),
                new(candidate, Spec.CanonicalCards[candidate].Name)];
        var paste = Paste(editor, string.Join('\n', choices.Select(card => card.Name)));
        (await _finder.Resolutions.NextAsync()).Completion.SetResult(new(choices, []));
        await paste;
        Assert.Equal(250, _draft.AddedCards.Count + board.CardIds.Count);
        Assert.Equal(choices.Take(248).Select(card => card.CardId), _draft.AddedCards.Select(card => card.CardId));
        Assert.Equal(candidate, Assert.Single(_draft.ApprovedCards));
        Assert.Contains("The list is full. A run can hold 250 side-board and added cards.", editor.Markup);
        Assert.Equal(1, _changes);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Add_AfterRejectedAndFullPaste_ReplacesMessages(bool choose)
    {
        var editor = OpenWithColors();
        var choices = Enumerable.Range(1, 250)
            .Select(index => new CommanderCardChoice(Guid.NewGuid(), $"Card {index}")).ToArray();
        var paste = Paste(editor, string.Join('\n', choices.Select(card => card.Name).Append("Mystery")));
        (await _finder.Resolutions.NextAsync()).Completion.SetResult(
            new(choices, [new("Mystery", "No match.")]));
        await paste;
        Assert.Contains("Not added:", editor.Markup);
        Assert.Contains("Mystery", editor.Markup);
        Assert.Contains(AvailableCardsEditor.FullListMessage, editor.Markup);

        // Make room without invoking RemoveAsync, which clears the messages itself.
        _draft.AddedCards.RemoveAt(0);
        if (choose)
        {
            await Show(editor, [Sword]);
            await Button(editor, $"Add {Sword.Name}").ClickAsync(new MouseEventArgs());
        }
        else
        {
            paste = Paste(editor, Sword.Name);
            (await _finder.Resolutions.NextAsync()).Completion.SetResult(new([Sword], []));
            await paste;
        }

        Assert.Contains(_draft.AddedCards, card => card.CardId == Sword.CardId);
        Assert.DoesNotContain("Not added:", editor.Markup);
        Assert.DoesNotContain("Mystery", editor.Markup);
        Assert.DoesNotContain(AvailableCardsEditor.FullListMessage, editor.Markup);
    }

    [Fact]
    public async Task Paste_AfterFailedSearch_ClearsUnavailableMessage()
    {
        var editor = OpenWithColors();
        var search = Type(editor, "sw");
        await Advance(editor, 300);
        (await _finder.Suggestions.NextAsync()).Completion.SetException(new HttpRequestException());
        await search;
        Assert.Contains(Unavailable, editor.Markup);

        var paste = Paste(editor, Sword.Name);
        (await _finder.Resolutions.NextAsync()).Completion.SetResult(new([Sword], []));
        await paste;

        Assert.Equal(Sword.CardId, Assert.Single(_draft.AddedCards).CardId);
        Assert.DoesNotContain(Unavailable, editor.Markup);
    }

    [Fact]
    public async Task Remove_AfterFullMessage_ClearsIt()
    {
        var editor = OpenWithColors();
        var choices = Enumerable.Range(1, 250)
            .Select(index => new CommanderCardChoice(Guid.NewGuid(), $"Card {index}")).ToArray();
        var paste = Paste(editor, string.Join('\n', choices.Select(card => card.Name)));
        (await _finder.Resolutions.NextAsync()).Completion.SetResult(new(choices, []));
        await paste;
        Assert.Contains("The list is full.", editor.Markup);

        editor.Find($"button[aria-label='Remove {choices[0].Name}']").Click();

        Assert.DoesNotContain("The list is full.", editor.Markup);
    }

    [Fact]
    public async Task Paste_Failure_KeepsTextAndClearsBusy()
    {
        var editor = OpenWithColors();
        var paste = Paste(editor, Sword.Name);
        (await _finder.Resolutions.NextAsync()).Completion.SetException(new HttpRequestException());
        await paste;
        Assert.Equal(Sword.Name, editor.Find("textarea").GetAttribute("value"));
        Assert.Equal(new[] { true, false }, _busy);
        Assert.Equal(0, _changes);
        Assert.Contains(Unavailable, editor.Markup);
    }

    [Fact]
    public async Task Paste_UnknownCommanderColors_KeepsTextAndClearsBusy()
    {
        var editor = Open();
        var paste = Paste(editor, Sword.Name);
        (await _finder.Colors.NextAsync()).Completion.SetException(new HttpRequestException());
        await paste.WaitAsync(TimeSpan.FromSeconds(3));

        Assert.Equal(Sword.Name, editor.Find("textarea").GetAttribute("value"));
        Assert.Contains(Unavailable, editor.Markup);
        Assert.Equal(new[] { true, false }, _busy);
        Assert.Equal(0, _finder.Resolutions.Count);
    }

    [Fact]
    public async Task Finder_Unavailable_ShowsMessage()
    {
        _draft.AddedCards.Add(new(Other.CardId, Other.Name));
        var editor = OpenWithColors();
        var search = Type(editor, "sw");
        await Advance(editor, 300);
        (await _finder.Suggestions.NextAsync()).Completion.SetException(new HttpRequestException());
        await search;
        Assert.Contains(Unavailable, editor.Markup);
        Assert.Equal(Other.CardId, Assert.Single(_draft.AddedCards).CardId);

        await Show(editor, [Sword]);
        Assert.DoesNotContain(Unavailable, editor.Markup);
    }

    [Fact]
    public async Task Dispose_CancelsPending()
    {
        _finder.IgnoreCancellation = true;
        var editor = OpenWithColors();
        var search = Type(editor, "sw");
        await Advance(editor, 300);
        var suggestion = await _finder.Suggestions.NextAsync();
        var paste = Paste(editor, Sword.Name);
        var resolve = await _finder.Resolutions.NextAsync();
        await this.DisposeComponentsOnDispatcherAsync();

        Assert.True(suggestion.Token.IsCancellationRequested);
        Assert.True(resolve.Token.IsCancellationRequested);
        resolve.Completion.SetResult(new([Sword], []));
        suggestion.Completion.SetResult([Sword]);
        await Task.WhenAll(search, paste);
        Assert.Empty(_draft.AddedCards);
        Assert.Equal(0, _changes);
        Assert.Equal(new[] { true, false }, _busy);
    }

    private void ReplaceSpec(AgentWorkbenchRunSpec spec) =>
        _draft.Import = _draft.Import! with { Value = _draft.Import!.Value! with { Spec = spec } };

    private IRenderedComponent<AvailableCardsEditor> Open() => Render<AvailableCardsEditor>(parameters => parameters
        .Add(component => component.Spec, Spec)
        .Add(component => component.Draft, _draft)
        .Add(component => component.OnChanged, async () =>
        {
            _changes++;
            await _save;
        })
        .Add(component => component.OnBusyChanged, _busy.Add));

    private IRenderedComponent<AvailableCardsEditor> OpenWithColors()
    {
        _draft.CommanderColors = [];
        return Open();
    }

    private async Task Show(IRenderedComponent<AvailableCardsEditor> editor, IReadOnlyList<CommanderCardChoice> choices)
    {
        var search = Type(editor, "sw");
        await Advance(editor, 300);
        (await _finder.Suggestions.NextAsync()).Completion.SetResult(choices);
        await search;
    }

    private Task Advance(IRenderedComponent<AvailableCardsEditor> editor, int milliseconds) =>
        editor.InvokeAsync(() => _clock.Advance(TimeSpan.FromMilliseconds(milliseconds)));

    private static Task Type(IRenderedComponent<AvailableCardsEditor> editor, string text) =>
        editor.Find("input[type=search]").TriggerEventAsync("oninput", new ChangeEventArgs { Value = text });

    private static Task Paste(IRenderedComponent<AvailableCardsEditor> editor, string text)
    {
        editor.Find("textarea").Input(text);
        return Button(editor, "Add list").ClickAsync(new MouseEventArgs());
    }

    private static AngleSharp.Dom.IElement Button(IRenderedComponent<AvailableCardsEditor> editor, string label) =>
        editor.FindAll("button").Single(button => button.TextContent.Trim() == label);
}
