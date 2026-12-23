using DeckFlow.Core.Agent.Workbench;
using Xunit;

namespace DeckFlow.Core.Tests.Agent.Workbench;

/// <summary>Tests validation of sources for run spec drafts.</summary>
public sealed class AgentDraftRunSpecRequestTests
{
    /// <summary>Checks which URL user-info forms contain a password.</summary>
    [Theory]
    [InlineData("https://bob:pw@archidekt.com/d", true)]
    [InlineData("https://bob:@archidekt.com/d", true)]
    [InlineData("https://:pw@archidekt.com/d", true)]
    [InlineData("http://bob:pw@archidekt.com/d", true)]
    [InlineData("https://bob:p%40ss@archidekt.com/d", true)]
    [InlineData("  https://bob:pw@archidekt.com/d  ", true)]
    [InlineData("https://bob@archidekt.com/d", false)]
    [InlineData("https://bob%3Apw@archidekt.com/d", false)]
    [InlineData("https://archidekt.com/d?next=a:b@c", false)]
    [InlineData("https://archidekt.com/d", false)]
    public void Validate_HttpUrl_RejectsOnlyPasswords(string source, bool hasPassword)
    {
        var request = new AgentDraftRunSpecRequest { SourceKind = AgentDraftDeckSourceKind.Url, Source = source };

        var problem = request.Validate();

        if (!hasPassword)
        {
            Assert.Null(problem);
            return;
        }

        Assert.Equal("Deck URL must not contain a password. Remove it and try again.", problem);
        Assert.DoesNotContain("pw", problem);
        Assert.DoesNotContain("bob", problem);
        Assert.DoesNotContain("archidekt.com", problem);
    }

    /// <summary>Checks that a disallowed scheme takes precedence over a password.</summary>
    [Fact]
    public void Validate_FtpUrlWithPassword_RejectsScheme()
    {
        var request = new AgentDraftRunSpecRequest
        {
            SourceKind = AgentDraftDeckSourceKind.Url,
            Source = "ftp://bob:pw@host/d"
        };

        Assert.Equal("Deck source must be an HTTP or HTTPS URL.", request.Validate());
    }

    /// <summary>Checks passwords in pasted URLs while preserving acceptance of plain decklist text.</summary>
    [Theory]
    [InlineData("https://bob:pw@archidekt.com/not-a-deck", "Deck URL must not contain a password. Remove it and try again.")]
    [InlineData("  https://bob:pw@archidekt.com/not-a-deck  ", "Deck URL must not contain a password. Remove it and try again.")]
    [InlineData("https://bob@archidekt.com/d", null)]
    [InlineData("HTTPS://bob@archidekt.com/d", null)]
    [InlineData("  https://bob@archidekt.com/d  ", null)]
    [InlineData("1 Sol Ring\nhttps://bob:pw@archidekt.com/d", "Deck URL must not contain a password. Remove it and try again.")]
    [InlineData("1 Sol Ring", null)]
    [InlineData("1 Sol Ring\n1 Circle of Protection: Red", null)]
    [InlineData("1 Circle of Protection: Red\n1 Sol Ring", null)]
    [InlineData("1 Sol Ring\nmail me @ home", null)]
    [InlineData("mail me @ home\n1 Circle of Protection: Red", null)]
    [InlineData("https://archidekt.com/decks/1/name", null)]
    [InlineData("", "Deck source is required.")]
    public void Validate_DecklistText_RejectsPasswordUrlsAndBlankInput(string source, string? expectedProblem)
    {
        var request = new AgentDraftRunSpecRequest
        {
            SourceKind = AgentDraftDeckSourceKind.DecklistText,
            Source = source
        };

        Assert.Equal(expectedProblem, request.Validate());
    }

