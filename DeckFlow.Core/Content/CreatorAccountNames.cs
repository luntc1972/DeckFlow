namespace DeckFlow.Core.Content;

internal static class CreatorAccountNames
{
    public static StringComparer Comparer { get; } = new AsciiNameComparer();

    /// <summary>Trims and lowercases a platform identifier.</summary>
    public static string NormalizePlatform(string platform) => platform.Trim().ToLowerInvariant();

    public static bool Equals(string? left, string? right) => Comparer.Equals(left, right);

    // Why: SQLite NOCASE folds ASCII letters only; non-ASCII account names retain their spelling.
    private static char Fold(char character)
        => character is >= 'A' and <= 'Z' ? (char)(character + ('a' - 'A')) : character;

    private sealed class AsciiNameComparer : StringComparer
    {
        public override int Compare(string? x, string? y)
        {
            if (ReferenceEquals(x, y))
            {
                return 0;
            }

            if (x is null || y is null)
            {
                return x is null ? -1 : 1;
            }

            var commonLength = Math.Min(x.Length, y.Length);
            for (var index = 0; index < commonLength; index++)
            {
                var comparison = Fold(x[index]).CompareTo(Fold(y[index]));
                if (comparison != 0)
                {
                    return comparison;
                }
            }

            return x.Length.CompareTo(y.Length);
        }

        public override bool Equals(string? x, string? y) => Compare(x, y) == 0;

        public override int GetHashCode(string obj)
        {
            ArgumentNullException.ThrowIfNull(obj);

            var hash = new HashCode();
            foreach (var character in obj)
            {
                hash.Add(Fold(character));
            }

            return hash.ToHashCode();
        }
    }
}
