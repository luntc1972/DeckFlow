using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Tracks explicit card dispatch while native behavior moves into definitions.</summary>
public sealed class GoldfishNativeInventoryTests
{
    [Theory]
    [InlineData("if (card.Name == \"New Card\")")]
    [InlineData("ControlsCounsel(\"New Card\")")]
    [InlineData("ControlsDoctorCard(\"New Card\")")]
    [InlineData("payoff == \"New Card\"")]
    [InlineData("case \"New Card\":")]
    [InlineData("\"New Card\" => true,")]
    [InlineData("const string Key = \"New Card\";")]
    [InlineData("card.Name is \"Existing Card\" or \"New Card\"")]
    [InlineData("combo.CardNames.Contains(\"New Card\")")]
    [InlineData("if (\"New Card\" == candidate.Name)")]
    [InlineData("FindReadyPiece(player, \"New Card\");")]
    [InlineData("[\"New Card\"] = [\"{T}:\"]")]
    [InlineData("FindReadyPiece(player, \"Existing Card\");")]
    [InlineData("card.Name.Equals(\"New Card\", StringComparison.Ordinal)")]
    public void FindReferences_DispatchOrKnownName_FindsCard(string line)
    {
        string expected = line.Contains("New Card", StringComparison.Ordinal) ? "New Card" : "Existing Card";
        Assert.Contains(expected, FindReferences(line, new HashSet<string> { "Existing Card" }));
    }

    [Theory]
    [InlineData("// card.Name == \"New Card\"")]
    [InlineData("card.CreatureSubtypes.Contains(\"Elf\")")]
    [InlineData("var name = card.Name;")]
    [InlineData("subject.Equals(\"this creature\", StringComparison.OrdinalIgnoreCase)")]
    public void FindReferences_NonDispatch_IgnoresLine(string line)
    {
        Assert.Empty(FindReferences(line, new HashSet<string>()));
    }

    [Fact]
    public void FindReferences_NormalizedSubject_FindsUnregisteredAndKnownCards()
    {
        const string line = "subject == \"new card\" || subject == \"known card\"";
        var cards = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Known Card" };
        Assert.Equal(["new card", "Known Card"], FindReferences(line, cards));
    }

    [Fact]
    public void HasAnchor_OnlyConstantDeclarationRemains_Fails()
    {
        Assert.False(HasAnchor(["private const string Blink = \"Blink text.\";"], "Blink"));
        Assert.True(HasAnchor(["if (card.OracleText == Blink)"], "Blink"));
    }

    [Fact]
    public void HasAnchor_RepeatedBranch_RequiresExactLineCount()
    {
        const string check = "if (card.OracleText == Blink)";
        Assert.True(HasAnchor([check, check], "2x Blink"));
        Assert.False(HasAnchor([check], "2x Blink"));
        Assert.False(HasAnchor([check, check], "Blink"));
    }

    [Fact]
    public void Inventory_ProductionCardReferences_MatchesReviewedBaseline()
    {
        string testFolder = TestFolder();
        string repo = Path.GetFullPath(Path.Combine(testFolder, "..", ".."));
        string root = Path.Combine(repo, "DeckFlow.Core", "Goldfish");
        string inventory = Path.Combine(repo, "docs", "goldfish-native-inventory.tsv");
        var anchors = new Dictionary<string, List<string>>();
        var expected = new Dictionary<(string Source, string Card), int>();
        string[] categories = ["activation", "combo", "continuous", "land", "mana", "ownership", "policy",
            "profile", "replacement", "resolution", "response", "targeting", "trigger"];
        var decisions = new HashSet<(string Source, string Card, string Behavior)>();
        var cards = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // The count covers the file, including repeated branches for the same ability.
        using var lines = File.ReadLines(inventory).GetEnumerator();
        Assert.True(lines.MoveNext());
        Assert.Equal("card\tcategory\tbehavior\tsource\tmechanic\ttest\tstatus\tfileLiterals\tanchor", lines.Current);
        while (lines.MoveNext())
        {
            string[] fields = lines.Current.Split('\t');
            Assert.Equal(9, fields.Length);
            Assert.DoesNotContain(fields, string.IsNullOrWhiteSpace);
            var key = (Source: fields[3], Card: fields[0]);
            Assert.True(decisions.Add((key.Source, key.Card, fields[2])), lines.Current);
            Assert.True(File.Exists(Path.Combine(root, key.Source)), key.Source);
            Assert.True(fields[5] == "missing" || File.Exists(Path.Combine(testFolder, fields[5])), fields[5]);
            Assert.Contains(fields[1], categories);
            Assert.Equal("open", fields[6]);
            cards.Add(key.Card);
            if (fields[8] != "-")
            {
                if (!anchors.TryGetValue(key.Source, out var snippets))
                {
                    anchors.Add(key.Source, snippets = []);
                }
                snippets.Add(fields[8]);
            }
            if (fields[7] == "-")
            {
                Assert.True(expected.ContainsKey(key), lines.Current);
                continue;
            }
            Assert.True(int.TryParse(fields[7], out int count) && count >= 0, lines.Current);
            Assert.True(count != 0 || fields[8] != "-", lines.Current);
            Assert.True(expected.TryAdd(key, count), lines.Current);
        }

        var actual = new Dictionary<(string Source, string Card), int>();
        foreach (string file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            string source = Path.GetRelativePath(root, file).Replace('\\', '/');
            var snippets = anchors.GetValueOrDefault(source) ?? [];
            string[] code = File.ReadAllLines(file).Where(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal)).ToArray();
            foreach (string snippet in snippets)
            {
                Assert.True(HasAnchor(code, snippet), $"{source} has a different number of matching lines for {snippet}");
            }
            foreach (string line in code)
            {
                foreach (string card in FindReferences(line, cards))
                {
                    var key = (source, card);
                    actual[key] = actual.GetValueOrDefault(key) + 1;
                }
            }
        }

