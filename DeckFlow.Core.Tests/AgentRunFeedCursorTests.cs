using DeckFlow.Core.Agent.Workbench;

namespace DeckFlow.Core.Tests;

public sealed class AgentRunFeedCursorTests
{
    [Theory]
    [InlineData(0L, "0")]
    [InlineData(42L, "42")]
    [InlineData(long.MaxValue, "9223372036854775807")]
    public void TryParse_TextFromToString_ReturnsSameCursor(long sequence, string expectedSequence)
    {
        var epoch = Guid.Parse("abcdef01-2345-6789-abcd-ef0123456789");
        var original = new AgentRunFeedCursor { Epoch = epoch, Sequence = sequence };

        var text = original.ToString();
        var parsed = AgentRunFeedCursor.TryParse(text, out var cursor);

        Assert.Equal($"abcdef0123456789abcdef0123456789:{expectedSequence}", text);
        Assert.True(parsed);
        Assert.Equal(original, cursor);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("abcdef0123456789abcdef01234567890")]
    [InlineData("zbcdef0123456789abcdef0123456789:0")]
    [InlineData("abcdef0123456789abcdef0123456789:-1")]
    [InlineData("abcdef0123456789abcdef0123456789:9223372036854775808")]
    [InlineData("abcdef0123456789abcdef0123456789:1:2")]
    [InlineData("abcdef0123456789abcdef0123456789:1 ")]
    [InlineData("abcdef0123456789abcdef0123456789:01")]
    [InlineData("ABCDEF0123456789ABCDEF0123456789:1")]
    public void TryParse_InvalidText_ReturnsFalse(string? text)
    {
        Assert.False(AgentRunFeedCursor.TryParse(text, out var cursor));
        Assert.Null(cursor);
    }
}
