using System.Text.RegularExpressions;
using DeckFlow.Studio.Services.Agent;

namespace DeckFlow.Studio.Tests.Services.Agent;

/// <summary>Checks the command and its shell word boundaries.</summary>
public sealed class AgentLaunchCommandTests
{
    private const string RunId = "12345678-1234-1234-1234-123456789abc";

    /// <summary>Provides one case for each character rejected by the launcher.</summary>
    public static TheoryData<char> RefusedPrivateFolderCharacters => new()
    {
        '*', '?', '[', ']', '(', ')', '{', '}', ',', '\\', '\n', '\r'
    };

    /// <summary>Provides every control character, including C0, DEL, and C1.</summary>
    public static TheoryData<char> ControlCharacters
    {
        get
        {
            var characters = new TheoryData<char>();
            foreach (var character in Enumerable.Range(0, char.MaxValue + 1).Select(value => (char)value).Where(char.IsControl))
            {
                characters.Add(character);
            }

            return characters;
        }
    }

    /// <summary>Checks the one-line command against the documented launcher form.</summary>
    [Fact]
    public void Build_WindowsRootAndWslPrivateFolder_MatchesLaunchPattern()
    {
        var (command, message) = AgentLaunchCommand.Build(RunId, @"C:\Users\owner\AppData\Local\DeckFlow", "/home/owner/private");

        Assert.Equal("MTG_DATA_DIR='/mnt/c/Users/owner/AppData/Local/DeckFlow' "
            + "WSLENV=\"MTG_DATA_DIR${WSLENV:+:$WSLENV}\" bash agent-skills/deckflow-agent/launch.sh "
            + "12345678-1234-1234-1234-123456789abc --private-dir '/home/owner/private'", command);
        Assert.Null(message);
    }

    /// <summary>Checks that the private folder uses WSL drive and separator syntax.</summary>
    [Fact]
    public void Build_WindowsPrivateFolder_ConvertsDriveLetterAndSeparators()
    {
        var (command, message) = AgentLaunchCommand.Build(RunId, @"C:\DeckFlow", @"D:\Agent Files\private");

        Assert.EndsWith(" --private-dir '/mnt/d/Agent Files/private'", command);
        Assert.Null(message);
    }

    /// <summary>Checks that shell-sensitive path segments round-trip as single words.</summary>
    [Theory]
    [InlineData("a space $`;&")]
    [InlineData("one'apostrophe")]
    [InlineData("two''apostrophes")]
    [InlineData("'both ends'")]
    [InlineData("-leading-dash")]
    public void Build_ShellCharacters_PreservesEachPathAsOneWord(string segment)
    {
        var root = $"/mnt/c/{segment}";
        var folder = $"/home/owner/{segment}";
        var (command, _) = AgentLaunchCommand.Build(RunId, root, folder);
        const string word = """(?:'[^']*'|\\')+""";

        var match = Regex.Match(command!,
            "^MTG_DATA_DIR=(" + word + ") WSLENV=\"[^\"]+\" bash agent-skills/deckflow-agent/launch\\.sh "
            + RunId + " --private-dir (" + word + ")$");

        Assert.True(match.Success, command);
        Assert.Equal(root, DecodeShellWord(match.Groups[1].Value));
        Assert.Equal(folder, DecodeShellWord(match.Groups[2].Value));
    }

    /// <summary>Checks that unsupported paths return the appropriate reason.</summary>
    [Theory]
    [InlineData(@"\\host\share", "/private", "Studio cannot turn this run folder into a WSL path")]
    [InlineData("//host/share", "/private", "Studio cannot turn this run folder into a WSL path")]
    [InlineData("relative/root", "/private", "Studio cannot turn this run folder into a WSL path")]
    [InlineData("C:\\run\nroot", "/private", "Studio cannot turn this run folder into a WSL path")]
    [InlineData(@"C:\DeckFlow", @"\\host\share", "Studio cannot turn the private folder into a WSL path")]
    [InlineData(@"C:\DeckFlow", "-private", "Studio cannot turn the private folder into a WSL path")]
    [InlineData(@"C:\DeckFlow", @"D:\Program Files (x86)", "The private folder path contains a character the launcher does not accept")]
    public void Build_InvalidPath_ReturnsReasonWithoutCommand(string root, string folder, string reason)
    {
        var (command, message) = AgentLaunchCommand.Build(RunId, root, folder);

        Assert.Null(command);
        Assert.StartsWith(reason, message);
    }

