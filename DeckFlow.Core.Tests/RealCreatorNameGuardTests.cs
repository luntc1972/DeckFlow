using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace DeckFlow.Core.Tests;

public sealed class RealCreatorNameGuardTests
{
    private const string CardNameSha256 = "5bd87d232d1a83e3edd2c9e6dc4a2596583c7468a64f498eb38c89a6997f401c";
    private const string CompactCardNameSha256 = "d82a57bbce0221790d9c3f01bd3e8b523bbf503b2e8dc9ad005f1ba9562e3ec0";

    private static readonly string[] BannedNameSha256 =
    [
        "aee4a74c4c860f24e2a24521f8e8ba8840b2c9aa9157b7aaeb673141b1496297",
        "0b44a0643e5977e0329f914377321179e6e7e32828351e11ed957811cebdb174",
        CardNameSha256,
        "5ffb5f1ab7714c7b8ac5b6c9e225a66b51dafc5c80ffb00f19a5f199ef62779f",
    ];

    private static readonly (string Hash, int Length)[] CompactNameSha256 =
    [
        ("b87a8416f011ab68df7429a02d3569849802ac9942925fb1527ba7dfeae6093b", 15),
        ("4672aa9f0ad9338ef7cc27c1dbb0b94b35c9981f3ab94c5f5829a4857e4f2595", 9),
        (CompactCardNameSha256, 12),
        ("a2cfcd5add5e3ba3165727b1764eeb9dbac8f6e78bc6d8fd956d83390fb2f07b", 16),
    ];

    [Fact]
    public void TrackedFiles_ContainNoKnownRealCreatorNames()
    {
        var root = GetRepoRoot(AppContext.BaseDirectory);
        var hits = FindHits(root, BannedNameSha256, CompactNameSha256, CardNameSha256, CompactCardNameSha256);
        Assert.True(hits.Count == 0, string.Join(Environment.NewLine, hits));
    }

    [Fact]
    public void EnumerateFiles_IncludesLegacyBracketRetagRunbook()
    {
        var root = GetRepoRoot(AppContext.BaseDirectory);
        Assert.Contains("docs/ops/legacy-bracket-retag.md", EnumerateFiles(root));
    }

    [Fact]
    public void FindHits_SlashDelimitedPath_FlagsPath()
    {
        WithRepo(root =>
        {
            WriteFile(root, "fixtures/amber/lantern.txt", "");
            Assert.Single(FindHits(root, [Hash("amber lantern")]));
        });
    }

    [Fact]
    public void FindHits_UnstagedRename_OnlyFlagsExistingPath()
    {
        WithRepo(root =>
        {
            WriteFile(root, "amber-lantern.txt", "");
            Git(root, "add", ".");
            File.Move(Path.Combine(root, "amber-lantern.txt"), Path.Combine(root, "amber-lantern-new.txt"));
            Assert.Equal(["*** (path)"], FindHits(root, [Hash("amber lantern")]));
        });
    }

    [Fact]
    public void EnumerateFiles_ProjectDirectory_IncludesSiblingProject()
    {
        WithRepo(root =>
        {
            WriteFile(root, ".editorconfig", "");
            WriteFile(root, "DeckFlow.sln", "");
            WriteFile(root, "ProjectA/a.txt", "");
            WriteFile(root, "ProjectB/b.txt", "");
            Assert.Contains("ProjectB/b.txt", EnumerateFiles(GetRepoRoot(Path.Combine(root, "ProjectA"))));
        });
    }

    [Fact]
    public void FindHits_MultilineName_ReportsFirstTokenLine()
    {
        WithRepo(root =>
        {
            WriteFile(root, "fixture.txt", "intro\namber\nlantern");
            Assert.Equal(["fixture.txt:2"], FindHits(root, [Hash("amber lantern")]));
        });
    }

    [Fact]
    public void FindHits_CompactHandle_ReportsContentLine()
    {
        WithRepo(root =>
        {
            WriteFile(root, "fixture.txt", "https://example.test/@amberlanternchannel");
            Assert.Equal(["fixture.txt:1"], FindHits(root, [], [(Hash("amberlantern"), 12)]));
        });
    }

