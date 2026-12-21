using DeckFlow.CLI.AgentTools;
using DeckFlow.Core.Models;
using DeckFlow.Web.Models;
using Xunit;

namespace DeckFlow.Core.Tests.AgentTools;

public sealed class AgentDeckInputTests
{
    [Theory]
    [InlineData("https://example.test/deck")]
    [InlineData("http://example.test/deck")]
    [InlineData("  https://example.test/deck")]
    public void Parse_HttpsUrl_PublicUrl(string value)
    {
        var result = AgentDeckInput.Parse(value, new StringReader("unused"));
        Assert.Equal(DeckInputSource.PublicUrl, result.Source);
        Assert.Equal(value, result.Url);
        Assert.Equal(string.Empty, result.Text);
    }

    [Fact]
    public void Parse_Dash_ReadsStdin()
    {
        var result = AgentDeckInput.Parse("-", new StringReader("1 Sol Ring\r\n"));
        Assert.Equal(DeckInputSource.PasteText, result.Source);
        Assert.Equal("1 Sol Ring\r\n", result.Text);
        Assert.Equal(string.Empty, result.Url);
    }

    [Fact]
    public void Parse_ExistingFile_PasteText()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "1 Sol Ring\n");
            var result = AgentDeckInput.Parse(path, new StringReader("unused"));
            Assert.Equal(DeckInputSource.PasteText, result.Source);
            Assert.Equal("1 Sol Ring\n", result.Text);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Parse_MissingFile_ThrowsInput() => Assert.Throws<AgentToolInputException>(() => AgentDeckInput.Parse(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")), new StringReader("unused")));
}
