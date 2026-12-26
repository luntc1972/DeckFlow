using Bunit;
using DeckFlow.Studio.Shared.Agent;
using DeckFlow.Studio.Tests.Services.Agent;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;

namespace DeckFlow.Studio.Tests;

/// <summary>Checks launch block rendering and clipboard feedback.</summary>
public sealed class AgentRunLaunchBlockTests : BunitContext
{
    private const string RunId = "12345678-1234-1234-1234-123456789abc";
    private readonly ManualAgentTimeProvider _clock = new() { Zone = TimeZoneInfo.Utc };

    /// <summary>Registers a test clock for clipboard feedback.</summary>
    public AgentRunLaunchBlockTests() => Services.AddSingleton<TimeProvider>(_clock);

    /// <summary>Checks the clipboard payload and the two-second feedback interval.</summary>
    [Fact]
    public async Task CopyAsync_DisplayedCommand_WritesExactTextAndClearsFeedbackAfterTwoSeconds()
    {
        JSInterop.SetupVoid("navigator.clipboard.writeText", _ => true).SetVoidResult();
        var block = RenderBlock();
        var display = block.Find("pre[aria-label='Launch command']");
        Assert.Equal("0", display.GetAttribute("tabindex"));
        var command = display.TextContent;
        Task click = Task.CompletedTask;
        await block.InvokeAsync(() => { click = CopyButton(block).ClickAsync(new MouseEventArgs()); });

        Assert.Single(JSInterop.Invocations);
        var invocation = Assert.Single(JSInterop.Invocations["navigator.clipboard.writeText"]);
        Assert.Equal(command, Assert.Single(invocation.Arguments));
        Assert.Equal("Copied", block.Find("span[role='status']").TextContent);
        await block.InvokeAsync(() => _clock.Advance(TimeSpan.FromMilliseconds(1999)));
        Assert.Equal("Copied", block.Find("span[role='status']").TextContent);
        await block.InvokeAsync(() => _clock.Advance(TimeSpan.FromMilliseconds(1)));
        await click;
        Assert.Empty(block.Find("span[role='status']").TextContent);
    }

    /// <summary>Checks that failure feedback persists until the next attempt.</summary>
    [Fact]
    public async Task CopyAsync_ClipboardFailure_KeepsFeedbackUntilNextAttempt()
    {
        var shouldFail = true;
        JSInterop.SetupVoid("navigator.clipboard.writeText", _ => shouldFail).SetException(new JSException("denied"));
        JSInterop.SetupVoid("navigator.clipboard.writeText", _ => !shouldFail).SetVoidResult();
        var block = RenderBlock();

        await CopyButton(block).ClickAsync(new MouseEventArgs());
        _clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal("Copy failed. Select the command and copy it yourself.", block.Find("span[role='status']").TextContent);

        shouldFail = false;
        Task retry = Task.CompletedTask;
        await block.InvokeAsync(() => { retry = CopyButton(block).ClickAsync(new MouseEventArgs()); });

        Assert.Equal("Copied", block.Find("span[role='status']").TextContent);
        await block.InvokeAsync(() => _clock.Advance(TimeSpan.FromSeconds(2)));
        await retry;
    }

    /// <summary>Checks that removing the component cancels its feedback timer.</summary>
    [Fact]
    public async Task Dispose_PendingCopyFeedback_CancelsTimer()
    {
        JSInterop.SetupVoid("navigator.clipboard.writeText", _ => true).SetVoidResult();
        var block = RenderBlock();
        var due = _clock.GetUtcNow().AddSeconds(2);
        Task click = Task.CompletedTask;
        await block.InvokeAsync(() => { click = CopyButton(block).ClickAsync(new MouseEventArgs()); });
        Assert.True(_clock.IsTimerArmedAt(due));

        await this.DisposeComponentsOnDispatcherAsync();
        await click;

        Assert.False(_clock.IsTimerArmedAt(due));
    }

    /// <summary>Checks default, converted, and unconvertible checkout instructions.</summary>
    [Theory]
    [InlineData(null, "your DeckFlow checkout")]
    [InlineData(@"D:\DeckFlow checkout", "/mnt/d/DeckFlow checkout")]
    [InlineData(@"\\host\share", @"\\host\share")]
    public void Render_CheckoutSetting_ShowsExpectedInstruction(string? checkout, string expected)
    {
        var block = RenderBlock(checkout: checkout);

        Assert.Contains($"Run this in a WSL terminal from {expected}.", block.Find(".run-launch-block").TextContent);
        Assert.Empty(JSInterop.Invocations);
    }

