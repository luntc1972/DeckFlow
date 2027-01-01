using System.Diagnostics;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Studio.Services.Agent;

namespace DeckFlow.Studio.Tests.Services.Agent;

/// <summary>Verifies Studio failure text and diagnostic scrubbing.</summary>
public sealed class AgentCliErrorTextTests
{
    /// <summary>Verifies that trailing assignment separators still identify standalone secret names.</summary>
    [Theory]
    [InlineData("token:")]
    [InlineData("token=")]
    public void IsSecretName_TokenWithTrailingSeparator_ReturnsTrue(string argument)
    {
        Assert.True(AgentCliErrorText.IsSecretName(argument));
    }

    /// <summary>Verifies drive roots do not label unrelated text or bare drive references as run roots.</summary>
    [Theory]
    [InlineData("C:", "see <path>")]
    [InlineData("C:\\", "see C: now")]
    public void Scrub_DriveRoot_DoesNotInsertRunRootLabel(string runRoot, string expected)
    {
        Assert.Equal("abc", AgentCliErrorText.Scrub("abc", runRoot));
        Assert.Equal(expected, AgentCliErrorText.Scrub("see C: now", runRoot));
    }

    /// <summary>Explains why rulings are unavailable without exposing a path.</summary>
    [Fact]
    public void Sentence_RulingsUnavailable_ReturnsRulingsSettingText()
    {
        Assert.Equal("Card rulings are not available for this run. Check the rulings folder setting.",
            AgentCliErrorText.Sentence(AgentWorkbenchOutcome.Rejected, AgentErrorCode.RulingsUnavailable));
    }

    /// <summary>Explains that only the owner can change a ruling they saved.</summary>
    [Fact]
    public void Sentence_OwnerRulingProtected_ReturnsOwnerRulingText()
    {
        Assert.Equal("The agent cannot change a ruling you saved. Change it yourself if you want a different ruling.",
            AgentCliErrorText.Sentence(AgentWorkbenchOutcome.Rejected, AgentErrorCode.OwnerRulingProtected));
    }

    /// <summary>Verifies text for every known code and outcome.</summary>
    [Fact]
    public void Sentence_AllCodesAndOutcomes_ReturnsStudioText()
    {
        var codes = Enum.GetValues<AgentErrorCode>();
        Assert.Equal(56, codes.Length);
        Assert.Equal("This proposal already has a decision.",
            AgentCliErrorText.Sentence(AgentWorkbenchOutcome.Rejected, AgentErrorCode.ProposalAlreadyDecided));
        var outcomes = Enum.GetValues<AgentWorkbenchOutcome>();
        foreach (var outcome in outcomes)
        {
            Assert.False(string.IsNullOrWhiteSpace(AgentCliErrorText.Sentence(outcome, null)));
            foreach (var code in codes)
            {
                Assert.False(string.IsNullOrWhiteSpace(AgentCliErrorText.Sentence(outcome, code)));
            }
        }
    }

    [Theory]
    [InlineData("UnresolvedCards", "Some card names were not recognised.")]
    [InlineData("InvalidDeck", "The deck needs one or two commanders. If you pasted a deck list, put them under a Commander heading.")]
    public void Sentence_DraftValidationCode_ReturnsStudioOwnedText(string codeName, string expected)
    {
        Assert.True(Enum.TryParse<AgentErrorCode>(codeName, out var code), $"Missing error code {codeName}.");

        Assert.Equal(expected, AgentCliErrorText.Sentence(AgentWorkbenchOutcome.Rejected, code));
    }