    [Fact]
    public void FindHits_SeparatedCompactNameWithAffixes_Matches()
    {
        WithRepo(root =>
        {
            WriteFile(root, "fixture.txt", "@amber_lanternchannel\ntheamber-lantern");
            Assert.Equal(["fixture.txt:1", "fixture.txt:2"], FindHits(root, [], [(Hash("amberlantern"), 12)]));
        });
    }

    [Fact]
    public void FindHits_CardName_OnlyMatchesTestPaths()
    {
        WithRepo(root =>
        {
            foreach (var path in new[] { "DeckFlow.Web/ts-tests/a.ts", "DeckFlow.Web/e2e/b.ts", "DeckFlow.Web/c.ts" })
            {
                WriteFile(root, path, "amber lantern\namberlanternchannel");
            }

            // Exercise the plain hash independently: the compact window also matches line 1.
            Assert.Equal(
                ["DeckFlow.Web/e2e/b.ts:1", "DeckFlow.Web/ts-tests/a.ts:1"],
                FindHits(root, [Hash("amber lantern")], cardHash: Hash("amber lantern")));

            Assert.Equal(
                ["DeckFlow.Web/e2e/b.ts:1", "DeckFlow.Web/e2e/b.ts:2", "DeckFlow.Web/ts-tests/a.ts:1", "DeckFlow.Web/ts-tests/a.ts:2"],
                FindHits(root, [Hash("amber lantern")], [(Hash("amberlantern"), 12)], Hash("amber lantern"), Hash("amberlantern")));
        });
    }

    [Fact]
    public void FindHits_PathMatch_RedactsEachMatchingSegment()
    {
        WithRepo(root =>
        {
            WriteFile(root, "fixtures/amber/lantern.txt", "amber lantern");
            Assert.Equal(
                ["fixtures/***/*** (path)", "fixtures/***/***:1"],
                FindHits(root, [Hash("amber lantern")]));
        });
    }

    [Fact]
    public void FindHits_BinaryPathMatch_ReportsRedactedPath()
    {
        WithRepo(root =>
        {
            WriteFile(root, "amber-lantern.bin", "\0");
            Assert.Equal(["*** (path)"], FindHits(root, [Hash("amber lantern")]));
        });
    }

    private static IReadOnlyList<string> FindHits(
        string root,
        IReadOnlyList<string> hashes,
        IReadOnlyList<(string Hash, int Length)>? compactHashes = null,
        string? cardHash = null,
        string? compactCardHash = null)
    {
        var hits = new List<string>();
        foreach (var path in EnumerateFiles(root))
        {
            var isTestPath = path.Contains(".Tests/", StringComparison.Ordinal)
                || path.StartsWith("docs/", StringComparison.Ordinal)
                || path.StartsWith("TestSupport/", StringComparison.Ordinal)
                || path.Contains("/Fixtures/", StringComparison.OrdinalIgnoreCase)
                || path.StartsWith("tests/", StringComparison.OrdinalIgnoreCase)
                || path.StartsWith("DeckFlow.Web/ts-tests/", StringComparison.Ordinal)
                || path.StartsWith("DeckFlow.Web/e2e/", StringComparison.Ordinal);
            var applicable = hashes.Where(h => isTestPath || h != cardHash).ToHashSet(StringComparer.Ordinal);
            var compact = (compactHashes ?? []).Where(h => isTestPath || h.Hash != compactCardHash)
                .GroupBy(h => h.Length)
                .ToDictionary(g => g.Key, g => g.Select(h => h.Hash).ToHashSet(StringComparer.Ordinal));

            var pathMatches = MatchRanges(path, applicable, compact).ToArray();
            var safePath = RedactPath(path, pathMatches);
            if (pathMatches.Length > 0)
            {
                hits.Add($"{safePath} (path)");
            }

            var data = File.ReadAllBytes(Path.Combine(root, path));
            if (data.Contains((byte)0))
            {
                continue;
            }

            var content = Encoding.UTF8.GetString(data);
            var line = 1;
            var offset = 0;
            var lastReported = 0;
            foreach (var match in MatchRanges(content, applicable, compact))
            {
                while (offset < match.Start)
                {
                    if (content[offset] == '\n' || (content[offset] == '\r'
                        && (offset + 1 == content.Length || content[offset + 1] != '\n')))
                    {
                        line++;
                    }

                    offset++;
                }

                if (line != lastReported)
                {
                    hits.Add($"{safePath}:{line}");
                    lastReported = line;
                }
            }
        }

        return hits;
    }

