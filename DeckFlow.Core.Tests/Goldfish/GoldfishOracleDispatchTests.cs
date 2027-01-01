using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Protects the reviewed set of exact Oracle comparisons during the card migration.</summary>
public sealed class GoldfishOracleDispatchTests
{
    [Theory]
    [InlineData("card.OracleText == Blink")]
    [InlineData("card.OracleText is not (Blink or BounceOne)")]
    [InlineData("line is \"When this land enters, you gain 1 life.\"")]
    [InlineData("text.Equals(\"Lands you control enter untapped\", StringComparison.OrdinalIgnoreCase)")]
    [InlineData("if (HasOracleLine(card, Ability))")]
    [InlineData("return card.OracleText switch")]
    [InlineData("instruction switch")]
    [InlineData("ControlsDoctorCard(DoctorName)")]
    [InlineData("ability.Equals(\"Discard a card: Add {B}\", StringComparison.OrdinalIgnoreCase)")]
    [InlineData("clause.Equals(SwanBird, StringComparison.OrdinalIgnoreCase)")]
    [InlineData("condition.Equals(\"you gain life\", StringComparison.OrdinalIgnoreCase)")]
    [InlineData("sentence.Equals(Payment, StringComparison.Ordinal)")]
    [InlineData("card.OracleText.Contains(FlareAlternative, StringComparison.OrdinalIgnoreCase)")]
    [InlineData("card.OracleText.StartsWith(\"Whenever you draw\", StringComparison.Ordinal)")]
    [InlineData("ability == GhostCounselDrain")]
    [InlineData("condition == \"you discard a card\" && subject == \"feast of sanity\"")]
    [InlineData("clause is not (First or Second)")]
    [InlineData("return subject switch")]
    public void Capture_Dispatch_RequiresReview(string line)
    {
        Assert.Contains(line, Capture([line]));
    }

    [Fact]
    public void Capture_ProseAndUnrelatedPropertyNames_IgnoresBoth()
    {
        string[] lines =
        [
            "const string Count = \"Some other rule.\";",
            "return card.OracleText == \"Count\" && effects.Count == 1;",
            "throw Invalid(\"line is not wholly unread\");",
        ];
        Assert.Equal([lines[1]], Capture(lines));
    }

    [Fact]
    public void Capture_ComparisonAfterNormalizingText_TracksReferencedConstant()
    {
        string[] lines =
        [
            "const string Wording = \"New wording\";",
            "return text.Trim().Equals(Wording, StringComparison.Ordinal);",
        ];
        Assert.Equal(lines, Capture(lines));
    }

    [Fact]
    public void Capture_TupleSwitch_TracksArmAndWording()
    {
        string[] code =
        [
            "const string Draw = \"Draw a card.\";",
            "return (timing, text) switch",
            "{",
            "(Trigger.Resolution, Draw) => true,",
            "_ => false,",
            "};",
        ];
        var original = Capture(code);
        Assert.Equal(code, original);
        code[0] = "const string Draw = \"Draw two cards.\";";
        Assert.NotEqual(original, Capture(code));
    }

    [Fact]
    public void Capture_NewArmAndChangedAlias_TracksBoth()
    {
        string[] code =
        [
            "const string Blink = \"New wording.\";",
            "return card.OracleText switch",
            "{",
            "    Blink => true,",
            "    _ => false,",
            "};",
            "var unrelated = 0;",
        ];
        var actual = Capture(code);
        Assert.Contains(code[0], actual);
        Assert.Contains("Blink => true,", actual);
        Assert.DoesNotContain(code[^1], actual);
    }

    [Fact]
    public void Capture_MultilineComparison_PreservesCompleteOperandAndDuplicates()
    {
        string[] lines = ["if (text.Equals(", "\"Some text\" +", "\" and more.\", StringComparison.Ordinal))"];
        var actual = Capture([.. lines, .. lines]);
        Assert.Equal([.. lines, .. lines], actual);
    }

    [Fact]
    public void Production_OracleDispatch_MatchesReviewedExpressions()
    {
        string tests = TestFolder();
        string root = Path.GetFullPath(Path.Combine(tests, "..", "..", "DeckFlow.Core", "Goldfish"));
        string fixture = Path.Combine(tests, "Fixtures", "goldfish-oracle-dispatch.txt");
        var code = new List<string>();
        var sources = Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(root, file).Replace('\\', '/')).Order(StringComparer.Ordinal);
        foreach (string source in sources)
        {
            foreach (string line in File.ReadLines(Path.Combine(root, source)).Select(line => line.Trim()))
            {
                if (line.Length != 0 && !line.StartsWith("//", StringComparison.Ordinal))
                {
                    code.Add(source + "\t" + line);
                }
            }
        }

        string[] actual = Capture(code.ToArray());
        if (Environment.GetEnvironmentVariable("GOLDFISH_RECORD_DISPATCH") == "1")
        {
            File.WriteAllText(fixture, string.Join("\n", actual) + "\n");
            Assert.Fail($"Recorded {actual.Length} lines at {fixture}. Review the diff against the native inventory.");
        }
        Assert.Equal(File.ReadAllLines(fixture), actual);
    }

    private static string TestFolder([CallerFilePath] string file = "") => Path.GetDirectoryName(file)!;

    // Keep whole expressions, including alternatives and duplicate calls. A matching
    // fragment alone would allow a changed condition containing the original text.
    private static readonly Regex Dispatch = new(
        @"\b(?:OracleText|text|line|ability|clause|sentence|condition|subject|instruction)\b"
        + @"(?:.*\bswitch$|\s*(?:==|!=|is(?: not)?)\s*(?=[""(A-Z])|[^;]*?\.(?:Equals|Contains|StartsWith|EndsWith)\()"
        + @"|\b(?:HasOracleLine|Controls\w*)\s*\((?!\w+ \w+[,\)])");
    private static readonly Regex Continuation = new(@"(?:^|\t)\s*(?:\+|or\s+"")");
    private static readonly Regex Constant = new(@"\bconst string (\w+)\s*=");
    // Skip quoted words before looking for constants like Blink in a comparison.
    private static readonly Regex Identifier = new(@"""(?:\\.|[^""\\])*""|(?<!\.)\b([A-Z]\w*)\b");

    private static string[] Capture(string[] code)
    {
        var selected = new bool[code.Length];
        var symbols = new HashSet<string>();
        bool inSwitch = false;
        bool continuation = false;
        for (int i = 0; i < code.Length; i++)
        {
            string line = code[i].Trim();
            if (!inSwitch && !continuation && !Dispatch.IsMatch(line))
            {
                continue;
            }

            selected[i] = true;
            foreach (Match word in Identifier.Matches(line))
            {
                if (word.Groups[1].Success)
                {
                    symbols.Add(word.Groups[1].Value);
                }
            }

            inSwitch = (inSwitch || line.EndsWith(" switch", StringComparison.Ordinal)) && !line.EndsWith("};", StringComparison.Ordinal);
            continuation = line.EndsWith('(') || line.EndsWith('+') || line.EndsWith(',')
                || (i + 1 < code.Length && Continuation.IsMatch(code[i + 1]));
        }

        // Constants can be declared in another partial or referenced from a different class.
        return code.Where((line, index) => selected[index]
            || (Constant.Match(line) is { Success: true } declaration && symbols.Contains(declaration.Groups[1].Value)))
            .Select(line => line.Trim()).ToArray();
    }
}
