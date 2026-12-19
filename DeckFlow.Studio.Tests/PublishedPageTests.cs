using Bunit;
using DeckFlow.Studio.Pages;
using DeckFlow.Studio.Services;
using Microsoft.Extensions.DependencyInjection;

namespace DeckFlow.Studio.Tests;

[Collection("PublishedPageSerial")]
public sealed class PublishedPageTests : BunitContext
{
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

            await cut.InvokeAsync(() => cut.Find(".list-group-item button").Click());
            cut.WaitForAssertion(() => Assert.Equal(2, JSInterop.Invocations[scrollIdentifier].Count));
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
            await cut.InvokeAsync(() => cut.FindAll("button").Single(button => button.TextContent == "Prompt").Click());
            cut.WaitForAssertion(() => Assert.Equal("Paste-ready <prompt>", cut.Find(".published-prompt").TextContent));
        }
        finally
        {
            root.Delete(true);
        }
    }
}
