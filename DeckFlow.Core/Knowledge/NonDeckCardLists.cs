using System.Collections.Frozen;
using System.Security.Cryptography;

namespace DeckFlow.Core.Knowledge;

/// <summary>The shipped non-deck card names, their real-card collisions, and their file hashes.</summary>
public sealed class NonDeckCardLists
{
    /// <summary>The file containing raw non-deck card names.</summary>
    public const string NamesFileName = "non-deck-card-names.txt";

    /// <summary>The file containing raw real-card names that share a normalized key with a listed name.</summary>
    public const string RealCollisionsFileName = "non-deck-card-real-collisions.txt";

    private NonDeckCardLists(byte[] namesBytes, byte[] realCollisionsBytes)
    {
        Names = ReadNames(namesBytes).ToFrozenSet(StringComparer.OrdinalIgnoreCase);
        RealCollisions = ReadNames(realCollisionsBytes).AsReadOnly();
        NamesSha256 = Convert.ToHexStringLower(SHA256.HashData(namesBytes));
        RealCollisionsSha256 = Convert.ToHexStringLower(SHA256.HashData(realCollisionsBytes));
    }

    /// <summary>Raw non-deck card names matched with ordinal case insensitivity.</summary>
    public IReadOnlySet<string> Names { get; }

    /// <summary>Raw real-card collision names in file order.</summary>
    public IReadOnlyList<string> RealCollisions { get; }

    /// <summary>The lowercase hexadecimal SHA-256 of the exact non-deck card names file bytes.</summary>
    public string NamesSha256 { get; }

    /// <summary>The lowercase hexadecimal SHA-256 of the exact real-card collisions file bytes.</summary>
    public string RealCollisionsSha256 { get; }

    /// <summary>Loads both lists from the supplied directory or from the application's Knowledge/Data directory.</summary>
    public static NonDeckCardLists Load(string? directory = null)
    {
        directory ??= Path.Combine(AppContext.BaseDirectory, "Knowledge", "Data");
        return new NonDeckCardLists(
            File.ReadAllBytes(Path.Combine(directory, NamesFileName)),
            File.ReadAllBytes(Path.Combine(directory, RealCollisionsFileName)));
    }

    private static List<string> ReadNames(byte[] bytes)
    {
        using var reader = new StreamReader(new MemoryStream(bytes));
        var names = new List<string>();
        while (reader.ReadLine() is { } name)
        {
            if (name.Length > 0)
            {
                names.Add(name);
            }
        }

        return names;
    }
}
