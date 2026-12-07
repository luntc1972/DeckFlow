using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace DeckFlow.Core.Tests;

public sealed class RealCreatorNameGuardTests
{
    private static readonly string[] BannedNameSha256 =
    [
        "aee4a74c4c860f24e2a24521f8e8ba8840b2c9aa9157b7aaeb673141b1496297",
        "0b44a0643e5977e0329f914377321179e6e7e32828351e11ed957811cebdb174",
        "5bd87d232d1a83e3edd2c9e6dc4a2596583c7468a64f498eb38c89a6997f401c",
        "5ffb5f1ab7714c7b8ac5b6c9e225a66b51dafc5c80ffb00f19a5f199ef62779f",
    ];

    [Fact]
    public void TrackedFiles_ContainNoKnownRealCreatorNames()
    {
        var root = GetRepoRoot(AppContext.BaseDirectory);
        var hits = FindHits(root, BannedNameSha256);
        Assert.True(hits.Count == 0, string.Join(Environment.NewLine, hits));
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
            Assert.Equal(["amber-lantern-new.txt:1"], FindHits(root, [Hash("amber lantern")]));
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

    private static IReadOnlyList<string> FindHits(string root, IReadOnlyList<string> hashes)
    {
        var hits = new List<string>();
        foreach (var path in EnumerateFiles(root))
        {
            if (path == "docs/release-notes.md"
                || path.StartsWith("docs/research/", StringComparison.Ordinal)
                || path.StartsWith("docs/decisions/", StringComparison.Ordinal)
                || path.StartsWith("DeckFlow.Web/Data/", StringComparison.Ordinal))
            {
                continue;
            }

            var data = File.ReadAllBytes(Path.Combine(root, path));
            if (data.Contains((byte)0))
            {
                continue;
            }

            var applicable = path.Contains(".Tests/", StringComparison.Ordinal)
                || path.StartsWith("docs/", StringComparison.Ordinal)
                || path.Contains("/Fixtures/", StringComparison.OrdinalIgnoreCase)
                || path.StartsWith("tests/", StringComparison.OrdinalIgnoreCase)
                ? hashes
                : hashes.Where(h => h != BannedNameSha256[2]).ToArray();

            if (Matches(path, applicable))
            {
                hits.Add($"{path}:1");
            }

            using var reader = new StringReader(Encoding.UTF8.GetString(data));
            var lineNumber = 0;
            while (reader.ReadLine() is { } line)
            {
                lineNumber++;
                if (Matches(line, applicable))
                {
                    hits.Add($"{path}:{lineNumber}");
                }
            }
        }

        return hits;
    }

    private static bool Matches(string text, IReadOnlyList<string> hashes)
    {
        var words = Regex.Split(text.ToLowerInvariant(), @"[^\p{L}\p{N}]+")
            .Where(word => word.Length > 0).ToArray();
        for (var i = 0; i < words.Length; i++)
        {
            for (var length = 1; length <= 4 && i + length <= words.Length; length++)
            {
                if (hashes.Contains(Hash(string.Join(" ", words, i, length))))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static string Hash(string value) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private static IReadOnlyList<string> EnumerateFiles(string root) =>
        Git(root, "ls-files", "-z", "--cached", "--others", "--exclude-standard")
            .Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.Ordinal)
            .Where(path => File.Exists(Path.Combine(root, path)))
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
