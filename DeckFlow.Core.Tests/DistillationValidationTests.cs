using DeckFlow.Core.Knowledge;
using Xunit;

namespace DeckFlow.Core.Tests;

public sealed class DistillationValidationTests
{
    [Fact]
    public void SanitizeTags_DropsUnknownWhitespaceAndDuplicates_PreservesFirstValidOrder()
    {
        var payload = new TagsPayload(
            ["tempo", "Aristocrats", "  ", "ARISTOCRATS", "mill", "tokens"],
            ["", "High-Power", "high-power", "Optimized"],
            ["artifacts", "draw", "DRAW", "ramp"]);

        var sanitized = DistillationValidation.SanitizeTags(payload);

        Assert.Equal(["aristocrats", "tokens"], sanitized.Archetype);
        Assert.Equal(["High-Power"], sanitized.Bracket);
        Assert.Equal(["draw", "ramp"], sanitized.CardCategory);
    }

    [Fact]
    public void SanitizeTags_AllInvalidOrNullArrays_AllowsEmptyResults()
    {
        var payload = new TagsPayload(null!, null!, [" ", "tempo"]);

        var sanitized = DistillationValidation.SanitizeTags(payload);

        Assert.Empty(sanitized.Archetype);
        Assert.Empty(sanitized.Bracket);
        Assert.Empty(sanitized.CardCategory);
    }

    [Fact]
    public void SanitizeClips_NegativeTimestampAndSixteenValidClips_KeepsFirstFifteenValidClips()
    {
        var validClips = Enumerable.Range(1, 16).Select(index => new ClipItem(index * 10, $"Clip {index}")).ToArray();
        ClipItem[] clips = [new(-1, "drop"), .. validClips];

        var sanitized = DistillationValidation.SanitizeClips(clips);

        Assert.Equal(15, sanitized.Count);
        Assert.Equal(validClips.Take(15), sanitized);
    }

    [Fact]
    public void SanitizePrinciples_MissingEntriesOrBlankText_KeepsOnlyCompleteEntries()
    {
        var sanitized = DistillationValidation.SanitizePrinciples(
        [
            null,
            new(10, " ", "Body"),
            new(20, "Heading", "\t"),
            new(-1, "  Valid heading  ", "Body"),
        ]);

        Assert.Equal(new PrincipleItem(null, "Valid heading", "Body"), Assert.Single(sanitized));
    }

    [Fact]
    public void SanitizePrinciples_TwentyOneEntries_KeepsFirstTwentyInOrder()
    {
        var principles = Enumerable.Range(1, 21).Select(index => new PrincipleItem(index, $"Heading {index}", "Body")).ToArray();

        var sanitized = DistillationValidation.SanitizePrinciples(principles);

        Assert.Equal(20, sanitized.Count);
        Assert.Equal(principles.Take(20), sanitized);
    }

    [Fact]
    public void SanitizePrinciples_SingleLineOverWordLimit_KeepsFirstOneHundredFiftyWords()
    {
        var words = Enumerable.Range(1, 151).Select(index => $"word{index}").ToArray();

        var sanitized = DistillationValidation.SanitizePrinciples([new(null, "Heading", string.Join(" ", words))]);

        Assert.Equal(string.Join(" ", words.Take(150)), Assert.Single(sanitized).Body);
    }

    [Fact]
    public void SanitizePrinciples_MultilineBodyUnderWordLimit_PreservesLineBreaks()
    {
        const string body = "- First question?\r\n- Second question?\n- Third question?";

        var sanitized = DistillationValidation.SanitizePrinciples([new(null, "Heading", body)]);

        Assert.Equal(body, Assert.Single(sanitized).Body);
    }

    [Theory]
    [InlineData("First point\n## Key Clips\n- item", "First point\n\\## Key Clips\n- item")]
    [InlineData("First point\r\n  ## Key Clips\r# Tags\n- item", "First point\r\n  \\## Key Clips\r\\# Tags\n- item")]
    [InlineData("First point\nKey Clips\n- item", "First point\nKey Clips\n- item")]
    public void SanitizePrinciples_Body_EscapesOnlyLeadingHashes(string body, string expected)
    {
        var sanitized = DistillationValidation.SanitizePrinciples([new(null, "Heading", body)]);

        Assert.Equal(expected, Assert.Single(sanitized).Body);
    }

    [Fact]
    public void SanitizePrinciples_MultilineBodyOverWordLimit_DropsOnlyTrailingListItems()
    {
        var items = Enumerable.Range(1, 4)
            .Select(index => $"- Item {index} {string.Join(" ", Enumerable.Repeat("word", 46))}")
            .ToArray();

        var sanitized = DistillationValidation.SanitizePrinciples([new(null, "Heading", string.Join("\r\n", items))]);

        Assert.Equal(string.Join("\r\n", items.Take(3)), Assert.Single(sanitized).Body);
    }

