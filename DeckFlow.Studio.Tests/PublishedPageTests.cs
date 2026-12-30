using Bunit;
using DeckFlow.Studio.Pages;
using DeckFlow.Studio.Services;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;

namespace DeckFlow.Studio.Tests;

[Collection("PublishedPageSerial")]
public sealed class PublishedPageTests : BunitContext
{
    /// <summary>Verifies that Unpublish is disabled during the body read and enabled when it completes.</summary>
    [Fact]
    public Task Select_BodyStillLoading_DisablesMoveButtons() =>
        AssertPendingBodyBlocksMoveAsync(PublishedArea.Published, "Unpublish");

    /// <summary>Verifies that Restore is disabled during the body read and enabled when it completes.</summary>
    [Fact]
    public Task Select_BodyStillLoadingInUnpublishedArea_DisablesRestore() =>
        AssertPendingBodyBlocksMoveAsync(PublishedArea.Unpublished, "Restore");

    /// <summary>Verifies that a queued Restore click cannot move an artifact during a body read.</summary>
    [Fact]
    public Task Move_BodyStillLoading_DoesNotMove() =>
        AssertPendingBodyBlocksMoveAsync(PublishedArea.Unpublished, "Restore", dispatchMove: true);

    private async Task AssertPendingBodyBlocksMoveAsync(PublishedArea area, string moveLabel, bool dispatchMove = false)
    {
        const string notes = "---\ntitle: Artifact A\nsource: Creator\n---\nNotes";
        var root = Directory.CreateTempSubdirectory();
        var read = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            var folder = Directory.CreateDirectory(Path.Combine(root.FullName, PublishedArtifactPaths.AreaName(area), "creator"));
            var artifact = Path.Combine(folder.FullName, "a.md");
            await File.WriteAllTextAsync(artifact, notes);
            var cut = RenderWithReader(root.FullName, (_, _) => read.Task);

            // Why: The page opens in Published even when only the Unpublished area has artifacts.
            if (area == PublishedArea.Unpublished)
            {
                cut.WaitForAssertion(() => Assert.Contains("Unpublished (1)", cut.Markup));
                await ClickAsync("Unpublished (1)");
            }

            cut.WaitForAssertion(() => Assert.Single(cut.FindAll(".list-group-item button")));
            var selection = cut.Find(".list-group-item button").TriggerEventAsync("onclick", new MouseEventArgs());
            try
            {
                cut.WaitForAssertion(() => Assert.True(MoveButton().HasAttribute("disabled")));

                // Why: bUnit dispatches the disabled button's handler, simulating a queued click.
                if (dispatchMove)
                {
                    await MoveButton().TriggerEventAsync("onclick", new MouseEventArgs());
                    Assert.True(File.Exists(artifact));
                    Assert.False(File.Exists(Path.Combine(root.FullName, "content-kb", "creator", "a.md")));
                }
            }
            finally
            {
                read.SetResult(notes);
                await selection;
            }

            cut.WaitForAssertion(() =>
            {
                Assert.Contains("Notes", cut.Find(".published-body").TextContent);
                Assert.False(MoveButton().HasAttribute("disabled"));
            });

            AngleSharp.Dom.IElement MoveButton() =>
                cut.FindAll("button").Single(button => button.TextContent.Trim() == moveLabel);

            Task ClickAsync(string label) => cut.InvokeAsync(() =>
                cut.FindAll("button").Single(button => button.TextContent.Trim() == label).Click());
        }
        finally
        {
            read.TrySetResult(notes);
            root.Delete(true);
        }
    }

    /// <summary>Verifies that a cancelled body read releases the move button for the selected artifact.</summary>
    [Fact]
    public async Task Select_BodyReadCancelled_EnablesMoveAgain()
    {
        const string notes = "---\ntitle: Artifact A\nsource: Creator\n---\nNotes";
        var root = Directory.CreateTempSubdirectory();
        var read = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            var folder = Directory.CreateDirectory(Path.Combine(root.FullName, "content-kb", "creator"));
            await File.WriteAllTextAsync(Path.Combine(folder.FullName, "a.md"), notes);
            var cut = RenderWithReader(root.FullName, (_, _) => read.Task);
            cut.WaitForAssertion(() => Assert.Single(cut.FindAll(".list-group-item button")));

            var selection = cut.Find(".list-group-item button").TriggerEventAsync("onclick", new MouseEventArgs());
            try
            {
                cut.WaitForAssertion(() => Assert.True(MoveButton().HasAttribute("disabled")));
            }
            finally
            {
                read.SetCanceled();
                await selection;
            }

            cut.WaitForAssertion(() => Assert.False(MoveButton().HasAttribute("disabled")));

            AngleSharp.Dom.IElement MoveButton() =>
                cut.FindAll("button").Single(button => button.TextContent.Trim() == "Unpublish");
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>Verifies that a pending body read only blocks moving that artifact.</summary>
    [Fact]
    public async Task Select_OtherArtifactWhileFirstStillReads_KeepsOtherMovable()
    {
        const string firstNotes = "---\ntitle: Artifact A\nsource: Creator\n---\nFirst notes";
        const string secondNotes = "---\ntitle: Artifact B\nsource: Creator\n---\nOther notes";
        var root = Directory.CreateTempSubdirectory();
        var firstRead = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            var folder = Directory.CreateDirectory(Path.Combine(root.FullName, "content-kb", "creator"));
            await File.WriteAllTextAsync(Path.Combine(folder.FullName, "a.md"), firstNotes);
            await File.WriteAllTextAsync(Path.Combine(folder.FullName, "b.md"), secondNotes);
            var cut = RenderWithReader(root.FullName, (path, _) =>
                Path.GetFileName(path) == "a.md" ? firstRead.Task : Task.FromResult(secondNotes));
            cut.WaitForAssertion(() => Assert.Equal(2, cut.FindAll(".list-group-item button").Count));

            var firstSelection = Button("Artifact A").TriggerEventAsync("onclick", new MouseEventArgs());
            try
            {
                cut.WaitForAssertion(() => Assert.True(Button("Unpublish").HasAttribute("disabled")));

                await Button("Artifact B").TriggerEventAsync("onclick", new MouseEventArgs());

                Assert.False(firstSelection.IsCompleted);
                Assert.Contains("Other notes", cut.Find(".published-body").TextContent);
                Assert.False(Button("Unpublish").HasAttribute("disabled"));
            }
            finally
            {
                firstRead.SetResult(firstNotes);
                await firstSelection;
            }

            AngleSharp.Dom.IElement Button(string label) =>
                cut.FindAll("button").Single(button => button.TextContent.Trim() == label);
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>Verifies that a pending prompt read blocks confirmation even after returning to Notes.</summary>
    [Fact]
    public async Task Prompt_StillLoadingAfterReturningToNotes_DisablesConfirmUnpublish()
    {
        const string notes = "---\ntitle: Artifact A\nsource: Creator\n---\nNotes";
        var root = Directory.CreateTempSubdirectory();
        var read = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            var folder = Directory.CreateDirectory(Path.Combine(root.FullName, "content-kb", "creator"));
            await File.WriteAllTextAsync(Path.Combine(folder.FullName, "a.md"), notes);
            var reads = 0;
            // Why: Let the body render before holding the prompt's read of the same artifact.
            var cut = RenderWithReader(root.FullName, (_, _) => ++reads == 1 ? Task.FromResult(notes) : read.Task);
            cut.WaitForAssertion(() => Assert.Single(cut.FindAll(".list-group-item button")));
            await Button("Artifact A").TriggerEventAsync("onclick", new MouseEventArgs());
            cut.WaitForAssertion(() => Assert.Contains("Notes", cut.Find(".published-body").TextContent));
            await Button("Unpublish").TriggerEventAsync("onclick", new MouseEventArgs());

            var prompt = Button("Prompt").TriggerEventAsync("onclick", new MouseEventArgs());
            try
            {
                cut.WaitForAssertion(() =>
                {
                    Assert.Contains("Loading prompt", cut.Markup);
                    Assert.True(Button("Confirm unpublish").HasAttribute("disabled"));
                });
                await Button("Notes").TriggerEventAsync("onclick", new MouseEventArgs());
                cut.WaitForAssertion(() =>
                {
                    Assert.Contains("Notes", cut.Find(".published-body").TextContent);
                    Assert.True(Button("Confirm unpublish").HasAttribute("disabled"));
                });
            }
            finally
            {
                read.SetResult(notes);
                await prompt;
            }

            cut.WaitForAssertion(() => Assert.False(Button("Confirm unpublish").HasAttribute("disabled")));

            AngleSharp.Dom.IElement Button(string label) =>
                cut.FindAll("button").Single(button => button.TextContent.Trim() == label);
        }
        finally
        {
            read.TrySetResult(notes);
            root.Delete(true);
        }
    }

    /// <summary>Verifies that selecting an artifact twice blocks moving it until both reads finish.</summary>
    [Fact]
    public Task Select_SameArtifactTwice_KeepsMoveDisabledUntilLastReadCompletes() =>
        AssertOverlappingBodyReadsBlockMoveAsync("Artifact A", "Artifact A");

    /// <summary>Verifies that reselecting an artifact keeps its move button disabled while its earlier read is pending.</summary>
    [Fact]
    public Task Select_ReturnToArtifactWhileFirstReadOpen_KeepsMoveDisabled() =>
        AssertOverlappingBodyReadsBlockMoveAsync("Artifact A", "Artifact B", "Artifact A");

    private async Task AssertOverlappingBodyReadsBlockMoveAsync(params string[] titles)
    {
        const string notes = "---\ntitle: Artifact A\nsource: Creator\n---\nNotes";
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var folder = Directory.CreateDirectory(Path.Combine(root.FullName, "content-kb", "creator"));
            await File.WriteAllTextAsync(Path.Combine(folder.FullName, "a.md"), notes);
            if (titles.Contains("Artifact B"))
            {
                await File.WriteAllTextAsync(Path.Combine(folder.FullName, "b.md"),
                    "---\ntitle: Artifact B\nsource: Creator\n---\nOther notes");
            }

            var reads = titles.Select(_ => new TaskCompletionSource<string>(
                TaskCreationOptions.RunContinuationsAsynchronously)).ToArray();
            var readsStarted = 0;
            var cut = RenderWithReader(root.FullName, (_, _) => reads[readsStarted++].Task);
            cut.WaitForAssertion(() => Assert.Equal(titles.Distinct().Count(), cut.FindAll(".list-group-item button").Count));

            var selections = new List<Task>();
            try
            {
                foreach (var title in titles)
                {
                    selections.Add(Button(title).TriggerEventAsync("onclick", new MouseEventArgs()));
                    cut.WaitForAssertion(() => Assert.Equal(selections.Count, readsStarted));
                }

                for (var index = 0; index < reads.Length - 1; index++)
                {
                    reads[index].SetResult("Earlier notes");
                    await selections[index];
                }

                Assert.True(Button("Unpublish").HasAttribute("disabled"));

                reads[^1].SetResult(notes);
                await selections[^1];
                cut.WaitForAssertion(() =>
                {
                    Assert.Contains("Notes", cut.Find(".published-body").TextContent);
                    Assert.False(Button("Unpublish").HasAttribute("disabled"));
                });
            }
            finally
            {
                foreach (var read in reads)
                {
                    read.TrySetResult(notes);
                }

                await Task.WhenAll(selections);
            }

            AngleSharp.Dom.IElement Button(string label) =>
                cut.FindAll("button").Single(button => button.TextContent.Trim() == label);
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>Verifies that a pending prompt read still blocks moving the artifact after refresh and reselection.</summary>
    [Fact]
    public async Task Refresh_PromptReadStillOpen_KeepsMoveDisabledAfterReselect()
    {
        const string notes = "---\ntitle: Artifact A\nsource: Creator\n---\nNotes";
        var root = Directory.CreateTempSubdirectory();
        var read = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            var folder = Directory.CreateDirectory(Path.Combine(root.FullName, "content-kb", "creator"));
            await File.WriteAllTextAsync(Path.Combine(folder.FullName, "a.md"), notes);
            var reads = 0;
            var cut = RenderWithReader(root.FullName, (_, _) => ++reads == 2 ? read.Task : Task.FromResult(notes));
            cut.WaitForAssertion(() => Assert.Single(cut.FindAll(".list-group-item button")));
            await Button("Artifact A").TriggerEventAsync("onclick", new MouseEventArgs());

            var prompt = Button("Prompt").TriggerEventAsync("onclick", new MouseEventArgs());
            try
            {
                cut.WaitForAssertion(() => Assert.Contains("Loading prompt", cut.Markup));
                await Button("Refresh").TriggerEventAsync("onclick", new MouseEventArgs());
                await Button("Artifact A").TriggerEventAsync("onclick", new MouseEventArgs());
                cut.WaitForAssertion(() => Assert.Contains("Notes", cut.Find(".published-body").TextContent));
                Assert.True(Button("Unpublish").HasAttribute("disabled"));
            }
            finally
            {
                read.SetResult(notes);
                await prompt;
            }

            cut.WaitForAssertion(() => Assert.False(Button("Unpublish").HasAttribute("disabled")));

            AngleSharp.Dom.IElement Button(string label) =>
                cut.FindAll("button").Single(button => button.TextContent.Trim() == label);
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>Verifies that a queued move click cannot move an artifact while its prompt is loading.</summary>
    [Fact]
    public async Task Move_PromptStillLoading_DoesNotMove()
    {
        const string notes = "---\ntitle: Artifact A\nsource: Creator\n---\nNotes";
        var root = Directory.CreateTempSubdirectory();
        var read = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            var folder = Directory.CreateDirectory(Path.Combine(root.FullName, "content-kb", "creator"));
            var artifact = Path.Combine(folder.FullName, "a.md");
            await File.WriteAllTextAsync(artifact, notes);
            var reads = 0;
            var cut = RenderWithReader(root.FullName, (_, _) => ++reads == 1 ? Task.FromResult(notes) : read.Task);
            cut.WaitForAssertion(() => Assert.Single(cut.FindAll(".list-group-item button")));
            await Button("Artifact A").TriggerEventAsync("onclick", new MouseEventArgs());
            cut.WaitForAssertion(() => Assert.Contains("Notes", cut.Find(".published-body").TextContent));
            await Button("Unpublish").TriggerEventAsync("onclick", new MouseEventArgs());

            var prompt = Button("Prompt").TriggerEventAsync("onclick", new MouseEventArgs());
            try
            {
                cut.WaitForAssertion(() => Assert.Contains("Loading prompt", cut.Markup));

                // bUnit dispatches the disabled button's handler, simulating a queued click.
                await Button("Confirm unpublish").TriggerEventAsync("onclick", new MouseEventArgs());
                Assert.True(File.Exists(artifact));
                Assert.False(File.Exists(Path.Combine(root.FullName, "unpublished", "creator", "a.md")));
            }
            finally
            {
                read.SetResult(notes);
                await prompt;
            }

            AngleSharp.Dom.IElement Button(string label) =>
                cut.FindAll("button").Single(button => button.TextContent.Trim() == label);
        }
        finally
        {
            root.Delete(true);
        }
    }

    private IRenderedComponent<Published> RenderWithReader(string root, Func<string, CancellationToken, Task<string>> readText)
    {
        Services.AddSingleton<IPrivateKbRootProvider>(new StudioPrivateKbRootProvider(null, root));
        Services.AddSingleton<PublishedArtifactCatalog>(provider =>
            new PublishedArtifactCatalog(provider.GetRequiredService<IPrivateKbRootProvider>(), readText));
        Services.AddSingleton<PublishedArtifactMover>();
        JSInterop.SetupVoid("studioScroll.intoViewIfHidden", _ => true).SetVoidResult();
        return Render<Published>();
    }

    [Fact]
    public async Task Published_UnpublishConfirmationAndRestore_UpdateBothViews()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var folder = Directory.CreateDirectory(Path.Combine(root.FullName, "content-kb", "creator"));
            await File.WriteAllTextAsync(Path.Combine(folder.FullName, "a.md"), "---\ntitle: Artifact A\nsource: Creator\n---\nNotes");
            Services.AddSingleton<IPrivateKbRootProvider>(new StudioPrivateKbRootProvider(null, root.FullName));
            Services.AddSingleton<PublishedArtifactCatalog>();
            Services.AddSingleton<PublishedArtifactMover>();
            JSInterop.SetupVoid("studioScroll.intoViewIfHidden", _ => true).SetVoidResult();
            var cut = Render<Published>();
            cut.WaitForAssertion(() => Assert.Contains("Published (1)", cut.Markup));
            async Task ClickAsync(string label) => await cut.InvokeAsync(() =>
                cut.FindAll("button").Single(button => button.TextContent.Trim() == label).Click());

            await ClickAsync("Unpublished (0)");
            cut.WaitForAssertion(() => Assert.Contains("No unpublished artifacts yet.", cut.Markup));
            await ClickAsync("Published (1)");
            cut.WaitForAssertion(() => Assert.Single(cut.FindAll(".list-group-item button")));
            await ClickAsync("Artifact A");
            cut.WaitForAssertion(() => Assert.Contains("Notes", cut.Find(".published-body").TextContent));
            await ClickAsync("Unpublish");
            Assert.True(File.Exists(Path.Combine(folder.FullName, "a.md")));
            await ClickAsync("Cancel");
            Assert.DoesNotContain(cut.FindAll("button"), button => button.TextContent.Trim() == "Confirm unpublish");
            await ClickAsync("Unpublish");
            await ClickAsync("Confirm unpublish");
            cut.WaitForAssertion(() =>
            {
                Assert.Contains("Published (0)", cut.Markup);
                Assert.Contains("Unpublished (1)", cut.Markup);
                Assert.Empty(cut.FindAll(".list-group-item"));
                Assert.Contains("Artifact A was unpublished.", cut.Find(".alert-success").TextContent);
            });
            Assert.Empty(cut.FindAll(".published-detail-title"));
            await ClickAsync("Unpublished (1)");
            cut.WaitForAssertion(() => Assert.Single(cut.FindAll(".list-group-item button")));
            await ClickAsync("Artifact A");
            cut.WaitForAssertion(() => Assert.Contains("Notes", cut.Find(".published-body").TextContent));
            await ClickAsync("Restore");
            cut.WaitForAssertion(() =>
            {
                Assert.Contains("Published (1)", cut.Markup);
                Assert.Contains("Unpublished (0)", cut.Markup);
                Assert.Contains("Artifact A was restored.", cut.Find(".alert-success").TextContent);
                Assert.Empty(cut.FindAll(".list-group-item"));
            });
            await cut.InvokeAsync(() => cut.Find("button[aria-label='Dismiss']").Click());
            Assert.Empty(cut.FindAll(".alert-success"));
            await ClickAsync("Published (1)");
            cut.WaitForAssertion(() => Assert.Single(cut.FindAll(".list-group-item button")));
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public async Task Published_Selection_RendersDetailPaneAndRequestsScrollOncePerClick()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var published = Directory.CreateDirectory(Path.Combine(root.FullName, "content-kb", "creator"));
            await File.WriteAllTextAsync(Path.Combine(published.FullName, "a.md"), "---\ntitle: Artifact A\n---\nNotes");
            Services.AddSingleton<IPrivateKbRootProvider>(new StudioPrivateKbRootProvider(null, root.FullName));
            Services.AddSingleton<PublishedArtifactCatalog>();
            Services.AddSingleton<PublishedArtifactMover>();
            const string scrollIdentifier = "studioScroll.intoViewIfHidden";
            JSInterop.SetupVoid(scrollIdentifier, _ => true).SetVoidResult();

            var cut = Render<Published>();
            cut.WaitForAssertion(() => Assert.Single(cut.FindAll(".list-group-item button")));
            Assert.Empty(cut.FindAll(".published-detail-pane"));
            Assert.Empty(JSInterop.Invocations[scrollIdentifier]);

            await cut.InvokeAsync(() => cut.Find(".list-group-item button").Click());
            cut.WaitForAssertion(() =>
            {
                Assert.Equal("Artifact A", cut.Find(".published-detail-pane h3").TextContent);
                Assert.Single(JSInterop.Invocations[scrollIdentifier]);
            });

            cut.WaitForAssertion(() => Assert.Contains("Notes", cut.Find(".published-body").TextContent));
            await cut.InvokeAsync(() => cut.Find(".list-group-item button").Click());
            cut.WaitForAssertion(() => Assert.Equal(2, JSInterop.Invocations[scrollIdentifier].Count));
            cut.WaitForAssertion(() => Assert.Contains("Notes", cut.Find(".published-body").TextContent));
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public async Task Published_MoveCollision_ShowsDangerAndKeepsSelection()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var published = Directory.CreateDirectory(Path.Combine(root.FullName, "content-kb", "creator"));
            var unpublished = Directory.CreateDirectory(Path.Combine(root.FullName, "unpublished", "creator"));
            await File.WriteAllTextAsync(Path.Combine(published.FullName, "a.md"), "---\ntitle: Artifact A\n---\nNotes");
            await File.WriteAllTextAsync(Path.Combine(unpublished.FullName, "a.prompt.md"), "existing");
            Services.AddSingleton<IPrivateKbRootProvider>(new StudioPrivateKbRootProvider(null, root.FullName));
            Services.AddSingleton<PublishedArtifactCatalog>();
            Services.AddSingleton<PublishedArtifactMover>();
            var cut = Render<Published>();
            cut.WaitForAssertion(() => Assert.Single(cut.FindAll(".list-group-item button")));
            JSInterop.SetupVoid("studioScroll.intoViewIfHidden", _ => true).SetVoidResult();
            await cut.InvokeAsync(() => cut.Find(".list-group-item button").Click());
            cut.WaitForAssertion(() => Assert.Contains("Notes", cut.Find(".published-body").TextContent));
            await cut.InvokeAsync(() => cut.FindAll("button").Single(button => button.TextContent.Trim() == "Unpublish").Click());
            await cut.InvokeAsync(() => cut.FindAll("button").Single(button => button.TextContent.Trim() == "Confirm unpublish").Click());
            cut.WaitForAssertion(() => Assert.Contains("already exists", cut.Find(".alert-danger").TextContent));
            Assert.Equal("Artifact A", cut.Find(".published-detail-title").TextContent);
            Assert.True(File.Exists(Path.Combine(published.FullName, "a.md")));
            Assert.Equal("existing", await File.ReadAllTextAsync(Path.Combine(unpublished.FullName, "a.prompt.md")));
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public void Published_MissingRoot_RendersConfigurationGuidance()
    {
        Services.AddSingleton<IPrivateKbRootProvider>(new StudioPrivateKbRootProvider(null, null));
        Services.AddSingleton<PublishedArtifactCatalog>();
        Services.AddSingleton<PublishedArtifactMover>();

        var cut = Render<Published>();

        cut.WaitForAssertion(() =>
        {
            Assert.Contains("DECKFLOW_KB_ROOT", cut.Markup);
            Assert.Contains("content-kb", cut.Markup);
        });
    }

    [Fact]
    public async Task Published_FiltersShowLiveCountsAndClearRestoresCatalog()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var folder = Directory.CreateDirectory(Path.Combine(root.FullName, "content-kb", "creator"));
            await File.WriteAllTextAsync(Path.Combine(folder.FullName, "a.md"), """
                ---
                source: Creator
                title: Artifact A
                url: https://example.com/a
                video_id: video-a
                tags:
                  archetype: ["Aggro", "Control"]
                  bracket: ["Battlecruiser"]
                ---
                ## Summary
                Alpha clip
                """);
            await File.WriteAllTextAsync(Path.Combine(folder.FullName, "b.md"), """
                ---
                source: Creator
                title: Artifact B
                tags:
                  archetype: ["Aggro"]
                  bracket: ["Clash"]
                ---
                Beta clip
                """);
            Services.AddSingleton<IPrivateKbRootProvider>(new StudioPrivateKbRootProvider(null, root.FullName));
            Services.AddSingleton<PublishedArtifactCatalog>();
            Services.AddSingleton<PublishedArtifactMover>();
            var cut = Render<Published>();
            cut.WaitForAssertion(() => Assert.Contains("2 of 2 artifacts", cut.Markup));

            Assert.Equal("Search published artifacts", cut.Find("label[for='published-search']").TextContent);
            Assert.Equal("Search title, creator, summary, clips", cut.Find("#published-search").GetAttribute("placeholder"));
            Assert.Contains("Select an artifact to read it.", cut.Markup);
            Assert.DoesNotContain(cut.FindAll("button"), button => button.TextContent == "Clear filters");
            var source = cut.Find("a[href='https://example.com/a']");
            Assert.Equal("video-a", source.TextContent);
            Assert.Equal("_blank", source.GetAttribute("target"));
            Assert.Equal("noopener noreferrer", source.GetAttribute("rel"));
            Assert.DoesNotContain("Original source", cut.Markup);

            await cut.InvokeAsync(() => Chip("Control").Click());
            await cut.InvokeAsync(() => Chip("Aggro").Click());
            Assert.Contains("1 of 2 artifacts", cut.Markup);
            Assert.Equal("true", Chip("Control").GetAttribute("aria-pressed"));
            Assert.Contains("✓", Chip("Control").TextContent);
            Assert.True(Chip("Clash").HasAttribute("disabled"));
            Assert.Contains("(0)", Chip("Clash").TextContent);
            Assert.Contains("all must match", cut.Find(".published-filter-summary").TextContent);

            JSInterop.SetupVoid("studioScroll.intoViewIfHidden", _ => true).SetVoidResult();
            await cut.InvokeAsync(() => cut.Find(".list-group-item button").Click());
            cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll(".published-body h2")));
            Assert.Equal("Artifact A", cut.Find("h3.published-detail-title").TextContent);
            Assert.Single(cut.FindAll(".list-group-item.active"));

            await cut.InvokeAsync(() => cut.Find("#published-search").Input("no-match"));
            Assert.Contains("0 of 2 artifacts", cut.Markup);
            Assert.Contains("(0)", Chip("Control").TextContent);
            Assert.False(Chip("Control").HasAttribute("disabled"));
            await cut.InvokeAsync(() => cut.FindAll("button").Single(button => button.TextContent == "Clear filters").Click());
            Assert.Contains("2 of 2 artifacts", cut.Markup);
            Assert.Equal("", cut.Find("#published-search").GetAttribute("value") ?? "");
            Assert.Empty(cut.FindAll(".published-filter-summary"));
            Assert.All(cut.FindAll(".published-chip"), chip => Assert.Equal("false", chip.GetAttribute("aria-pressed")));

            await cut.InvokeAsync(() => cut.Find("#published-search").Input("Beta"));
            Assert.Contains("1 of 2 artifacts", cut.Markup);
            Assert.Contains("Search: Beta", cut.Find(".published-filter-summary").TextContent);
            Assert.True(Chip("Battlecruiser").HasAttribute("disabled"));
            await cut.InvokeAsync(() => cut.FindAll("button").Single(button => button.TextContent == "Clear filters").Click());
            Assert.Contains("2 of 2 artifacts", cut.Markup);

            AngleSharp.Dom.IElement Chip(string tag) => cut.FindAll(".published-chip")
                .Single(button => button.TextContent.Contains($"{tag} (", StringComparison.Ordinal));
        }
        finally
        {
            root.Delete(true);
        }
    }
    [Fact]
    public async Task Published_PromptIsLazyCachedAndCopyUsesClipboard()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var folder = Directory.CreateDirectory(Path.Combine(root.FullName, "content-kb", "creator"));
            await File.WriteAllTextAsync(Path.Combine(folder.FullName, "a.md"), "---\ntitle: Artifact A\n---\nNotes A");
            await File.WriteAllTextAsync(Path.Combine(folder.FullName, "b.md"), "---\ntitle: Artifact B\n---\nNotes B");
            var sibling = Path.Combine(folder.FullName, "a.prompt.md");
            Services.AddSingleton<IPrivateKbRootProvider>(new StudioPrivateKbRootProvider(null, root.FullName));
            Services.AddSingleton<PublishedArtifactCatalog>();
            Services.AddSingleton<PublishedArtifactMover>();
            JSInterop.Mode = JSRuntimeMode.Loose;
            var cut = Render<Published>();
            cut.WaitForAssertion(() => Assert.Contains("2 of 2 artifacts", cut.Markup));
            await cut.InvokeAsync(() => cut.FindAll(".list-group-item button").Single(button => button.TextContent.Trim() == "Artifact A").Click());
            cut.WaitForAssertion(() => Assert.Contains("Notes A", cut.Find(".published-body").TextContent));
            Assert.Empty(cut.FindAll(".published-prompt"));
            await File.WriteAllTextAsync(sibling, "Paste-ready <prompt>");

            await cut.InvokeAsync(() => cut.FindAll("button").Single(button => button.TextContent == "Prompt").Click());
            cut.WaitForAssertion(() => Assert.Equal("Paste-ready <prompt>", cut.Find(".published-prompt").TextContent));
            var copyTask = cut.FindAll("button").Single(button => button.TextContent == "Copy")
                .ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
            cut.WaitForAssertion(() => Assert.Contains(cut.FindAll("[role=status]"), status => status.TextContent == "Copied"));
            cut.WaitForAssertion(() => Assert.DoesNotContain(cut.FindAll("[role=status]"), status => status.TextContent == "Copied"),
                TimeSpan.FromSeconds(5));
            await copyTask;
            var invocation = Assert.Single(JSInterop.Invocations["navigator.clipboard.writeText"]);
            Assert.Equal("Paste-ready <prompt>", Assert.Single(invocation.Arguments));

            await File.WriteAllTextAsync(sibling, "Changed prompt");
            await cut.InvokeAsync(() => cut.FindAll(".list-group-item button").Single(button => button.TextContent.Trim() == "Artifact B").Click());
            cut.WaitForAssertion(() => Assert.Contains("Notes B", cut.Find(".published-body").TextContent));
            await cut.InvokeAsync(() => cut.FindAll(".list-group-item button").Single(button => button.TextContent.Trim() == "Artifact A").Click());
            cut.WaitForAssertion(() => Assert.Contains("Notes A", cut.Find(".published-body").TextContent));
            await cut.InvokeAsync(() => cut.FindAll("button").Single(button => button.TextContent == "Prompt").Click());
            cut.WaitForAssertion(() => Assert.Equal("Paste-ready <prompt>", cut.Find(".published-prompt").TextContent));
        }
        finally
        {
            root.Delete(true);
        }
    }
}
