using System.Text;

namespace DeckFlow.Studio.Services.Agent;

/// <summary>Drains CLI output while retaining only a bounded prefix or tail.</summary>
/// <remarks>
/// A child whose pipe fills blocks forever. A mutating child must be allowed to finish,
/// so reaching a retention limit never stops the read early.
/// </remarks>
internal static class AgentCliOutputDrain
{
    /// <summary>Reads stdout to EOF and returns its retained prefix and truncation flag.</summary>
    public static async Task<(byte[] Retained, bool Truncated)> DrainAsync(
        Stream stdout,
        int capBytes,
        CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(capBytes);

        using var retained = new MemoryStream();
        var buffer = new byte[81920];
        var truncated = false;
        int bytesRead;
        while ((bytesRead = await stdout.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false)) != 0)
        {
            var bytesToKeep = Math.Min(bytesRead, capBytes - (int)retained.Length);
            retained.Write(buffer, 0, bytesToKeep);
            truncated |= bytesToKeep < bytesRead;
        }

        return (retained.ToArray(), truncated);
    }

    /// <summary>Reads stderr to EOF and decodes its retained tail as UTF-8.</summary>
    public static async Task<string> TailAsync(Stream stderr, int tailBytes, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(tailBytes);

        var ring = new byte[tailBytes];
        var buffer = new byte[81920];
        var next = 0;
        var retained = 0;
        var truncated = false;
        int bytesRead;
        while ((bytesRead = await stderr.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false)) != 0)
        {
            truncated |= bytesRead > tailBytes - retained;
            if (bytesRead >= tailBytes)
            {
                buffer.AsSpan(bytesRead - tailBytes, tailBytes).CopyTo(ring);
                next = 0;
                retained = tailBytes;
                continue;
            }

            var first = Math.Min(bytesRead, tailBytes - next);
            buffer.AsSpan(0, first).CopyTo(ring.AsSpan(next));
            var remaining = bytesRead - first;
            buffer.AsSpan(first, remaining).CopyTo(ring);
            next += first;
            if (next == tailBytes)
            {
                next = remaining;
            }

            retained += Math.Min(bytesRead, tailBytes - retained);
        }

        if (retained == tailBytes && next != 0)
        {
            Array.Reverse(ring, 0, next);
            Array.Reverse(ring, next, tailBytes - next);
            Array.Reverse(ring);
        }

        var start = 0;
        // If the byte boundary split a UTF-8 character, skip its leading continuation bytes.
        while (truncated && start < retained && (ring[start] & 0xC0) == 0x80)
        {
            start++;
        }

        var tail = Encoding.UTF8.GetString(ring, start, retained - start);
        var newline = truncated ? tail.IndexOf('\n') : -1;
        return tail[(newline + 1)..];
    }
}