    private static IEnumerable<(int Start, int End)> MatchRanges(
        string text,
        HashSet<string> hashes,
        IReadOnlyDictionary<int, HashSet<string>> compact)
    {
        var tokens = Regex.Matches(text, @"[\p{L}\p{N}]+");
        var words = tokens.Select(token => token.Value.ToLowerInvariant()).ToArray();
        for (var i = 0; i < words.Length; i++)
        {
            for (var length = 1; length <= 4 && i + length <= words.Length; length++)
            {
                if (hashes.Contains(Hash(string.Join(" ", words, i, length))))
                {
                    var last = tokens[i + length - 1];
                    yield return (tokens[i].Index, last.Index + last.Length);
                }
            }

            var joined = string.Empty;
            for (var count = 1; count <= 4 && i + count <= words.Length; count++)
            {
                var previousLength = joined.Length;
                joined += words[i + count - 1];
                foreach (var (length, candidates) in compact)
                {
                    // Check only matches spanning the first and last token of this window.
                    var firstStart = Math.Max(0, previousLength - length + 1);
                    for (var start = firstStart; start < words[i].Length && start + length <= joined.Length; start++)
                    {
                        if (candidates.Contains(Hash(joined.Substring(start, length))))
                        {
                            var last = tokens[i + count - 1];
                            yield return (tokens[i].Index, last.Index + last.Length);
                            break;
                        }
                    }
                }
            }
        }
    }

    private static string RedactPath(string path, IReadOnlyList<(int Start, int End)> matches)
    {
        var offset = 0;
        var segments = path.Split('/');
        for (var i = 0; i < segments.Length; i++)
        {
            var end = offset + segments[i].Length;
            if (matches.Any(match => match.Start < end && match.End > offset))
            {
                segments[i] = "***";
            }

            offset = end + 1;
        }

        return string.Join("/", segments);
    }

    private static string Hash(string value) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private static IReadOnlyList<string> EnumerateFiles(string root) =>
        Git(root, "ls-files", "-z", "--cached", "--others", "--exclude-standard")
            .Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.Ordinal)
            .Where(path => path != "docs/release-notes.md"
                && !path.StartsWith("docs/research/", StringComparison.Ordinal)
                && !path.StartsWith("docs/decisions/", StringComparison.Ordinal)
                && !path.StartsWith("DeckFlow.Web/Data/", StringComparison.Ordinal)
                && !path.StartsWith("DeckFlow.Hosting/Data/", StringComparison.Ordinal)
                && File.Exists(Path.Combine(root, path)))
            .ToArray();

    private static string GetRepoRoot(string start)
    {
        var directory = new DirectoryInfo(start);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, ".editorconfig"))
                && File.Exists(Path.Combine(directory.FullName, "DeckFlow.sln")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Could not locate the repository root.");
    }

    private static string Git(string root, params string[] args)
    {
        var info = new ProcessStartInfo("git") { RedirectStandardOutput = true, UseShellExecute = false };
        info.ArgumentList.Add("-C");
        info.ArgumentList.Add(root);
        foreach (var arg in args)
        {
            info.ArgumentList.Add(arg);
        }

        using var process = Process.Start(info)!;
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
        return output;
    }

    private static void WithRepo(Action<string> action)
    {
        var root = Directory.CreateTempSubdirectory().FullName;
        try
        {
            Git(root, "init", "--quiet");
            action(root);
        }
        finally
        {
            // Git marks loose objects read-only on Windows.
            foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }

            Directory.Delete(root, true);
        }
    }

    private static void WriteFile(string root, string path, string content)
    {
        var fullPath = Path.Combine(root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        File.WriteAllText(fullPath, content);
    }
}