    /// <summary>Verifies the owner-facing sentence for each run store refusal code.</summary>
    [Theory]
    [InlineData("RevisionRejected", "The run store refused this proposal: it failed a validation or evaluation check.")]
    [InlineData("RevisionEvidenceMissing", "The run store refused this proposal: evidence it needs is missing or could not be verified.")]
    [InlineData("RevisionExplorationOnly", "The run store refused this proposal: it was evaluated for exploration only.")]
    public void Sentence_StoreRefusalCode_ReturnsStudioOwnedText(string codeName, string expected)
    {
        Assert.True(Enum.TryParse<AgentErrorCode>(codeName, out var code), $"Missing error code {codeName}.");

        Assert.Equal(expected, AgentCliErrorText.Sentence(AgentWorkbenchOutcome.Rejected, code));
    }

    /// <summary>Verifies the schema diagnostic names the received version and CLI.</summary>
    [Theory]
    [InlineData("2", "2")]
    [InlineData(null, "none")]
    public void SchemaMismatch_ReceivedVersion_DescribesMismatch(string? received, string expected)
    {
        Assert.Equal($"The agent CLI and Studio do not match. Studio expected envelope schema version 1 and received {expected}. CLI: /tmp/deckflow.",
            AgentCliErrorText.SchemaMismatch(received, "/tmp/deckflow"));
    }