    [Fact]
    public void SanitizePrinciples_NullInput_ReturnsEmptyList()
    {
        Assert.Empty(DistillationValidation.SanitizePrinciples(null));
    }

    [Fact]
    public void SanitizeClips_DropsOverCapExcerpt_AndPreservesValidClips()
    {
        var overCap = new ClipItem(15, string.Concat('"', string.Join(" ", Enumerable.Repeat("word", 26)), '"'));
        ClipItem[] valid = [new(10, "first"), new(20, "second"), new(30, "third"), new(40, "fourth")];

        var sanitized = DistillationValidation.SanitizeClips([valid[0], overCap, valid[1], valid[2], valid[3]]);

        Assert.Equal(valid, sanitized);
        DistillationValidation.ValidateClips(sanitized);
    }

    [Fact]
    public void SanitizeClips_AcceptsFewerThanThree()
    {
        var sanitized = DistillationValidation.SanitizeClips(
            [new ClipItem(12, "one"), new ClipItem(null, "two")]);

        Assert.Equal(2, sanitized.Count);
    }

    [Fact]
    public void TruncateSummary_FourHundredOneWords_KeepsFirstFourHundredWords()
    {
        var summary = string.Join(" ", Enumerable.Range(1, 401).Select(index => $"word{index}"));

        var truncated = DistillationValidation.TruncateSummary(summary);

        Assert.Equal(400, DistillationValidation.CountWords(truncated));
        Assert.DoesNotContain("word401", truncated, StringComparison.Ordinal);
    }

    [Fact]
    public void TruncateSummary_OverLimitMidSentence_EndsAtLastCompleteSentence()
    {
        var expected = string.Join(" ", Enumerable.Range(1, 39)
            .Select(index => $"Marker{index} starts this sentence and the remaining words follow here."));
        const string tail = "Tail begins the final sentence and keeps going until all thirty words have been written " +
            "so the word limit falls well before the sentence reaches its ending and stops here.";

        var truncated = DistillationValidation.TruncateSummary(expected + " " + tail);

        Assert.Equal(expected, truncated);
        Assert.Equal(390, DistillationValidation.CountWords(truncated));
        Assert.DoesNotContain("Tail", truncated, StringComparison.Ordinal);
    }

    [Fact]
    public void TruncateSummary_UnderLimit_ReturnsInputUnchanged()
    {
        const string summary = "  First sentence.\n\tAn unfinished thought  ";

        Assert.Same(summary, DistillationValidation.TruncateSummary(summary));
    }

    [Fact]
    public void TruncateSummary_SentenceEndsWithClosingQuote_KeepsQuoteAndOriginalSpacing()
    {
        const string expected = "  Earlier sentence.\n\tShe said \"Keep  going.\"";
        var summary = expected + " \n\tNext " + string.Join(" ", Enumerable.Repeat("word", 400));

        Assert.Equal(expected, DistillationValidation.TruncateSummary(summary));
    }

    [Fact]
    public void TruncateSummary_AbbreviationBeforeLowercaseWord_UsesEarlierSentenceEnd()
    {
        const string expected = "Keep this sentence.";
        var summary = expected + " Compare vs. the table and e.g. ramp " + string.Join(" ", Enumerable.Repeat("word", 400));

        Assert.Equal(expected, DistillationValidation.TruncateSummary(summary));
    }

    [Theory]
    [InlineData("\"the")]
    [InlineData("'the")]
    [InlineData("‘the")]
    [InlineData("“the")]
    [InlineData("(the")]
    [InlineData("[(the")]
    [InlineData("*the")]
    [InlineData("{the")]
    [InlineData("—the")]
    public void TruncateSummary_AbbreviationBeforeLowercaseWordWithOpeningPunctuation_UsesEarlierSentenceEnd(string nextWord)
    {
        const string expected = "Keep this sentence.";
        var summary = expected + $" Compare e.g. {nextWord} ramp " + string.Join(" ", Enumerable.Repeat("word", 400));

        Assert.Equal(expected, DistillationValidation.TruncateSummary(summary));
    }

    [Theory]
    [InlineData("Mr.")]
    [InlineData("dR.")]
    public void TruncateSummary_TitleBeforeCapitalizedName_UsesEarlierSentenceEnd(string title)
    {
        const string expected = "Keep this sentence.";
        var summary = expected + $" Then {title} Negative " + string.Join(" ", Enumerable.Repeat("word", 400));

        Assert.Equal(expected, DistillationValidation.TruncateSummary(summary));
    }