    /// <summary>Checks that a checkout with a refused character cannot be used to launch the agent.</summary>
    [Theory]
    [InlineData("\u202e")]
    [InlineData("\u0007")]
    public void Render_RefusedCheckoutCharacter_ShowsStatusWithoutPathOrCommand(string character)
    {
        var block = RenderBlock(checkout: $"/checkout/a{character}b");

        Assert.DoesNotContain(character, block.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain(character, block.Find(".run-launch-block").TextContent, StringComparison.Ordinal);
        AssertLaunchUnavailable(block,
            "The checkout path contains a character the launcher does not accept. Change AgentWorkbench:CheckoutPath and restart Studio.");
    }

    /// <summary>Checks that an unsupported checkout format still displays the configured path and command.</summary>
    [Fact]
    public void Render_UnsupportedCheckoutFormat_ShowsConfiguredPathAndCommand()
    {
        var block = RenderBlock(checkout: @"\\host\share");

        Assert.Equal(@"Run this in a WSL terminal from \\host\share.", block.Find("p").TextContent);
        Assert.Single(block.FindAll("pre[aria-label='Launch command'] > code"));
        Assert.Equal("Copy command", CopyButton(block).TextContent);
    }

    /// <summary>Checks that a missing private folder leaves a copyable placeholder.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task CopyAsync_MissingPrivateFolder_CopiesPlaceholderAndShowsSetting(string? folder)
    {
        JSInterop.SetupVoid("navigator.clipboard.writeText", _ => true).SetVoidResult();
        var block = RenderBlock(folder: folder);
        var command = block.Find("pre[aria-label='Launch command']").TextContent;

        Assert.Contains("'<set AgentWorkbench:AgentPrivateDir>'", command);
        Assert.False(CopyButton(block).HasAttribute("disabled"));
        Assert.Equal("Set AgentWorkbench:AgentPrivateDir (environment: AgentWorkbench__AgentPrivateDir) to your private folder, then restart Studio.",
            block.Find("div[role='status']").TextContent);
        Task click = Task.CompletedTask;
        await block.InvokeAsync(() => { click = CopyButton(block).ClickAsync(new MouseEventArgs()); });

        var invocation = Assert.Single(JSInterop.Invocations["navigator.clipboard.writeText"]);
        Assert.Equal(command, Assert.Single(invocation.Arguments));
        await block.InvokeAsync(() => _clock.Advance(TimeSpan.FromSeconds(2)));
        await click;
    }

    /// <summary>Checks the status shown when the command cannot be built.</summary>
    [Theory]
    [InlineData(@"\\host\root", "/private", "Studio cannot turn this run folder into a WSL path, so it cannot build the command. Move the DeckFlow data folder to a local drive, then restart Studio.")]
    [InlineData("relative/root", "/private", "Studio cannot turn this run folder into a WSL path, so it cannot build the command. Move the DeckFlow data folder to a local drive, then restart Studio.")]
    [InlineData(@"C:\DeckFlow", @"\\host\private", "Studio cannot turn the private folder into a WSL path, so it cannot build the command. Set AgentWorkbench:AgentPrivateDir to a folder on a local drive, then restart Studio.")]
    [InlineData(@"C:\DeckFlow", "relative/private", "Studio cannot turn the private folder into a WSL path, so it cannot build the command. Set AgentWorkbench:AgentPrivateDir to a folder on a local drive, then restart Studio.")]
    public void Render_InvalidPath_ShowsStatusWithoutCommandOrCopyButton(string root, string folder, string message) =>
        AssertLaunchUnavailable(RenderBlock(root, folder), message);

    /// <summary>Checks the exact status and absence of launch controls for every refused character.</summary>
    [Theory]
    [MemberData(nameof(AgentLaunchCommandTests.RefusedPrivateFolderCharacters), MemberType = typeof(AgentLaunchCommandTests))]
    [MemberData(nameof(AgentLaunchCommandTests.ControlCharacters), MemberType = typeof(AgentLaunchCommandTests))]
    public void Render_RefusedPrivateFolderCharacter_ShowsStatusWithoutCommandOrCopyButton(char character)
        => AssertLaunchUnavailable(RenderBlock(folder: $"/private/a{character}b"),
            "The private folder path contains a character the launcher does not accept. Change AgentWorkbench:AgentPrivateDir and restart Studio.");

    [Fact]
    public void Render_WaitingStatusChanges_KeepsCommandExpandedAndFocusable()
    {
        const string selector = ".run-launch-waiting[role='status']";
        var block = RenderBlock();
        Assert.Empty(block.Find(selector).TextContent);

        block.Render(parameters => parameters.Add(component => component.WaitingStatus,
            "Waiting for the agent's first recorded action."));
        Assert.Equal("Waiting for the agent's first recorded action.", block.Find(selector).TextContent);

        block.Render(parameters => parameters.Add(component => component.WaitingStatus,
            "The agent recorded its first action."));
        Assert.Equal("The agent recorded its first action.", block.Find(selector).TextContent);
        Assert.False(block.Find(selector).HasAttribute("aria-live"));
        Assert.True(block.Find("details.run-launch-block").HasAttribute("open"));
        Assert.Equal("0", block.Find("pre[aria-label='Launch command']").GetAttribute("tabindex"));
        Assert.Empty(JSInterop.Invocations);
    }

    private static void AssertLaunchUnavailable(IRenderedComponent<RunLaunchBlock> block, string message)
    {
        Assert.Equal(message, block.Find("div[role='status']").TextContent);
        Assert.Empty(block.FindAll("[aria-label='Launch command']"));
        Assert.Empty(block.FindAll("button"));
    }

    private IRenderedComponent<RunLaunchBlock> RenderBlock(string root = @"C:\DeckFlow",
        string? folder = "/home/owner/nonexistent-private", string? checkout = null) =>
        Render<RunLaunchBlock>(parameters => parameters
            .Add(component => component.RunId, RunId)
            .Add(component => component.RunRoot, root)
            .Add(component => component.PrivateDir, folder)
            .Add(component => component.CheckoutPath, checkout));

    private static AngleSharp.Dom.IElement CopyButton(IRenderedComponent<RunLaunchBlock> block) =>
        block.FindAll("button.btn-outline-secondary").Single(button => button.TextContent == "Copy command");
}