    /// <summary>Verifies redaction and control character removal.</summary>
    [Theory]
    [InlineData(null, null, "")]
    [InlineData("", null, "")]
    [InlineData(@"at c:/Data/RUNS/deck.json", @"C:\data\runs", "at <run root>")]
    [InlineData(@"at \TMP\runs\deck.json", "/tmp/RUNS", "at <run root>")]
    [InlineData(@"at C:\données\秘密.txt", null, "at <path>")]
    [InlineData(@"at '\\server\share\my deck.txt'", null, "at '<path>")]
    [InlineData("at /mnt/c/秘密/deck.txt", null, "at <path>")]
    [InlineData("at /home/me/deck.txt", null, "at <path>")]
    [InlineData("at /root/deck.txt", null, "at <path>")]
    [InlineData("at /tmp/deck.txt", null, "at <path>")]
    [InlineData("at /Users/me/deck.txt", null, "at <path>")]
    [InlineData("api_key=abc", null, "api_key=<redacted>")]
    [InlineData("token: abc", null, "token: <redacted>")]
    [InlineData("password=abc", null, "password=<redacted>")]
    [InlineData("Authorization: Bearer abc", null, "Authorization: <redacted>")]
    [InlineData("api_\0key=abc\r\n\t\u007f", null, "api_key=<redacted>\n\t")]
    [InlineData(@"C:\Users\Jane Doe\My Decks\deck.txt", null, "<path>")]
    [InlineData(@"Could not open C:\Users\Jane Doe\deck.txt.", null, "Could not open <path>")]
    [InlineData(@"at C:\a\b.txt while reading", null, "at <path>")]
    [InlineData("C:\\a\\b.txt\r\nkeep \\this", null, "<path>\nkeep \\this")]
    [InlineData("C:\\a\\b.txt'keep \\this", null, "<path>")]
    [InlineData(@"C:\a\b.txt<keep \this>", null, "<path>")]
    [InlineData(@"C:\runs2\x", @"C:\runs", "<path>")]
    [InlineData(@"C:\runs backup\x", @"C:\runs", "<path>")]
    [InlineData(@"C:\runs Jane's Decks\x", @"C:\runs", "<path>")]
    [InlineData("DECKFLOW_API_KEY=abc", null, "DECKFLOW_API_KEY=<redacted>")]
    [InlineData("access_token=abc", null, "access_token=<redacted>")]
    [InlineData("x-api-key=abc", null, "x-api-key=<redacted>")]
    [InlineData("""{"api_key":"abc"}""", null, "{\"api_key\":<redacted>")]
    [InlineData("\"token\": \"abc\"", null, "\"token\": <redacted>")]
    [InlineData("api-key: abc", null, "api-key: <redacted>")]
    [InlineData("apikey=abc", null, "apikey=<redacted>")]
    [InlineData("Authorization: Basic abc", null, "Authorization: <redacted>")]
    [InlineData("Authorization: Custom abc", null, "Authorization: <redacted>")]
    [InlineData("""Authorization: Digest username="abc", response="def" """, null, "Authorization: <redacted>")]
    [InlineData("token=Bearer abc", null, "token=<redacted>")]
    [InlineData("tokens: 3", null, "tokens: 3")]
    [InlineData("cancellationToken", null, "cancellationToken")]
    [InlineData(@"exist for 'C:\x\Jane's Decks\my spec.json'.", null, "exist for '<path>")]
    [InlineData(@"'C:\Users\O'Brien\My Decks\deck.txt'", null, "'<path>")]
    [InlineData(@"'C:\Users\Jane Doe\my deck.txt", null, "'<path>")]
    [InlineData(@"C:\Jane's Decks\x.txt while reading", null, "<path>")]
    [InlineData(@"'C:\runs\O'Brien\my deck.txt'.", @"C:\runs", "'<run root>")]
    [InlineData(@"C:\runs\O'Brien\my deck.txt", @"C:\runs", "<run root>")]
    [InlineData("https://api.scryfall.com/cards/abc", null, "https://api.scryfall.com/cards/abc")]
    [InlineData("file:///C:/x/y", null, "<path>")]
    [InlineData("Authorization: FAKERAW\nHost: example", null, "Authorization: <redacted>\nHost: example")]
    [InlineData("Authorization: FAKERAW was rejected", null, "Authorization: <redacted>")]
    [InlineData("password=FAKE1,FAKE2", null, "password=<redacted>")]
    [InlineData("--password=FAKE1 FAKE2", null, "--password=<redacted>")]
    [InlineData("token: Basic FAKE1", null, "token: <redacted>")]
    [InlineData("password=\"FAKE1 x FAKE2", null, "password=<redacted>")]
    [InlineData("""{\"api_key\":\"FAKE1\"}""", null, "{\\\"api_key\\\":<redacted>")]
    [InlineData("""{"api_key":"FAKE1\" FAKE2","code":"StateMissing"}""", null, "{\"api_key\":<redacted>")]
    [InlineData("accessToken=FAKE1", null, "accessToken=<redacted>")]
    [InlineData("clientSecret=FAKE1", null, "clientSecret=<redacted>")]
    [InlineData("\u001b[31mtoken=FAKE1", null, "token=<redacted>")]
    [InlineData("Authorization: AWS4-HMAC-SHA256 Credential=FAKE1; Signature=FAKE2", null, "Authorization: <redacted>")]
    [InlineData("3 tokens left", null, "3 tokens left")]
    [InlineData(@"argument C:\Data\Jane's Decks\my spec.json", @"C:\Data\Jane", "argument <path>")]
    [InlineData(@"'C:\Data\Jane Smith private.txt'", @"C:\Data\Jane", "'<path>")]
    [InlineData(@"'C:\Data\Jane's Decks'", @"C:\Data\Jane", "'<path>")]
    [InlineData(@"'C:\Data\Jane'", @"C:\Data\Jane", "'<run root>")]
    [InlineData(@"C:\runs\a,C:\Users\Jane\b.txt", @"C:\runs", "<run root>")]
    [InlineData(@"--files=C:\runs\a,C:\Users\Jane\b", @"C:\runs", "--files=<run root>")]
    [InlineData("Proxy-Authorization: Basic FAKE1", null, "Proxy-Authorization: <redacted>")]
    [InlineData("HTTP_AUTHORIZATION=FAKE1", null, "HTTP_AUTHORIZATION=<redacted>")]
    [InlineData("Password = FAKE1", null, "Password = <redacted>")]
    [InlineData("\"password\" : \"FAKE1\"", null, "\"password\" : <redacted>")]
    [InlineData("--api-key = FAKE1", null, "--api-key = <redacted>")]
    [InlineData("--api-key FAKE1", null, "--api-key <redacted>")]
    [InlineData("got Bearer FAKE1", null, "got Bearer <redacted>")]
    [InlineData("password:\n  FAKE1", null, "password:<redacted>")]
    [InlineData("pwd = \\\"\rFAKE1\rkeep", null, "pwd = <redacted>")]
    [InlineData(@"passwd=FAKE1 C:\private", null, "passwd=<redacted>")]
    [InlineData("\u001b[31mC:\\Users\\Jane\\x.txt", null, "<path>")]
    [InlineData("foo\0C:\\Users\\Jane\\x", null, "foo<path>")]
    [InlineData("file://server/share/x", null, "<path>")]
    [InlineData("/opt/jane/x", null, "<path>")]
    [InlineData("'/var/jane/x'", null, "'<path>")]
    [InlineData(@"\\server\share\x", null, "<path>")]
    [InlineData(@"\\\\server\\share\\x", null, "<path>")]
    [InlineData("//server/share/x", null, "<path>")]
    [InlineData(@"'C:\Jane's Decks\my spec.json", null, "'<path>")]
    [InlineData("and/or", null, "and/or")]
    [InlineData("run <run root> and <path>.", null, "run <run root> and <path>.")]
    [InlineData("unix:///var/run/x.sock", null, "unix:/<path>")]
    [InlineData("https:///x", null, "https:/<path>")]
    [InlineData("https://home/x", null, "https:/<path>")]
    [InlineData("--agent.api-key FAKE1", null, "--agent.api-key <redacted>")]
    [InlineData("--Agent:ApiKey FAKE1", null, "--Agent:ApiKey <redacted>")]
    [InlineData("--password:FAKE1.token FAKE2", null, "--password:<redacted>")]
    [InlineData("X-DeckFlow-Agent-Key: FAKE1", null, "X-DeckFlow-Agent-Key: <redacted>")]
    [InlineData("secret_key=FAKE1", null, "secret_key=<redacted>")]
    [InlineData("privatekey=FAKE1", null, "privatekey=<redacted>")]
    [InlineData("access-key=FAKE1", null, "access-key=<redacted>")]
    [InlineData("Cookie: FAKE1", null, "Cookie: <redacted>")]
    [InlineData(@"..\..\Users\Jane\x", null, @"..\..<path>")]
    [InlineData(@"..\..\Users/Jane/x", null, @"..\..<path>")]
    [InlineData("key: 3", null, "key: 3")]
    [InlineData("monkey: 3", null, "monkey: 3")]
    [InlineData(@"at C:\Data\Jane\deck.json", @"C:\Data\Jane\", "at <run root>")]
    [InlineData("x</home/jane", null, "x<<path>")]
    [InlineData("a</opt/x", null, "a</opt/x")]
    [InlineData("abc/users/jane/x", null, "abc<path>")]
    [InlineData("abc/root/x", null, "abc<path>")]
    [InlineData("at D-data/jane while reading", "D-data/jane", "at <path>")]
    public void Scrub_SensitiveDiagnostic_ReturnsSanitizedText(string? input, string? root, string expected)
    {
        var scrubbed = AgentCliErrorText.Scrub(input, root);

        Assert.Equal(expected, scrubbed);
        Assert.Equal(scrubbed, AgentCliErrorText.Scrub(scrubbed, root));
    }

    [Fact]
    public void Scrub_NewRunRoot_DoesNotJitCompileMatcher()
    {
        for (var i = 0; i < 50; i++)
        {
            var root = $"/srv/warm-{i}/runs";
            AgentCliErrorText.Scrub($"at {root}/deck.json", root);
        }

        var roots = new string[10];
        var inputs = new string[roots.Length];
        var results = new string[roots.Length];
        for (var i = 0; i < roots.Length; i++)
        {
            roots[i] = $"/srv/measured-{i}/runs";
            inputs[i] = $"at {roots[i]}/deck.json";
        }

        // JIT compilation inside the match timeout turned readable errors into <redacted> on slow machines.
        var before = System.Runtime.JitInfo.GetCompiledMethodCount(currentThread: true);
        for (var i = 0; i < results.Length; i++)
        {
            results[i] = AgentCliErrorText.Scrub(inputs[i], roots[i]);
        }

        var after = System.Runtime.JitInfo.GetCompiledMethodCount(currentThread: true);

        Assert.All(results, result => Assert.Equal("at <run root>", result));
        Assert.InRange(after - before, 0, 9);
    }

    /// <summary>Verifies each stack frame retains the method name before its path.</summary>
    [Fact]
    public void Scrub_MultilineException_PreservesStackFramesBeforePaths()
    {
        const string frame = @"   at Deck.Load() in C:\src\Jane\Deck.cs:line 5";
        const string input = "System.InvalidOperationException: Load failed\r\n" + frame + "\r\n" + frame;

        Assert.Equal("System.InvalidOperationException: Load failed\n   at Deck.Load() in <path>\n   at Deck.Load() in <path>",
            AgentCliErrorText.Scrub(input, null));
    }

    /// <summary>Verifies a large spaced path is scrubbed or fails closed.</summary>
    [Fact]
    public void Scrub_HostilePath_RedactsPathOrFailsClosed()
    {
        var input = @"C:\folder" + new string(' ', 500_000) + @"\secret.txt";

        Assert.Contains(AgentCliErrorText.Scrub(input, null), new[] { "<path>", "<redacted>" });
    }

    /// <summary>Verifies that long dash runs are processed within the time limit.</summary>
    [Fact]
    public void Scrub_ManyLongDashLines_CompletesWithinTimeLimit()
    {
        var input = string.Concat(Enumerable.Repeat(new string('-', 6_000) + "\n", 84));

        var stopwatch = Stopwatch.StartNew();
        var scrubbed = AgentCliErrorText.Scrub(input, null, out var missingSecretValue);
        stopwatch.Stop();

        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(2), $"Scrub took {stopwatch.Elapsed}.");
        Assert.Equal(new string('-', 499) + "…", scrubbed);
        Assert.True(missingSecretValue);
    }

    /// <summary>Verifies that a large single line is bounded and still loses its private path.</summary>
    [Fact]
    public void Scrub_FourMegabyteLine_RemovesEarlyPathWithinTimeLimit()
    {
        const string prefix = @"Failed at C:\Users\Jane\private.txt ";
        var input = prefix + new string('x', 4 * 1024 * 1024 - prefix.Length);

        var stopwatch = Stopwatch.StartNew();
        var scrubbed = AgentCliErrorText.Scrub(input, null, out var missingSecretValue);
        stopwatch.Stop();

        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(2), $"Scrub took {stopwatch.Elapsed}.");
        Assert.Equal("Failed at <path>", scrubbed);
        Assert.True(missingSecretValue);
    }

