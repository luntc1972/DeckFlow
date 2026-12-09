using DeckFlow.Core.Exporting;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Models;
using DeckFlow.Core.Normalization;
using DeckFlow.Core.Parsing;

namespace DeckFlow.Core.Tests;

/// <summary>
/// Validates exporter behavior across category and printing scenarios.
/// </summary>
public sealed class ExporterTests
{
    [Fact]
    public void DeltaExporter_OutputsBoardHeadersForNonMainboard()
    {
        var text = DeltaExporter.ToText(new List<DeckEntry>
        {
            new() { Name = "Atraxa, Praetors' Voice", NormalizedName = "atraxa, praetors' voice", Quantity = 1, Board = "commander" },
            new() { Name = "Counterspell", NormalizedName = "counterspell", Quantity = 2, Board = "sideboard" },
        });

        Assert.Contains("// Commander", text);
        Assert.Contains("// Sideboard", text);
    }

    [Fact]
    public void FullImportExporter_IncludesSideboardOnlyWhenRequested()
    {
        var source = new List<DeckEntry>
        {
            new() { Name = "Sideboard Card", NormalizedName = "sideboard card", Quantity = 1, Board = "sideboard" },
        };

        var defaultText = FullImportExporter.ToText(source, [], MatchMode.Loose, "Archidekt");
        var sideboardText = FullImportExporter.ToText(source, [], MatchMode.Loose, "Archidekt", includeSideboard: true);

        Assert.DoesNotContain("Sideboard Card", defaultText);
        Assert.Contains("// Sideboard", sideboardText);
        Assert.Contains("1 Sideboard Card [Sideboard]", sideboardText);
    }

    [Fact]
    public void DeltaExporter_IncludesPrintingWhenPresent()
    {
        var text = DeltaExporter.ToText(new List<DeckEntry>
        {
            new() { Name = "Destiny Spinner", NormalizedName = "destiny spinner", Quantity = 1, Board = "mainboard", SetCode = "thb", CollectorNumber = "168" },
        });

        Assert.Contains("1 Destiny Spinner (thb) 168", text);
    }

    [Fact]
    public void DeltaExporter_UsesDoubleSlashForArchidektDoubleFacedCards()
    {
        var text = DeltaExporter.ToText(new List<DeckEntry>
        {
            new() { Name = "Bridgeworks Battle / Tanglespan Bridgeworks", NormalizedName = "bridgeworks battle", Quantity = 1, Board = "mainboard", SetCode = "mh3", CollectorNumber = "249" },
        }, "Archidekt");

        Assert.Contains("1 Bridgeworks Battle // Tanglespan Bridgeworks (mh3) 249", text);
    }

    [Fact]
    public void DeltaExporter_KeepsCommanderTagForArchidekt()
    {
        var text = DeltaExporter.ToText(new List<DeckEntry>
        {
            new() { Name = "Bello, Bard of the Brambles", NormalizedName = "bello bard of the brambles", Quantity = 1, Board = "commander", SetCode = "blc", CollectorNumber = "1" },
        }, "Archidekt");

        Assert.Contains("1 Bello, Bard of the Brambles (blc) 1 [Commander]", text);
    }

    [Fact]
    public void DeltaExporter_EmitsMoxfieldTagsWhenTargetIsMoxfield()
    {
        var text = DeltaExporter.ToText(new List<DeckEntry>
        {
            new() { Name = "Bello, Bard of the Brambles", NormalizedName = "bello bard of the brambles", Quantity = 1, Board = "commander", SetCode = "blc", CollectorNumber = "1" },
            new() { Name = "Guardian Project", NormalizedName = "guardian project", Quantity = 1, Board = "mainboard", SetCode = "rna", CollectorNumber = "130", Category = "Draw,Ramp" },
        }, "Moxfield");

        Assert.DoesNotContain("// Commander", text);
        Assert.Contains("1 Bello, Bard of the Brambles (blc) 1", text);
        Assert.Contains("1 Guardian Project (rna) 130 #Draw #Ramp", text);
    }

