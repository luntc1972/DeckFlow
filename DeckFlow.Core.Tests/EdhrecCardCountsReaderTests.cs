using System.Reflection;
using DeckFlow.Core.Integration.Scryfall;
using DeckFlow.Core.Research;

namespace DeckFlow.Core.Tests;

/// <summary>
/// Covers the streaming EDHREC bulk card-count reader and its denominator gate.
/// </summary>
public sealed class EdhrecCardCountsReaderTests : IDisposable
{
    private readonly string _tempDirectory;

    public EdhrecCardCountsReaderTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "DeckFlow.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDirectory);
    }

    [Fact]
    public void ReadDistinctCardNames_ReturnsEachDistinctCardOnce_AndCountsMalformedRows()
    {
        string csvPath = WriteTempFile(
            "edhrec.csv",
            """
            commander,card,count
            Alpha,Sol Ring,4
            Beta,Sol Ring,5
            Alpha,Arcane Signet,3
            Broken,OnlyTwoColumns
            Gamma,Lightning Greaves,not-a-number
            """);

        IReadOnlyCollection<string> distinctCards = EdhrecCardCountsReader.ReadDistinctCardNames(csvPath, out int malformedRows);

        Assert.Equal(2, malformedRows);
        Assert.Equal(
            new[] { "Arcane Signet", "Sol Ring" },
            distinctCards.OrderBy(card => card, StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public void ReadDistinctCardNames_PreservesQuotedCommaBearingNames()
    {
        string csvPath = WriteTempFile(
            "edhrec.csv",
            """
            commander,card,count
            "Adrix and Nev, Twincasters","Fire // Ice",365
            "Adrix and Nev, Twincasters","Boros Signet",200
            """);

        IReadOnlyCollection<string> distinctCards = EdhrecCardCountsReader.ReadDistinctCardNames(csvPath, out int malformedRows);

        Assert.Equal(0, malformedRows);
        Assert.Contains("Fire // Ice", distinctCards);
        Assert.Contains("Boros Signet", distinctCards);
    }

    [Fact]
    public void ReadSoloDenominators_UsesSoloRowsOnly()
    {
        string csvPath = WriteTempFile(
            "averages.csv",
            """
            commander,commander2,oracle_id,oracle_id2,avg_creature,avg_instant,avg_sorcery,avg_artifact,avg_enchantment,avg_battle,avg_planeswalker,avg_nonbasicland,avg_basicland,avg_land,number_decks
            Solo Commander,,id-1,,30,10,10,8,5,0,1,24,10,34,120
            Solo Commander,Partner Friend,id-1,id-2,29,9,10,8,5,0,1,23,10,33,999
            Other Commander,,id-3,,28,8,8,7,4,0,1,22,11,33,80
            """);

        IReadOnlyDictionary<string, long> denominators = EdhrecCardCountsReader.ReadSoloDenominators(csvPath);

        Assert.Equal(2, denominators.Count);
        Assert.Equal(120L, denominators["Solo Commander"]);
        Assert.Equal(80L, denominators["Other Commander"]);
    }

    [Fact]
    public void ReadSoloDenominators_PreservesQuotedCommaBearingCommanderNames()
    {
        string csvPath = WriteTempFile(
            "averages.csv",
            """
            commander,commander2,oracle_id,oracle_id2,avg_creature,avg_instant,avg_sorcery,avg_artifact,avg_enchantment,avg_battle,avg_planeswalker,avg_nonbasicland,avg_basicland,avg_land,number_decks
            "Adrix and Nev, Twincasters",,id-1,,30,10,10,8,5,0,1,24,10,34,120
            "Adrix and Nev, Twincasters",Esior,id-1,id-2,29,9,10,8,5,0,1,23,10,33,999
            """);

        IReadOnlyDictionary<string, long> denominators = EdhrecCardCountsReader.ReadSoloDenominators(csvPath);

        Assert.Equal(120L, denominators["Adrix and Nev, Twincasters"]);
        Assert.Single(denominators);
    }

    [Fact]
    public void Accumulate_SkipsCommandersWithoutSoloDenominators_AndRecordsThem()
    {
        string csvPath = WriteTempFile(
            "edhrec.csv",
            """
            commander,card,count
            Missing Commander,Sol Ring,5
            Missing Commander,Arcane Signet,4
            """);

        var cardRoles = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
        {
            ["Sol Ring"] = new[] { "ramp" },
            ["Arcane Signet"] = new[] { "ramp" },
        };

        EdhrecBulkGridResult result = EdhrecCardCountsReader.Accumulate(
            csvPath,
            new Dictionary<string, long>(StringComparer.Ordinal),
            cardRoles,
            new[] { "ramp" });

        Assert.Null(result.Failure);
        Assert.Empty(result.Commanders);
        Assert.Equal(new[] { "Missing Commander" }, result.MissingDenominators);
        Assert.Empty(result.DenominatorMismatches);
        Assert.Equal(2, result.RowsRead);
    }

    [Fact]
    public void Accumulate_JoinsQuotedCommaBearingCommanderNames_ToSoloDenominators()
    {
        string averagesCsvPath = WriteTempFile(
            "averages.csv",
            """
            commander,commander2,oracle_id,oracle_id2,avg_creature,avg_instant,avg_sorcery,avg_artifact,avg_enchantment,avg_battle,avg_planeswalker,avg_nonbasicland,avg_basicland,avg_land,number_decks
            "Adrix and Nev, Twincasters",,id-1,,30,10,10,8,5,0,1,24,10,34,120
            """);
        string edhrecCsvPath = WriteTempFile(
            "edhrec.csv",
            """
            commander,card,count
            "Adrix and Nev, Twincasters",Sol Ring,60
            "Adrix and Nev, Twincasters",Arcane Signet,30
            """);

        IReadOnlyDictionary<string, long> denominators = EdhrecCardCountsReader.ReadSoloDenominators(averagesCsvPath);
        var cardRoles = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
        {
            ["Sol Ring"] = new[] { "ramp" },
            ["Arcane Signet"] = new[] { "ramp" },
        };

        EdhrecBulkGridResult result = EdhrecCardCountsReader.Accumulate(
            edhrecCsvPath,
            denominators,
            cardRoles,
            new[] { "ramp" });

        Assert.Null(result.Failure);
        Assert.Empty(result.MissingDenominators);

        EdhrecBulkCommanderTotals commander = Assert.Single(result.Commanders);
        Assert.Equal("Adrix and Nev, Twincasters", commander.Commander);
        Assert.Equal(120L, commander.Denominator);
        Assert.Equal(2, commander.RowsConsumed);
        Assert.Equal(0.75d, commander.TotalInclusionRate, precision: 6);
        Assert.Equal(0.75d, commander.ExpectedByRole["ramp"], precision: 6);
    }

    [Fact]
    public void Accumulate_RecordsMalformedRowLineNumber_FieldCount_AndExcerpt()
    {
        string csvPath = WriteTempFile(
            "edhrec.csv",
            """
            commander,card,count
            Healthy Commander,Sol Ring,3
            Broken,OnlyTwoColumns
            Healthy Commander,Arcane Signet,2
            """);

        var denominators = new Dictionary<string, long>(StringComparer.Ordinal)
        {
            ["Healthy Commander"] = 10,
        };
        var cardRoles = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
        {
            ["Sol Ring"] = new[] { "ramp" },
            ["Arcane Signet"] = new[] { "ramp" },
        };

        EdhrecBulkGridResult result = EdhrecCardCountsReader.Accumulate(
            csvPath,
            denominators,
            cardRoles,
            new[] { "ramp" });

        Assert.Null(result.Failure);
        Assert.Equal(1, result.MalformedRows);
        Assert.Equal(0, result.MalformedRowDetailsOmittedCount);

        EdhrecMalformedRow malformedRow = Assert.Single(result.MalformedRowDetails);
        Assert.Equal(3, malformedRow.LineNumber);
        Assert.Equal(2, malformedRow.FieldCount);
        Assert.Equal("Broken,OnlyTwoColumns", malformedRow.RawLineExcerpt);
    }

    [Fact]
    public void Accumulate_RecordsDenominatorMismatch_AndExcludesCommanderWithoutClamping()
    {
        string csvPath = WriteTempFile(
            "edhrec.csv",
            """
            commander,card,count
            Reaper King,Sol Ring,8
            Reaper King,Arcane Signet,5
            Atraxa,Sol Ring,9
            Atraxa,Farseek,4
            Healthy Commander,Sol Ring,3
            Healthy Commander,Swords to Plowshares,2
            """);

        var denominators = new Dictionary<string, long>(StringComparer.Ordinal)
        {
            ["Reaper King"] = 6,
            ["Atraxa"] = 8,
            ["Healthy Commander"] = 10,
        };
        var cardRoles = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
        {
            ["Sol Ring"] = new[] { "ramp" },
            ["Arcane Signet"] = new[] { "ramp" },
            ["Farseek"] = new[] { "ramp" },
            ["Swords to Plowshares"] = new[] { "interaction" },
        };

        EdhrecBulkGridResult result = EdhrecCardCountsReader.Accumulate(
            csvPath,
            denominators,
            cardRoles,
            new[] { "ramp", "interaction" });

        Assert.Null(result.Failure);
        Assert.Equal(2, result.DenominatorMismatches.Count);
        Assert.Collection(
            result.DenominatorMismatches,
            mismatch =>
            {
                Assert.Equal("Reaper King", mismatch.Commander);
                Assert.Equal("Sol Ring", mismatch.Card);
                Assert.Equal(8, mismatch.Count);
                Assert.Equal(6L, mismatch.Denominator);
                Assert.True(mismatch.Ratio > 1.0d);
                Assert.Equal(8d / 6d, mismatch.Ratio, precision: 6);
            },
            mismatch =>
            {
                Assert.Equal("Atraxa", mismatch.Commander);
                Assert.Equal("Sol Ring", mismatch.Card);
                Assert.Equal(9, mismatch.Count);
                Assert.Equal(8L, mismatch.Denominator);
                Assert.True(mismatch.Ratio > 1.0d);
                Assert.Equal(9d / 8d, mismatch.Ratio, precision: 6);
            });
        Assert.DoesNotContain(result.Commanders, commander => commander.Commander is "Reaper King" or "Atraxa");
        Assert.Single(result.Commanders);
        Assert.Equal("Healthy Commander", result.Commanders[0].Commander);
    }

    [Fact]
    public void Accumulate_ComputesExpectedByRole_RowsConsumed_AndTotalInclusionRate()
    {
        string csvPath = WriteTempFile(
            "edhrec.csv",
            """
            commander,card,count
            Healthy Commander,Sol Ring,4
            Healthy Commander,Arcane Signet,2
            Healthy Commander,Swords to Plowshares,3
            Healthy Commander,Unknown Card,1
            """);

        var denominators = new Dictionary<string, long>(StringComparer.Ordinal)
        {
            ["Healthy Commander"] = 10,
        };
        var cardRoles = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
        {
            ["Sol Ring"] = new[] { "ramp" },
            ["Arcane Signet"] = new[] { "ramp" },
            ["Swords to Plowshares"] = new[] { "interaction" },
        };

        EdhrecBulkGridResult result = EdhrecCardCountsReader.Accumulate(
            csvPath,
            denominators,
            cardRoles,
            new[] { "ramp", "interaction" });

        EdhrecBulkCommanderTotals commander = Assert.Single(result.Commanders);
        Assert.Equal("Healthy Commander", commander.Commander);
        Assert.Equal(10L, commander.Denominator);
        Assert.Equal(4, commander.RowsConsumed);
        Assert.Equal("Sol Ring", commander.MaxRatioCard);
        Assert.Equal(0.4d, commander.MaxRatio, precision: 6);
        Assert.Equal(1.0d, commander.TotalInclusionRate, precision: 6);
        Assert.Equal(0.6d, commander.ExpectedByRole["ramp"], precision: 6);
        Assert.Equal(0.3d, commander.ExpectedByRole["interaction"], precision: 6);
    }

    [Fact]
    public void Reader_PublicSurface_ReferencesNoClassifierOrResolverTypes()
    {
        Assembly assembly = typeof(EdhrecCardCountsReader).Assembly;
        Type readerType = assembly.GetType("DeckFlow.Core.Research.EdhrecCardCountsReader", throwOnError: true)!;

        string[] forbiddenTypeNames =
        {
            "CutLabRoleAssigner",
            "IScryfallCardResolver",
            "CardFact",
        };

        foreach (MethodInfo method in readerType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance))
        {
            Assert.DoesNotContain(forbiddenTypeNames, forbidden => method.ToString()?.Contains(forbidden, StringComparison.Ordinal) == true);
            Assert.DoesNotContain(forbiddenTypeNames, forbidden => method.ReturnType.FullName?.Contains(forbidden, StringComparison.Ordinal) == true);

            foreach (ParameterInfo parameter in method.GetParameters())
            {
                Assert.DoesNotContain(forbiddenTypeNames, forbidden => parameter.ParameterType.FullName?.Contains(forbidden, StringComparison.Ordinal) == true);
            }
        }
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDirectory))
        {
            Directory.Delete(_tempDirectory, recursive: true);
        }
    }

    private string WriteTempFile(string fileName, string contents)
    {
        string path = Path.Combine(_tempDirectory, fileName);
        File.WriteAllText(path, contents.ReplaceLineEndings("\n"));
        return path;
    }
}