        var differences = expected.Keys.Union(actual.Keys)
            .Where(key => expected.GetValueOrDefault(key) != actual.GetValueOrDefault(key))
            .Select(key => $"{key.Source} — {key.Card} expected {expected.GetValueOrDefault(key)}, found {actual.GetValueOrDefault(key)}").ToArray();
        Assert.True(differences.Length == 0, string.Join(Environment.NewLine, differences));
    }

    private static string TestFolder([CallerFilePath] string file = "") => Path.GetDirectoryName(file)!;

    private static bool HasAnchor(IEnumerable<string> code, string snippet)
    {
        int expected = 1;
        int separator = snippet.IndexOf("x ", StringComparison.Ordinal);
        if (separator > 0 && int.TryParse(snippet.AsSpan(0, separator), out int count))
        {
            expected = count;
            snippet = snippet[(separator + 2)..];
        }

        return expected > 0 && snippet.Length > 0 && code.Count(line => !line.Contains("const string ", StringComparison.Ordinal)
            && line.Contains(snippet, StringComparison.Ordinal)) == expected;
    }

    private static readonly Regex Literal = new("\"([^\"\\\\]+)\"");

    // Approximate unregistered names in common forms of dispatch. A source review still
    // has to follow aliases, helpers, flags and comparisons against ability text.
    private static readonly Regex Identity = new(
        @"\b(?:(?:subject|payoff)\s*==|(?:[cC]ard[Nn]ame|[Nn]ame)\s*(?:==|!=|is(?: not)?|\.Equals\())\s*$");
    private static readonly Regex Title = new(
        @"^\p{Lu}[\p{L}\d’'.,!-]+(?: (?:of|in|on|and|at|to|the|a|from|for|//|&|\p{Lu}[\p{L}\d’'.,!-]*))*(?<!\.)$");
    private static readonly Regex Before = new(
        @"(?:\bName:|\bcase|\bconst string \w+\s*=|\bCardNames\.Contains\(|\bControls\w*\(|\bFind\w*Piece\([^,]+,|\bor)\s*$");
    private static readonly Regex After = new(@"^\s*(?:=>|\]\s*=|or\b|(?:==|!=)\s*(?:\w+\.)*[Nn]ame\b)");

    private static IEnumerable<string> FindReferences(string line, HashSet<string> cards)
    {
        if (line.TrimStart().StartsWith("//", StringComparison.Ordinal))
        {
            yield break;
        }

        foreach (Match match in Literal.Matches(line))
        {
            string text = match.Groups[1].Value;
            if (cards.TryGetValue(text, out string? known))
            {
                yield return known;
            }
            else if (LooksLikeDispatch(line, match))
            {
                yield return text;
            }
        }
    }

    private static bool LooksLikeDispatch(string line, Match match)
    {
        string prefix = line[..match.Index];
        if (Identity.IsMatch(prefix))
        {
            return true;
        }

        // Subtype lists, keyword descriptors and the pilot's blank fixture use similar syntax.
        return Title.IsMatch(match.Groups[1].Value)
            && !prefix.Contains("CreatureSubtypes", StringComparison.Ordinal)
            && !prefix.Contains("GoldfishKeywordTable.Find", StringComparison.Ordinal)
            && !line.Contains("Name: \"Blank\", CastingCost", StringComparison.Ordinal)
            && (Before.IsMatch(prefix) || After.IsMatch(line[(match.Index + match.Length)..]));
    }
}