    /// <summary>Verifies that even removed control characters count toward the input limit.</summary>
    [Fact]
    public void Scrub_InputOverLimit_ReportsTruncationAndIgnoresRemainder()
    {
        var input = new string('\0', 16_383) + "xy";

        Assert.Equal("x", AgentCliErrorText.Scrub(input, null, out var missingSecretValue));
        Assert.True(missingSecretValue);
    }

    /// <summary>Verifies that lines after the output limit are skipped.</summary>
    [Fact]
    public void Scrub_LineAfterOutputLimit_SkipsSecretMarker()
    {
        var prefix = new string('x', 499);

        Assert.Equal(prefix + "…", AgentCliErrorText.Scrub(prefix + "\npassword:", null, out var missingSecretValue));
        Assert.False(missingSecretValue);
    }

    /// <summary>Verifies the length cap includes the ellipsis.</summary>
    [Theory]
    [InlineData(500, false)]
    [InlineData(501, true)]
    public void Scrub_LongDiagnostic_CapsLengthWithEllipsis(int length, bool truncated)
    {
        var scrubbed = AgentCliErrorText.Scrub(new string('x', length), null);

        Assert.Equal(500, scrubbed.Length);
        Assert.Equal(truncated ? '…' : 'x', scrubbed[^1]);
    }