    /// <summary>Checks that scanning pasted lines rejects password text even when it is not a supported deck URL.</summary>
    [Theory]
    [InlineData("\uFEFFhttps://bob:pw@archidekt.com/x")]
    [InlineData("ftp://bob:pw@archidekt.com/x")]
    [InlineData("https:\\\\bob:pw@archidekt.com/x")]
    [InlineData("https://bob:pw@archidekt.com\n1 Sol Ring")]
    [InlineData("1 Sol Ring\nhttps://bob:pw@archidekt.com/x")]
    [InlineData("1000 https://bob:pw@archidekt.com/x")]
    [InlineData("\"https://bob:pw@archidekt.com/x\"")]
    [InlineData("bob:pw@archidekt.com/x")]
    [InlineData("https://archidekt.com/x https://bob:pw@archidekt.com/d")]
    [InlineData("\u00A0https://bob:pw@archidekt.com/x")]
    [InlineData("\u200Bhttps://bob:pw@archidekt.com/x")]
    [InlineData("HTTPS://bob:pw@archidekt.com/x")]
    [InlineData("http://bob:pw@archidekt.com/x")]
    [InlineData("https://bob:pw@archidekt.com\r\n1 Sol Ring")]
    [InlineData("https://bob:correct horse@archidekt.com/x")]
    [InlineData("https://bob:12/34@archidekt.com/d")]
    [InlineData("<https://bob:pw@archidekt.com/x>")]
    [InlineData("bob:/s3cr3t@archidekt.com/x")]
    [InlineData("bob:\\s3cr3t@archidekt.com/x")]
    [InlineData("1 Sol Ring\nbob:/s3cr3t@archidekt.com/x")]
    [InlineData("1 Sol Ring\nbob:\\s3cr3t@archidekt.com/x")]
    [InlineData("https://bob:s3cr3t\n@archidekt.com/x")]
    [InlineData("https://bob:s3cr3t\r@archidekt.com/x")]
    [InlineData("https://bob:s3cr3t\r\n@archidekt.com/x")]
    [InlineData("https://bob:\ns3cr3t@archidekt.com/x")]
    [InlineData("1 bob:s3cr3t\n@archidekt.com")]
    [InlineData("https://b@b:pw@archidekt.com/x")]
    [InlineData("https://:pw@archidekt.com/x")]
    public void Validate_DecklistTextWithPassword_RejectsSource(string source)
    {
        var request = new AgentDraftRunSpecRequest { SourceKind = AgentDraftDeckSourceKind.DecklistText, Source = source };

        Assert.Equal("Deck URL must not contain a password. Remove it and try again.", request.Validate());
    }

    /// <summary>Checks conservative rejection when a prefix prevents recognizing the scheme at the start of the line.</summary>
    [Theory]
    [InlineData("1 https://bob@archidekt.com/d")]
    [InlineData("\uFEFFhttps://bob@archidekt.com/d")]
    public void Validate_DecklistTextWithPrefixedUsernameUrl_RejectsSource(string source)
    {
        var request = new AgentDraftRunSpecRequest { SourceKind = AgentDraftDeckSourceKind.DecklistText, Source = source };

        Assert.Equal("Deck URL must not contain a password. Remove it and try again.", request.Validate());
    }

    /// <summary>Records intentional over-refusal when a colon precedes an at sign without a password.</summary>
    [Theory]
    [InlineData("1 Circle of Protection: Red\nmail me @ home")]
    [InlineData("1 Circle of Protection: Red\nbob@example.com")]
    [InlineData("ftp://bob@archidekt.com/d")]
    public void Validate_DecklistTextWithColonBeforeAtSignButNoPassword_RejectsSource(string source)
    {
        var request = new AgentDraftRunSpecRequest { SourceKind = AgentDraftDeckSourceKind.DecklistText, Source = source };

        Assert.Equal("Deck URL must not contain a password. Remove it and try again.", request.Validate());
    }

    /// <summary>Checks that malformed URI input returns the selected kind's validation result.</summary>
    [Theory]
    [InlineData(AgentDraftDeckSourceKind.Url, "\\\\\u202E", "Deck source must be an HTTP or HTTPS URL.")]
    [InlineData(AgentDraftDeckSourceKind.Url, "//\u200E", "Deck source must be an HTTP or HTTPS URL.")]
    [InlineData(AgentDraftDeckSourceKind.DecklistText, "\\\\\u202E", null)]
    [InlineData(AgentDraftDeckSourceKind.DecklistText, "//\u200E", null)]
    public void Validate_MalformedUriInput_ReturnsResultForSourceKind(
        AgentDraftDeckSourceKind sourceKind, string source, string? expectedProblem)
    {
        var request = new AgentDraftRunSpecRequest { SourceKind = sourceKind, Source = source };

        Assert.Equal(expectedProblem, request.Validate());
    }
}