    [Fact]
    public void TruncateSummary_TitleAtFourHundredthWord_UsesEarlierSentenceEnd()
    {
        const string expected = "Keep this sentence.";
        var summary = expected + " Then " + string.Join(" ", Enumerable.Repeat("word", 395)) + " Mr. Negative";

        Assert.Equal(expected, DistillationValidation.TruncateSummary(summary));
    }

    [Theory]
    [InlineData("draw—Mr. Negative")]
    [InlineData("*Mr. Negative*")]
    [InlineData("(Mr. Negative)")]
    [InlineData("Mr.) Negative")]
    public void TruncateSummary_TitleWithAttachedPunctuation_UsesEarlierSentenceEnd(string phrase)
    {
        const string expected = "Keep this sentence.";
        var summary = expected + $" Then {phrase} " + string.Join(" ", Enumerable.Repeat("word", 400));

        Assert.Equal(expected, DistillationValidation.TruncateSummary(summary));
    }

    [Fact]
    public void TruncateSummary_TitlesAtWordLimitWithoutSentenceEnd_KeepsTrailingTitles()
    {
        var expected = string.Join(" ", Enumerable.Repeat("word", 398)) + " Dr. Mr.";
        var summary = expected + " Negative";

        Assert.Equal(expected, DistillationValidation.TruncateSummary(summary));
    }

    [Fact]
    public void TruncateSummary_FourHundredOneTitleWords_KeepsFirstFourHundredWords()
    {
        var expected = string.Join(" ", Enumerable.Repeat("Mr.", 400));
        var summary = expected + " Mr.";

        Assert.Equal(expected, DistillationValidation.TruncateSummary(summary));
    }

    [Fact]
    public void TruncateSummary_FourHundredthWordEndsSentence_KeepsFourHundredWords()
    {
        var expected = string.Join("  ", Enumerable.Repeat("word", 400)) + ".";

        var truncated = DistillationValidation.TruncateSummary(expected + " Capitalized");

        Assert.Equal(expected, truncated);
        Assert.Equal(400, DistillationValidation.CountWords(truncated));
    }

    [Theory]
    [InlineData("word.")]
    [InlineData("e.g.")]
    public void TruncateSummary_FourHundredthWordBeforeLowercase_UsesEarlierSentenceEnd(string lastWord)
    {
        const string expected = "Keep this sentence.";
        var middle = string.Join(" ", Enumerable.Repeat("Word", 396));
        var summary = $"{expected} {middle} {lastWord} lowercase";

        Assert.Equal(expected, DistillationValidation.TruncateSummary(summary));
    }

    [Theory]
    [InlineData("1st.")]
    [InlineData("21st.")]
    public void TruncateSummary_OrdinalBeforeCapitalizedWord_EndsSentence(string ordinal)
    {
        var expected = $"Earlier sentence. She won {ordinal}";
        var summary = expected + " Then " + string.Join(" ", Enumerable.Repeat("word", 400));

        Assert.Equal(expected, DistillationValidation.TruncateSummary(summary));
    }

    [Theory]
    [InlineData("!")]
    [InlineData("?")]
    public void TruncateSummary_ExclamationOrQuestionMark_EndsSentence(string punctuation)
    {
        var expected = "Earlier sentence. Next sentence" + punctuation;
        var summary = expected + " lowercase " + string.Join(" ", Enumerable.Repeat("word", 400));

        Assert.Equal(expected, DistillationValidation.TruncateSummary(summary));
    }

    [Theory]
    [InlineData("He said \"one two three four five six seven eight\" then", 8)]
    [InlineData("The player's deck is ready", 0)]
    [InlineData("He said ‘one two three four five six seven eight’ then", 8)]
    [InlineData("He said \"go on\" then", 0)]
    [InlineData("He said \"one two three four five six seven", 7)]
    [InlineData("He said \"one two three four\nfive six seven eight\" then", 8)]
    public void QuotedWordCount_QuoteScenarios_ReturnsExpectedCount(string excerpt, int expected)
    {
        Assert.Equal(expected, DistillationValidation.QuotedWordCount(excerpt));
    }

    [Fact]
    public void ValidateClips_QuoteOverCap_Throws()
    {
        var excerpt = "He said \"" + string.Join(' ', Enumerable.Range(0, 26).Select(index => "w" + index)) + "\" then";

        Assert.Throws<InvalidOperationException>(() => DistillationValidation.ValidateClips(
            [new ClipItem(1, excerpt), new ClipItem(2, "two"), new ClipItem(3, "three")]));
    }
}
