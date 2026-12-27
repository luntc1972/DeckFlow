using DeckFlow.Core.CutLab;
using Xunit;

namespace DeckFlow.Core.Tests.CutLab;

/// <summary>Verifies loading, normalized lookup, and validation of card-specific role exceptions.</summary>
public sealed class CutLabRoleExceptionsTests
{
    [Fact]
    public void TryGet_LoadsEmbeddedExceptionsAndNormalizesNames()
    {
        Assert.True(CutLabRoleExceptions.TryGet("BLACK VISE", out var added));
        Assert.Equal(["payoffs"], added.Add);
        Assert.Empty(added.Remove);

        Assert.True(CutLabRoleExceptions.TryGet("Rumbling Slum", out var removed));
        Assert.Empty(removed.Add);
        Assert.Equal(["payoffs"], removed.Remove);

        Assert.False(CutLabRoleExceptions.TryGet("Renamed Black Vise", out _));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData("[{")]
    public void Parse_InvalidListThrowsWithListName(string json)
    {
        InvalidDataException exception = Assert.Throws<InvalidDataException>(() => CutLabRoleExceptions.Parse(json));

        Assert.Contains("Cut Lab role exceptions list", exception.Message);
    }

    [Fact]
    public void Parse_AcceptsStaxAndRecursion()
    {
        var entries = CutLabRoleExceptions.Parse("""[{"name":"Card","add":["stax","recursion"],"reason":"Reason."}]""");

        Assert.Equal(["stax", "recursion"], entries[CutLabCardNames.Normalize("Card")].Add);
    }

    [Theory]
    [InlineData("""[{"add":["payoffs"],"reason":"Reason."}]""", "<missing name>")]
    [InlineData("""[{"name":" ","add":["payoffs"],"reason":"Reason."}]""", "<missing name>")]
    [InlineData("""[{"name":"Card","add":["payoffs"]}]""", "Card")]
    [InlineData("""[{"name":"Card","add":["payoffs"],"reason":" "}]""", "Card")]
    [InlineData("""[{"name":"Card","add":["payoffs"],"reason":"Reason."},{"name":"CARD","remove":["payoffs"],"reason":"Reason."}]""", "CARD")]
    [InlineData("""[{"name":"Card","add":["unknown"],"reason":"Reason."}]""", "Card")]
    [InlineData("""[{"name":"Card","remove":["lands"],"reason":"Reason."}]""", "Card")]
    [InlineData("""[{"name":"Card","add":["other"],"reason":"Reason."}]""", "Card")]
    [InlineData("""[{"name":"Card","add":["payoffs"],"remove":["payoffs"],"reason":"Reason."}]""", "Card")]
    [InlineData("""[{"name":"Card","add":[],"remove":[],"reason":"Reason."}]""", "Card")]
    [InlineData("""[{"name":"Card","add":["payoffs"],"reason":"Reason.","extra":true}]""", "Card")]
    public void Parse_InvalidEntryThrowsWithCardName(string json, string cardName)
    {
        InvalidDataException exception = Assert.Throws<InvalidDataException>(() => CutLabRoleExceptions.Parse(json));

        Assert.Contains($"'{cardName}'", exception.Message);
    }
}
