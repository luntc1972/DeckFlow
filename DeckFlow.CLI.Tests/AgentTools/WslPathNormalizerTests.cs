using DeckFlow.CLI.AgentTools;

namespace DeckFlow.Core.Tests.AgentTools;

/// <summary>Verifies Windows drive and separator translation.</summary>
public sealed class WslPathNormalizerTests
{
    [Theory]
    [InlineData("/mnt/c/users/x/spec.json", @"C:\users\x\spec.json")]
    [InlineData("/mnt/c", @"C:\")]
    [InlineData("/mnt/c/", @"C:\")]
    [InlineData("/mnt/D/a b/c", @"D:\a b\c")]
    public void NormalizePath_WindowsMountPath_TranslatesToDrivePath(string input, string expected)
    {
        Assert.Equal(expected, WslPathNormalizer.NormalizePath(input, isWindows: true));
    }

    /// <summary>Verifies that non-mount values stay unchanged.</summary>
    [Theory]
    [InlineData("/mnt/cc/x")]
    [InlineData("/mntx/c")]
    [InlineData("/mnt/é/x")]
    [InlineData("/mnt/1/x")]
    [InlineData("/mnt/")]
    [InlineData("/home/u/x")]
    [InlineData("mnt/c/x")]
    [InlineData(@"C:\x")]
    [InlineData("https://example.com/mnt/c/x")]
    [InlineData("-")]
    [InlineData("")]
    public void NormalizePath_WindowsNonMountPath_PreservesValue(string input)
    {
        Assert.Equal(input, WslPathNormalizer.NormalizePath(input, isWindows: true));
    }

    /// <summary>Verifies that mount paths stay unchanged outside Windows.</summary>
    [Fact]
    public void NormalizePath_NonWindowsMountPath_PreservesValue()
    {
        Assert.Equal("/mnt/c/users/x/spec.json", WslPathNormalizer.NormalizePath("/mnt/c/users/x/spec.json", isWindows: false));
    }

    /// <summary>Verifies both spellings of the output option.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NormalizeArguments_WindowsOutputOption_TranslatesValue(bool inline)
    {
        const string input = "/mnt/c/x/y.json";
        const string expected = @"C:\x\y.json";
        string[] args = inline ? ["--output=" + input] : ["--output", input];
        string[] translated = inline ? ["--output=" + expected] : ["--output", expected];

        Assert.Equal(translated, WslPathNormalizer.NormalizeArguments(args, isWindows: true));
    }

    /// <summary>Verifies that reject preserves the rationale literally.</summary>
    [Fact]
    public void NormalizeArguments_AgentReject_PreservesAllArguments()
    {
        string[] args = ["agent", "reject", "runId", "previewId", "/mnt/c/looks like a path"];

        Assert.Equal(args, WslPathNormalizer.NormalizeArguments(args, isWindows: true));
    }

    /// <summary>Verifies translation of both init positional paths.</summary>
    [Fact]
    public void NormalizeArguments_AgentInit_TranslatesBothPaths()
    {
        string[] args = ["agent", "init", "/mnt/c/a.json", "/mnt/c/b.json"];
        string[] expected = ["agent", "init", @"C:\a.json", @"C:\b.json"];

        Assert.Equal(expected, WslPathNormalizer.NormalizeArguments(args, isWindows: true));
    }

    /// <summary>Verifies that a URL containing a mount path stays unchanged.</summary>
    [Fact]
    public void NormalizeArguments_DeckUrl_PreservesValue()
    {
        string[] args = ["tool", "draft-run-spec", "--deck", "https://example.com/mnt/c/decks/example"];

        Assert.Equal(args, WslPathNormalizer.NormalizeArguments(args, isWindows: true));
    }

    /// <summary>Verifies that only the four supported environment paths are written.</summary>
    [Fact]
    public void NormalizeEnvironment_WindowsMountPaths_WritesOnlyNamedVariables()
    {
        var environment = new Dictionary<string, string>
        {
            ["MTG_DATA_DIR"] = "/mnt/c/data",
            ["DECKFLOW_KB_ROOT"] = "/mnt/d/kb",
            ["DECKFLOW_AGENT_INPUT_DIR"] = "/mnt/e/input",
            ["DECKFLOW_AGENT_API_KEY_FILE"] = "/mnt/f/key",
            ["OTHER_DIR"] = "/mnt/g/other"
        };
        var writes = new Dictionary<string, string>();

        WslPathNormalizer.NormalizeEnvironment(environment.GetValueOrDefault, (name, value) => writes.Add(name, value), isWindows: true);

        Assert.Equal(4, writes.Count);
        Assert.Equal(@"C:\data", writes["MTG_DATA_DIR"]);
        Assert.Equal(@"D:\kb", writes["DECKFLOW_KB_ROOT"]);
        Assert.Equal(@"E:\input", writes["DECKFLOW_AGENT_INPUT_DIR"]);
        Assert.Equal(@"F:\key", writes["DECKFLOW_AGENT_API_KEY_FILE"]);
    }

    /// <summary>Verifies that unset or non-matching environment values are not written.</summary>
    [Fact]
    public void NormalizeEnvironment_WindowsUnsetAndNonMatchingVariables_WritesNothing()
    {
        var environment = new Dictionary<string, string>
        {
            ["DECKFLOW_KB_ROOT"] = @"C:\kb",
            ["DECKFLOW_AGENT_INPUT_DIR"] = "/home/user/input",
            ["DECKFLOW_AGENT_API_KEY_FILE"] = ""
        };
        var writes = new Dictionary<string, string>();

        WslPathNormalizer.NormalizeEnvironment(environment.GetValueOrDefault, (name, value) => writes.Add(name, value), isWindows: true);

        Assert.Empty(writes);
    }

    /// <summary>Verifies that environment values stay unchanged outside Windows.</summary>
    [Fact]
    public void NormalizeEnvironment_NonWindowsMountPaths_WritesNothing()
    {
        var writes = new Dictionary<string, string>();

        WslPathNormalizer.NormalizeEnvironment(_ => "/mnt/c/data", (name, value) => writes.Add(name, value), isWindows: false);

        Assert.Empty(writes);
    }

    /// <summary>Verifies rulings paths are translated only on Windows.</summary>
    [Theory]
    [InlineData(true, @"C:\rulings")]
    [InlineData(false, "/mnt/c/rulings")]
    public void NormalizeEnvironment_RulingsMountPath_NormalizesOnlyOnWindows(bool isWindows, string expected)
    {
        var environment = new Dictionary<string, string> { ["DECKFLOW_RULINGS_DIR"] = "/mnt/c/rulings" };

        WslPathNormalizer.NormalizeEnvironment(environment.GetValueOrDefault, (name, value) => environment[name] = value, isWindows);

        Assert.Equal(expected, environment["DECKFLOW_RULINGS_DIR"]);
    }
}