    [Fact]
    public void MoxfieldTextExporter_WritesCommanderAndTags()
    {
        var text = MoxfieldTextExporter.ToText(new List<DeckEntry>
        {
            new() { Name = "Bello, Bard of the Brambles", NormalizedName = "bello bard of the brambles", Quantity = 1, Board = "commander", SetCode = "blc", CollectorNumber = "1" },
            new() { Name = "Guardian Project", NormalizedName = "guardian project", Quantity = 1, Board = "mainboard", SetCode = "rna", CollectorNumber = "130", Category = "Draw,Ramp" },
        });

        Assert.DoesNotContain("Commander:", text);
        Assert.Contains("1 Bello, Bard of the Brambles (blc) 1", text);
        Assert.Contains("1 Guardian Project (rna) 130 #Draw #Ramp", text);
    }

    [Fact]
    public void ToText_WithCommanderSection_WritesCommanderOnceAndPreservesMainFormatting()
    {
        var entries = new List<DeckEntry>
        {
            new() { Name = "Tymna the Weaver", NormalizedName = "tymna the weaver", Quantity = 1, Board = "commander" },
            new() { Name = "Sol Ring", NormalizedName = "sol ring", Quantity = 1, Board = "mainboard", SetCode = "cmm", CollectorNumber = "405", Category = "Ramp, Artifact", IsFoil = true }
        };

        var text = MoxfieldTextExporter.ToText(entries, includeCommanderSection: true);
        var mainText = MoxfieldTextExporter.ToText([entries[1]]);
        var expected = string.Join(Environment.NewLine, "Commander:", "1 Tymna the Weaver", "", mainText);

        Assert.Equal(expected, text);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ToText_WithCommanderSection_RoundTripsCommanderBoardsAndMainCount(bool hasPartner)
    {
        var entries = new List<DeckEntry>
        {
            new() { Name = "Tymna the Weaver", NormalizedName = "tymna the weaver", Quantity = 1, Board = "commander" },
            new() { Name = "Island", NormalizedName = "island", Quantity = 3, Board = "mainboard" },
            new() { Name = "Sol Ring", NormalizedName = "sol ring", Quantity = 1, Board = "mainboard" }
        };
        if (hasPartner)
        {
            entries.Add(new DeckEntry { Name = "Thrasios, Triton Hero", NormalizedName = "thrasios triton hero", Quantity = 1, Board = "commander" });
        }

        var text = MoxfieldTextExporter.ToText(entries, includeCommanderSection: true);
        var parsed = new MoxfieldParser().ParseText(text);

        Assert.Equal(4, parsed.Where(entry => entry.Board == "mainboard").Sum(entry => entry.Quantity));
        Assert.Equal(
            hasPartner ? new[] { "Thrasios, Triton Hero", "Tymna the Weaver" } : new[] { "Tymna the Weaver" },
            parsed.Where(entry => entry.Board == "commander").Select(entry => entry.Name));
    }

    [Fact]
    public void ToText_WithoutCommanders_OptInMatchesDefault()
    {
        var entries = new List<DeckEntry>
        {
            new() { Name = "Sol Ring", NormalizedName = "sol ring", Quantity = 1, Board = "mainboard" },
            new() { Name = "Counterspell", NormalizedName = "counterspell", Quantity = 1, Board = "maybeboard" }
        };

        Assert.Equal(MoxfieldTextExporter.ToText(entries), MoxfieldTextExporter.ToText(entries, includeCommanderSection: true));
    }

    [Fact]
    public void ToText_WithCommanderSection_WritesUnchangedMaybeboardAfterMain()
    {
        var entries = new List<DeckEntry>
        {
            new() { Name = "Tymna the Weaver", NormalizedName = "tymna the weaver", Quantity = 1, Board = "commander" },
            new() { Name = "Sol Ring", NormalizedName = "sol ring", Quantity = 1, Board = "mainboard" },
            new() { Name = "Counterspell", NormalizedName = "counterspell", Quantity = 1, Board = "maybeboard", SetCode = "mh2", CollectorNumber = "267", Category = "Interaction" }
        };

        var text = MoxfieldTextExporter.ToText(entries, includeCommanderSection: true);
        var expectedSuffix = string.Join(Environment.NewLine, "", "1 Sol Ring", "", "Maybeboard:", "1 Counterspell (mh2) 267 #Interaction");

        Assert.EndsWith(expectedSuffix, text);
        Assert.Equal("maybeboard", new MoxfieldParser().ParseText(text).Single(entry => entry.Name == "Counterspell").Board);
    }

    [Fact]
    public void FullImportExporter_PreservesArchidektCategoriesForExistingCards()
    {
        var moxfield = new MoxfieldParser().ParseText("""
            Commander
            1 Bello, Bard of the Brambles

            1 Guardian Project (pip) 727
            Sideboard
            1 Counterspell
            """);
        var archidekt = new ArchidektParser().ParseText("""
            1 Bello Bard of the Brambles (blb) 1 [Commander]
            1 Guardian Project (pip) 727 [Draw]
            """);

        var text = FullImportExporter.ToText(moxfield, archidekt, MatchMode.Loose);

        Assert.Contains("1 Bello, Bard of the Brambles (blb) 1 [Commander]", text);
        Assert.Contains("1 Guardian Project (pip) 727 [Draw]", text);
        Assert.DoesNotContain("// Maybeboard", text);
        Assert.DoesNotContain("Counterspell", text);
    }

    [Fact]
    public void FullImportExporter_PreservesTargetCommanderBoardWhenSourceIsMainboard()
    {
        var source = new List<DeckEntry>
        {
            new() { Name = "Bello, Bard of the Brambles", NormalizedName = "bello bard of the brambles", Quantity = 1, Board = "mainboard", SetCode = "BLC", CollectorNumber = "1" },
            new() { Name = "Bello, Bard of the Brambles", NormalizedName = "bello bard of the brambles", Quantity = 1, Board = "commander", SetCode = "BLC", CollectorNumber = "1" },
        };
        var target = new ArchidektParser().ParseText("1 Bello, Bard of the Brambles (blc) 1 [Commander,Draw]");

        var text = FullImportExporter.ToText(source, target, MatchMode.Loose);

        Assert.Contains("// Commander", text);
        Assert.Contains("1 Bello, Bard of the Brambles (blc) 1 [Commander,Draw]", text);
        Assert.DoesNotContain("// Mainboard\n1 Bello, Bard of the Brambles", text);
        Assert.Equal(1, text.Split("Bello, Bard of the Brambles", StringSplitOptions.None).Length - 1);
    }

    [Fact]
    public void FullImportExporter_MixedCaseBoards_PreservesTargetCommander()
    {
        var source = new List<DeckEntry>
        {
            new() { Name = "Kinnan, Bonder Prodigy", NormalizedName = "kinnan bonder prodigy", Quantity = 1, Board = "Mainboard", SetCode = "IKO", CollectorNumber = "192" },
        };
        var target = new List<DeckEntry>
        {
            source[0] with { Board = "Commander" },
        };

        var text = FullImportExporter.ToText(source, target, MatchMode.Loose, "Moxfield");

        Assert.StartsWith($"Commander{Environment.NewLine}1 Kinnan, Bonder Prodigy (IKO) 192", text);
        Assert.DoesNotContain("// Mainboard", text);
    }

    [Fact]
    public void FullImportExporter_MixedCaseBoards_DeduplicatesMainboard()
    {
        var source = new List<DeckEntry>
        {
            new() { Name = "Sol Ring", NormalizedName = "sol ring", Quantity = 1, Board = "mainboard", SetCode = "CMM", CollectorNumber = "396" },
        };
        source.Add(source[0] with { Board = "Mainboard" });

        var text = FullImportExporter.ToText(source, [], MatchMode.Loose, "Moxfield");

        Assert.Single(text.Split('\n'), line => line.Contains("Sol Ring", StringComparison.Ordinal));
    }

    [Fact]
    public void FullImportExporter_OmitsCategoriesWhenTargetIsMoxfield()
    {
        var source = new ArchidektParser().ParseText("""
            1 Bello, Bard of the Brambles (blc) 1 [Commander,Draw]
            1 Guardian Project (pip) 727 [Draw]
            """);
        var target = new MoxfieldParser().ParseText("""
            Commander:
            1 Bello, Bard of the Brambles (BLC) 1

            1 Guardian Project (PIP) 727
            """);

        var text = FullImportExporter.ToText(source, target, MatchMode.Loose, "Moxfield");

        Assert.DoesNotContain("// Commander", text);
        Assert.Contains("1 Bello, Bard of the Brambles (BLC) 1 #Draw", text);
        Assert.DoesNotContain("#Commander", text);
        Assert.Contains("1 Guardian Project (PIP) 727", text);
        Assert.DoesNotContain("[Draw]", text);
        Assert.Contains("#Draw", text);
    }

    /// <summary>
    /// Ensures source tags are favored when that sync mode is selected.
    /// </summary>
    [Fact]
    public void FullImportExporter_FavorsSourceTagsWhenRequested()
    {
        var source = new List<DeckEntry>
        {
            new() { Name = "Birds of Paradise", NormalizedName = "birds of paradise", Quantity = 1, Board = "mainboard", Category = "Ramp" },
        };
        var target = new List<DeckEntry>
        {
            new() { Name = "Birds of Paradise", NormalizedName = "birds of paradise", Quantity = 1, Board = "mainboard", Category = "Draw" },
        };

        var text = FullImportExporter.ToText(source, target, MatchMode.Loose, "Archidekt", categoryMode: CategorySyncMode.SourceTags);

        Assert.Contains("[Ramp]", text);
        Assert.DoesNotContain("[Draw]", text);
    }

    [Fact]
    public void FullImportExporter_NormalizesMoxfieldTagsWhenUsingSourceTags()
    {
        var source = new List<DeckEntry>
        {
            new()
            {
                Name = "Bello, Bard of the Brambles",
                NormalizedName = "bello bard of the brambles",
                Quantity = 1,
                Board = "commander",
                SetCode = "blc",
                CollectorNumber = "1",
                Category = "Commander{top},Ramp",
            },
        };
        var target = new List<DeckEntry>
        {
            new()
            {
                Name = "Bello, Bard of the Brambles",
                NormalizedName = "bello bard of the brambles",
                Quantity = 1,
                Board = "commander",
                SetCode = "blc",
                CollectorNumber = "1",
                Category = "Draw",
            },
        };

        var text = FullImportExporter.ToText(source, target, MatchMode.Loose, "Archidekt", categoryMode: CategorySyncMode.SourceTags);

        Assert.Contains("[Commander,Ramp]", text);
        Assert.DoesNotContain("{top}", text);
    }

    /// <summary>
    /// Combines categories from both sides without duplicating entries.
    /// </summary>
    [Fact]
    public void FullImportExporter_CombinesCategoriesWithoutDuplicates()
    {
        var source = new List<DeckEntry>
        {
            new() { Name = "Birds of Paradise", NormalizedName = "birds of paradise", Quantity = 1, Board = "mainboard", Category = "Ramp" },
        };
        var target = new List<DeckEntry>
        {
            new() { Name = "Birds of Paradise", NormalizedName = "birds of paradise", Quantity = 1, Board = "mainboard", Category = "Draw" },
        };

        var text = FullImportExporter.ToText(source, target, MatchMode.Loose, "Archidekt", categoryMode: CategorySyncMode.Combined);

        Assert.Contains("[Draw,Ramp]", text);
    }

    [Fact]
    public void FullImportExporter_WritesCutLabShapedArchidektFullList()
    {
        var source = new List<DeckEntry>
        {
            new() { Name = "Kinnan, Bonder Prodigy", NormalizedName = CardNormalizer.Normalize("Kinnan, Bonder Prodigy"), Quantity = 1, Board = "commander", SetCode = "iko", CollectorNumber = "192" },
            new() { Name = "Bridgeworks Battle / Tanglespan Bridgeworks", NormalizedName = CardNormalizer.Normalize("Bridgeworks Battle / Tanglespan Bridgeworks"), Quantity = 1, Board = "mainboard", SetCode = "mh3", CollectorNumber = "249", Category = "Lands" },
            new() { Name = "Forest", NormalizedName = CardNormalizer.Normalize("Forest"), Quantity = 98, Board = "mainboard", SetCode = "ktk", CollectorNumber = "258" },
        };

        var text = FullImportExporter.ToText(source, [], MatchMode.Loose, "Archidekt", categoryMode: CategorySyncMode.SourceTags);

        Assert.Contains("// Commander", text);
        Assert.Contains("1 Kinnan, Bonder Prodigy (iko) 192 [Commander]", text);
        Assert.Contains("// Mainboard", text);
        Assert.Contains("1 Bridgeworks Battle // Tanglespan Bridgeworks (mh3) 249 [Lands]", text);
        Assert.Contains("98 Forest (ktk) 258", text);
    }

    [Theory]
    [InlineData("Moxfield", true, "Commander\n1 Kinnan, Bonder Prodigy\n\nDeck\n99 Forest")]
    [InlineData("Moxfield", false, "// Mainboard\n99 Forest")]
    [InlineData("Archidekt", true, "// Commander\n1 Kinnan, Bonder Prodigy [Commander]\n\n// Mainboard\n99 Forest")]
    public void FullImportExporter_PreservesBoardContract(string targetSystem, bool hasCommander, string expected)
    {
        var source = new MoxfieldParser().ParseText(hasCommander
            ? "Commander\n1 Kinnan, Bonder Prodigy\n\nDeck\n99 Forest"
            : "Deck\n99 Forest");

        var text = FullImportExporter.ToText(source, [], MatchMode.Loose, targetSystem);

        Assert.Equal(expected.Replace("\n", Environment.NewLine), text);
    }

    [Fact]
    public void FullImportExporter_MoxfieldRoundTrip_PreservesBothCommanders()
    {
        var parser = new MoxfieldParser();
        var source = parser.ParseText("Commander\n1 Tymna the Weaver\n1 Thrasios, Triton Hero\n\nDeck\n98 Forest");

        var text = FullImportExporter.ToText(source, [], MatchMode.Loose, "Moxfield");
        var imported = parser.ParseText(text);

        Assert.Equal(2, imported.Count(entry => entry.Board == "commander"));
        Assert.Contains(imported, entry => entry.Board == "commander" && entry.Name == "Tymna the Weaver");
        Assert.Contains(imported, entry => entry.Board == "commander" && entry.Name == "Thrasios, Triton Hero");
        Assert.Contains(imported, entry => entry.Board == "mainboard" && entry.Name == "Forest" && entry.Quantity == 98);
    }

    [Fact]
    public void FullImportExporter_MoxfieldCapitalizedBoards_PreservesBoardContract()
    {
        var source = new List<DeckEntry>
        {
            new() { Name = "Forest", NormalizedName = "forest", Quantity = 99, Board = "Mainboard" },
            new() { Name = "Kinnan, Bonder Prodigy", NormalizedName = "kinnan bonder prodigy", Quantity = 1, Board = "Commander" },
        };

        var text = FullImportExporter.ToText(source, [], MatchMode.Loose, "Moxfield");

        Assert.Equal("Commander\n1 Kinnan, Bonder Prodigy\n\nDeck\n99 Forest".Replace("\n", Environment.NewLine), text);
    }

    [Fact]
    public void FullImportExporter_MoxfieldWithoutCommander_PreservesAllBoardHeaders()
    {
        var source = new List<DeckEntry>
        {
            new() { Name = "Forest", NormalizedName = "forest", Quantity = 99, Board = "mainboard" },
            new() { Name = "Sol Ring", NormalizedName = "sol ring", Quantity = 1, Board = "sideboard" },
            new() { Name = "Arcane Signet", NormalizedName = "arcane signet", Quantity = 1, Board = "maybeboard" },
        };

        var text = FullImportExporter.ToText(source, [], MatchMode.Loose, "Moxfield", includeSideboard: true);

        Assert.Equal("// Mainboard\n99 Forest\n\n// Maybeboard\n1 Arcane Signet\n\n// Sideboard\n1 Sol Ring".Replace("\n", Environment.NewLine), text);
    }
}
