using System.Text;

namespace DeckFlow.Core.Agent;

/// <summary>Provides Game Changer membership and the provenance used to seal an agent run.</summary>
public sealed class AgentGameChangerList
{
    private readonly HashSet<string> _names;

    private AgentGameChangerList(DateOnly effectiveDate, string sha256, HashSet<string> names)
    {
        EffectiveDate = effectiveDate;
        Sha256 = sha256;
        _names = names;
    }

    /// <summary>Gets the effective date of the supplied Game Changer names.</summary>
    public DateOnly EffectiveDate { get; }

    /// <summary>Gets the lowercase SHA-256 hex digest of the canonical names.</summary>
    public string Sha256 { get; }

    /// <summary>Returns whether the supplied card name is a Game Changer.</summary>
    public bool Contains(string cardName) => _names.Contains(cardName);

    /// <summary>
    /// Builds a list with a digest over distinct, ordinally sorted UTF-8 names joined by line feeds.
    /// Returns null when the names are unavailable or include a blank entry.
    /// </summary>
    public static AgentGameChangerList? TryCreate(DateOnly effectiveDate, IReadOnlyList<string>? names)
    {
        if (names is null || names.Any(string.IsNullOrWhiteSpace))
        {
            return null;
        }

        var canonicalNames = names.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        var digest = AgentHash.Sha256(Encoding.UTF8.GetBytes(string.Join('\n', canonicalNames)));
        return new AgentGameChangerList(effectiveDate, digest, canonicalNames.ToHashSet(StringComparer.OrdinalIgnoreCase));
    }
}
