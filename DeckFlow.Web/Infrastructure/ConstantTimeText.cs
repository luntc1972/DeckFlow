using System.Security.Cryptography;
using System.Text;

namespace DeckFlow.Web.Infrastructure;

/// <summary>
/// Compares secret text in constant time so response timing does not reveal how much of a guess matched.
/// </summary>
internal static class ConstantTimeText
{
    /// <summary>
    /// Returns whether <paramref name="supplied"/> equals <paramref name="expected"/> byte-for-byte as UTF-8.
    /// </summary>
    /// <param name="supplied">Value supplied by the caller.</param>
    /// <param name="expected">Secret value to compare against.</param>
    internal static bool Equals(string supplied, string expected)
    {
        var ba = Encoding.UTF8.GetBytes(supplied);
        var bb = Encoding.UTF8.GetBytes(expected);
        if (ba.Length != bb.Length)
        {
            var sink = new byte[ba.Length];
            CryptographicOperations.FixedTimeEquals(ba, sink);
            return false;
        }
        return CryptographicOperations.FixedTimeEquals(ba, bb);
    }
}
