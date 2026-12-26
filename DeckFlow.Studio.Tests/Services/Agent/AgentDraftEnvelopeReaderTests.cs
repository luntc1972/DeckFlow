using System.Text.Json;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Studio.Services.Agent;

namespace DeckFlow.Studio.Tests.Services.Agent;

public sealed class AgentDraftEnvelopeReaderTests
{
    [Theory]
    [InlineData("commander-not-eligible")]
    [InlineData("commander-pair-not-legal")]
    [InlineData("banned-in-commander")]
    [InlineData("not-legal-in-commander")]
    [InlineData("outside-colour-identity")]
    [InlineData("duplicate-cards")]
    [InlineData("legality-unchecked")]
    [InlineData("future-code")]
    public void Read_CardWarning_PreservesCodeNamesAndFullCount(string code)
    {
        var notice = Assert.Single(ReadDraft($$"""
            , "legalityWarnings": [{"code":"{{code}}","cards":["Alpha","Beta"],"count":24}]
            """).LegalityWarnings);

        Assert.Equal(code, notice.Code);
        Assert.Equal(new[] { "Alpha", "Beta" }, notice.Cards);
        Assert.Equal(24, notice.Count);
        Assert.Null(notice.Total);
    }

    [Fact]
    public void Read_DeckSizeWarning_PreservesTotal()
    {
        var notice = Assert.Single(ReadDraft("""
            , "legalityWarnings": [{"code":"deck-size","cards":[],"count":0,"total":2147483648}]
            """).LegalityWarnings);

        Assert.Equal("deck-size", notice.Code);
        Assert.Empty(notice.Cards);
        Assert.Equal(0, notice.Count);
        Assert.Equal(2147483648L, notice.Total);
    }

    [Theory]
    [InlineData("")]
    [InlineData(", \"legalityWarnings\": {}")]
    public void Read_LegalityArrayMissingOrNonArray_ReturnsEmptyList(string properties)
    {
        Assert.Empty(ReadDraft(properties).LegalityWarnings);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("""{"code":"duplicate-cards","cards":[42],"count":1}""")]
    [InlineData("""{"code":"duplicate-cards","cards":["\uD800"],"count":1}""")]
    [InlineData("""{"code":"duplicate-cards","cards":["Alpha"],"count":"1"}""")]
    [InlineData("""{"code":"duplicate-cards","cards":["Alpha"],"count":0}""")]
    [InlineData("""{"code":"commander-pair-not-legal","cards":["Alpha"],"count":1}""")]
    [InlineData("""{"code":"deck-size","cards":[],"count":0}""")]
    [InlineData("""{"code":"deck-size","cards":[],"count":0,"total":"105"}""")]
    public void Read_MalformedElementBetweenWarnings_SkipsOnlyMalformedElement(string malformed)
    {
        var draft = ReadDraft($$"""
            , "legalityWarnings": [
                {"code":"duplicate-cards","cards":["Alpha"],"count":1},
                {{malformed}},
                {"code":"legality-unchecked","cards":["Beta"],"count":1}
            ]
            """);

        Assert.Collection(draft.LegalityWarnings,
            first => Assert.Equal("duplicate-cards", first.Code),
            last => Assert.Equal("legality-unchecked", last.Code));
    }

    private static AgentRunSpecDraft ReadDraft(string properties)
    {
        var spec = AgentWorkbenchSpecJson.SerializeSpec(AgentRunSetupWizardTests.SuccessfulDraft().Value!.Spec);
        using var document = JsonDocument.Parse("{\"spec\":" + System.Text.Encoding.UTF8.GetString(spec) + properties + "}");
        var envelope = new AgentCliEnvelope(AgentCliEnvelopeFamily.Agent, 1, "draft-run-spec", true,
            null, null, document.RootElement, null, null, null, []);

        var draft = AgentDraftEnvelopeReader.Read(envelope, out var missingSpec);

        Assert.False(missingSpec);
        return Assert.IsType<AgentRunSpecDraft>(draft);
    }
}