    [Theory]
    [InlineData("zebra-dir/home/creds.txt")]
    [InlineData(@"zebra-dir\Users\creds.txt")]
    public void Scrub_KeyFileContainsGenericPathMarker_RedactsWholePath(string keyFile)
    {
        var scrubbed = AgentCliErrorText.Scrub($"Could not read {keyFile}.", null, keyFile);

        Assert.Equal("Could not read <redacted>", scrubbed);
    }

    [Fact]
    public void Scrub_KeyFileStraddlesInputLimit_RedactsWholePath()
    {
        const string keyFile = "zebra-dir/home/creds.txt";
        var input = new string('\0', 16_384 - "zebra-dir".Length) + keyFile;

        Assert.Equal("<redacted>", AgentCliErrorText.Scrub(input, null, out var missingSecretValue, keyFile));
        Assert.True(missingSecretValue);
    }

    [Theory]
    [InlineData(" zebra-creds ", "ZEBRA-CREDS")]
    [InlineData(@"zebra\creds.txt", "zebra/creds.txt")]
    [InlineData(@"zebra\creds.txt", @"zebra\\creds.txt")]
    public void Scrub_KeyFileEchoHasAlternateSpelling_RedactsWholePath(string keyFile, string echo)
    {
        var scrubbed = AgentCliErrorText.Scrub($"Could not read {echo}.", null, keyFile);

        // Why: a doubled separator is also a generic path marker, which drops the rest of the line.
        Assert.StartsWith("Could not read <redacted>", scrubbed);
        Assert.DoesNotContain("zebra", scrubbed, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("creds", scrubbed, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("zebra-dir/home/creds.txt")]
    [InlineData("zebra-\u001b[31mdir/home/creds.txt")]
    public void Scrub_KeyFileInLineReachingOutputLimit_RedactsBeforeReturning(string echo)
    {
        const string keyFile = "zebra-dir/home/creds.txt";
        var input = echo + new string('x', 490) + "\nignored";

        var scrubbed = AgentCliErrorText.Scrub(input, null, keyFile);

        Assert.Equal("<redacted>\nignored", scrubbed);
    }

    [Theory]
    [InlineData("token", "token=example-secret-value", "")]
    [InlineData("password", "password: example-secret-value", "")]
    [InlineData("home", "token=example-secret-value", "/home/someone/file")]
    [InlineData("Users", "password: example-secret-value", @"C:\Users\someone\file")]
    public void Scrub_KeyFileMatchesMarker_RedactsSecretAndGenericPath(
        string keyFile, string assignment, string path)
    {
        var input = path.Length == 0 ? assignment : $"{assignment}\n{path}";

        var scrubbed = AgentCliErrorText.Scrub(input, null, keyFile);

        Assert.DoesNotContain("example-secret-value", scrubbed);
        Assert.DoesNotContain(keyFile, scrubbed, StringComparison.OrdinalIgnoreCase);
        if (path.Length > 0)
        {
            Assert.EndsWith("\n<path>", scrubbed);
        }
    }

    [Theory]
    [InlineData(" ", "<redacted>")]
    [InlineData("\n", "<redacted>\n<redacted>")]
    public void Scrub_KeyFileEchoedTwice_RedactsBothEchoes(string separator, string expected)
    {
        const string keyFile = "zebra-dir/home/creds.txt";

        var scrubbed = AgentCliErrorText.Scrub(keyFile + separator + keyFile, null, keyFile);

        Assert.Equal(expected, scrubbed);
    }
}
