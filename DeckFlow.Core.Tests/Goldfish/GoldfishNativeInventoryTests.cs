using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using DeckFlow.Core.Goldfish;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Rejects new card-specific dispatch, including references to bundled card faces.</summary>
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
    public void Inventory_ProductionCardReferences_NoExceptions()
    {
        string repo = Path.GetFullPath(Path.Combine(TestFolder(), "..", ".."));
        string root = Path.Combine(repo, "DeckFlow.Core", "Goldfish");
        string inventory = Path.Combine(repo, "docs", "goldfish-native-inventory.tsv");
        Assert.Equal("card\tcategory\tbehavior\tsource\tmechanic\ttest\tstatus\tfileLiterals\tanchor",
            Assert.Single(File.ReadLines(inventory)));

        // Include lower-cased comparisons, individual faces and lookups through aliases.
        var cards = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var assembly = typeof(GoldfishCardRules).Assembly;
        const string folder = "DeckFlow.Core.Goldfish.CardRules.";
        foreach (string path in assembly.GetManifestResourceNames().Where(path => path.StartsWith(folder, StringComparison.Ordinal)))
        {
            using var stream = assembly.GetManifestResourceStream(path)!;
            var definition = new GoldfishCardRuleReader(path, []).Read(stream, local: false)!;
            if (definition.Card is { Length: > 0 } name && definition.LandText is null
                && definition.ComboPolicy is null && definition.StackAbilities is null)
            {
                cards.Add(name);
                cards.UnionWith(name.Split(" // ", StringSplitOptions.None));
            }
        }
        Assert.NotEmpty(cards);

        var found = new List<string>();
        foreach (string file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            int number = 0;
            foreach (string line in File.ReadLines(file))
            {
                number++;
                foreach (string card in FindReferences(line, cards))
                {
                    found.Add($"{Path.GetRelativePath(root, file)}:{number} — {card}");
                }
            }
        }
        Assert.True(found.Count == 0, string.Join(Environment.NewLine, found));
    }

    private static string TestFolder([CallerFilePath] string file = "") => Path.GetDirectoryName(file)!;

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