    /// <summary>Checks that Studio refuses every character in the launcher's private-folder rejection pattern.</summary>
    [Fact]
    public void Build_LauncherRefusesCharacter_RefusesSameCharacter()
    {
        DirectoryInfo? root = new(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "DeckFlow.sln")))
        {
            root = root.Parent;
        }

        Assert.NotNull(root);
        var lines = File.ReadAllLines(Path.Combine(root.FullName, "agent-skills", "deckflow-agent", "launch.sh"));
        var failure = Array.FindIndex(lines, line => line.Contains("--private-dir contains characters that cannot safely be embedded"));
        Assert.True(failure > 0);
        var pattern = lines[failure - 1].Trim();
        Assert.EndsWith(")", pattern);
        var refused = pattern[..^1].Split('|').Select(part => part switch
        {
            @"*$'\n'*" => '\n',
            @"*$'\r'*" => '\r',
            ['*', '\'', var character, '\'', '*'] => character,
            _ => throw new InvalidOperationException($"Unexpected launcher pattern: {part}")
        });

        foreach (var character in refused)
        {
            Build_RefusedPrivateFolderCharacter_ReturnsReasonWithoutCommand(character);
        }
    }

    /// <summary>Checks that a refused character suppresses the command after path conversion.</summary>
    [Theory]
    [MemberData(nameof(RefusedPrivateFolderCharacters))]
    public void Build_RefusedPrivateFolderCharacter_ReturnsReasonWithoutCommand(char character)
    {
        var (command, message) = AgentLaunchCommand.Build(RunId, @"C:\DeckFlow", $"/private/a{character}b");

        Assert.Null(command);
        Assert.Equal("The private folder path contains a character the launcher does not accept. Change AgentWorkbench:AgentPrivateDir and restart Studio.",
            message);
    }

    [Theory]
    [MemberData(nameof(ControlCharacters))]
    public void Build_ControlCharacterInPrivateFolder_ReturnsRefusalForEachPosition(char character)
    {
        foreach (var folder in new[] { $"{character}/private", $"/pri{character}vate", $"/private{character}" })
        {
            var (command, message) = AgentLaunchCommand.Build(RunId, "/run", folder);

            Assert.Null(command);
            Assert.StartsWith("The private folder path contains a character the launcher does not accept.", message);
        }
    }

    [Theory]
    [InlineData('\u061c')]
    [InlineData('\u200e')]
    [InlineData('\u200f')]
    [InlineData('\u202a')]
    [InlineData('\u202b')]
    [InlineData('\u202c')]
    [InlineData('\u202d')]
    [InlineData('\u202e')]
    [InlineData('\u2066')]
    [InlineData('\u2067')]
    [InlineData('\u2068')]
    [InlineData('\u2069')]
    public void Build_BidirectionalControlInPath_ReturnsRefusalWithoutCommand(char character)
    {
        Build_RefusedPrivateFolderCharacter_ReturnsReasonWithoutCommand(character);
        Build_InvalidPath_ReturnsReasonWithoutCommand($"/run{character}root", "/private",
            "Studio cannot turn this run folder into a WSL path");
    }

    [Theory]
    [InlineData('\u200c')]
    [InlineData('\u200d')]
    [InlineData('\u00ad')]
    public void Build_NonBidirectionalFormatCharacterInPaths_PreservesBothPaths(char character)
    {
        var runRoot = $"/run{character}root";
        var privateDir = $"/private{character}folder";

        var (command, message) = AgentLaunchCommand.Build(RunId, runRoot, privateDir);

        Assert.Null(message);
        Assert.NotNull(command);
        Assert.StartsWith($"MTG_DATA_DIR='{runRoot}' ", command, StringComparison.Ordinal);
        Assert.EndsWith($" --private-dir '{privateDir}'", command, StringComparison.Ordinal);
    }

    [Fact]
    public void Build_SupplementaryCharacterInPaths_PreservesBothPaths()
    {
        const string runRoot = "/run\U0001F600root";
        const string privateDir = "/private\U0001F600folder";

        var (command, message) = AgentLaunchCommand.Build(RunId, runRoot, privateDir);

        Assert.Null(message);
        Assert.NotNull(command);
        Assert.StartsWith($"MTG_DATA_DIR='{runRoot}' ", command, StringComparison.Ordinal);
        Assert.EndsWith($" --private-dir '{privateDir}'", command, StringComparison.Ordinal);
    }

    [Fact]
    public void Build_PrivateFolderIsOnlyATab_ReturnsRefusalWithoutCommand()
    {
        Build_InvalidPath_ReturnsReasonWithoutCommand("/run", "\t",
            "The private folder path contains a character the launcher does not accept.");
    }

    [Theory]
    [InlineData('\t')]
    [InlineData('\u001b')]
    [InlineData('\u0015')]
    public void Build_ControlCharacterInRunRoot_ReturnsReasonWithoutCommand(char character)
    {
        Build_InvalidPath_ReturnsReasonWithoutCommand($"/run{character}root", "/private",
            "Studio cannot turn this run folder into a WSL path");
    }

    [Theory]
    [InlineData('\t')]
    [InlineData('\u001b')]
    [InlineData('\u0015')]
    public void ToWslPath_ControlCharacterInCheckout_ReturnsNull(char character)
    {
        Assert.Null(AgentLaunchCommand.ToWslPath($"/checkout{character}path"));
    }

    /// <summary>Checks that the same path text yields the same command before and after folder creation.</summary>
    [Fact]
    public void Build_FoldersCreatedAfterFirstCall_ReturnsSameCommand()
    {
        var parent = Directory.CreateTempSubdirectory("deckflow-launch-");
        try
        {
            var root = Path.Combine(parent.FullName, "run-root");
            var folder = Path.Combine(parent.FullName, "private");
            Assert.False(Directory.Exists(root));
            Assert.False(Directory.Exists(folder));

            var missing = AgentLaunchCommand.Build(RunId, root, folder);
            Assert.NotNull(missing.Command);
            Assert.Null(missing.Message);

            Directory.CreateDirectory(root);
            Directory.CreateDirectory(folder);
            Assert.Equal(missing, AgentLaunchCommand.Build(RunId, root, folder));
        }
        finally
        {
            parent.Delete(recursive: true);
        }
    }

    /// <summary>Checks that an invalid ID cannot enter the shell command.</summary>
    [Fact]
    public void Build_InvalidRunId_ReturnsReasonWithoutCommand()
    {
        var (command, message) = AgentLaunchCommand.Build("run; echo injected", @"C:\DeckFlow", "/private");

        Assert.Null(command);
        Assert.Equal("Studio cannot build the command because the run ID is invalid.", message);
    }

    private static string DecodeShellWord(string word) =>
        string.Concat(Regex.Matches(word, """'([^']*)'|\\(')""")
            .Select(part => part.Groups[1].Success ? part.Groups[1].Value : part.Groups[2].Value));
}
