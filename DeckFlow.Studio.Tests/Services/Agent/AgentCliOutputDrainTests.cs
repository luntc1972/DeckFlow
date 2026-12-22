using System.Text;
using DeckFlow.Studio.Services.Agent;

namespace DeckFlow.Studio.Tests.Services.Agent;

/// <summary>Tests bounded CLI output retention with in-memory streams.</summary>
public sealed class AgentCliOutputDrainTests
{
    /// <summary>Verifies that the full stream is consumed even when retention is capped.</summary>
    [Fact]
    public async Task DrainAsync_InputOverCap_RetainsPrefixAndReadsToEnd()
    {
        var cap = AgentCliLimits.Default.StdoutCapBytes;
        var input = new byte[5 * 1024 * 1024];
        Array.Fill(input, (byte)1, 0, cap);
        Array.Fill(input, (byte)2, cap, input.Length - cap);
        using var stream = new MemoryStream(input);

        var (retained, truncated) = await AgentCliOutputDrain.DrainAsync(stream, cap, CancellationToken.None);

        Assert.Equal(4 * 1024 * 1024, retained.Length);
        Assert.True(input.AsSpan(0, cap).SequenceEqual(retained));
        Assert.True(truncated);
        Assert.Equal(stream.Length, stream.Position);
    }

    /// <summary>Verifies that exactly reaching the cap does not mark stdout as truncated.</summary>
    [Fact]
    public async Task DrainAsync_InputEqualsCap_IsNotTruncated()
    {
        var cap = AgentCliLimits.Default.StdoutCapBytes;
        var input = new byte[4 * 1024 * 1024];
        using var stream = new MemoryStream(input);

        var (retained, truncated) = await AgentCliOutputDrain.DrainAsync(stream, cap, CancellationToken.None);

        Assert.Equal(input.Length, retained.Length);
        Assert.True(input.AsSpan().SequenceEqual(retained));
        Assert.False(truncated);
        Assert.Equal(stream.Length, stream.Position);
    }

    /// <summary>Verifies ring wraparound and removal of a split UTF-8 character.</summary>
    [Fact]
    public async Task TailAsync_CutInsideCharacter_ReturnsTailWithoutPartialCharacter()
    {
        const int tailBytes = 16 * 1024;
        var expected = "é" + new string('z', tailBytes - 4);
        var input = Encoding.UTF8.GetBytes(new string('a', 24 * 1024 - 1) + "€" + expected);
        using var stream = new ChunkedMemoryStream(input);

        var tail = await AgentCliOutputDrain.TailAsync(
            stream, AgentCliLimits.Default.StderrTailBytes, CancellationToken.None);

        Assert.Equal(40 * 1024, input.Length);
        Assert.Equal(expected, tail);
        Assert.Equal(stream.Length, stream.Position);
    }

    /// <summary>Verifies that dropping bytes discards the partial first line when possible.</summary>
    [Theory]
    [InlineData(12, "next\nline")]
    [InlineData(25, "C:\\private\\deck\nnext\nline")]
    [InlineData(4, "line")]
    public async Task TailAsync_ReceivedStderr_ReturnsCompleteLinesWhenTruncated(int tailBytes, string expected)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("C:\\private\\deck\nnext\nline"));

        Assert.Equal(expected, await AgentCliOutputDrain.TailAsync(stream, tailBytes, CancellationToken.None));
    }

    private sealed class ChunkedMemoryStream(byte[] input) : MemoryStream(input)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            return base.ReadAsync(buffer[..Math.Min(buffer.Length, 6 * 1024)], cancellationToken);
        }
    }
}
