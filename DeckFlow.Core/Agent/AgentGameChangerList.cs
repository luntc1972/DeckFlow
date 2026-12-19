using System.Text;

namespace DeckFlow.Core.Agent;

/// <summary>Provides Game Changer membership and the provenance used to seal an agent run.</summary>
public sealed class AgentGameChangerList
{
    private readonly Func<string, bool> _contains;

    private AgentGameChangerList(DateOnly effectiveDate, string sha256, Func<string, bool> contains)
    {
        EffectiveDate = effectiveDate;
        Sha256 = sha256;
        _contains = contains;
    }

    /// <summary>Gets the effective date of the supplied Game Changer names.</summary>
    public DateOnly EffectiveDate { get; }

    /// <summary>Gets the lowercase SHA-256 hex digest of the canonical list.</summary>
    public string Sha256 { get; }

    /// <summary>Returns whether the supplied card name is a Game Changer.</summary>
    public bool Contains(string cardName) => _contains(cardName);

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
        return new AgentGameChangerList(effectiveDate, digest, canonicalNames.ToHashSet(StringComparer.OrdinalIgnoreCase).Contains);
    }

    /// <summary>
    /// Builds a list with caller-supplied membership and a digest over ordinally sorted names
    /// and distinct aliases. Fields are tab-separated and UTF-8 lines are joined by line feeds.
    /// Returns null when entries are unavailable or include a blank name or alias.
    /// </summary>
    public static AgentGameChangerList? TryCreate(
        DateOnly effectiveDate,
        IEnumerable<(string Name, IReadOnlyList<string> Aliases)>? entries,
        Func<string, bool> contains)
    {
        var suppliedEntries = entries?.ToArray();
        if (suppliedEntries is null || suppliedEntries.Any(entry =>
            string.IsNullOrWhiteSpace(entry.Name) || entry.Aliases.Any(string.IsNullOrWhiteSpace)))
        {
            return null;
        }

        var lines = suppliedEntries
            .Select(entry => (entry.Name, Line: string.Join("\t",
                entry.Aliases.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).Prepend(entry.Name))))
            .OrderBy(entry => entry.Name, StringComparer.Ordinal)
            .ThenBy(entry => entry.Line, StringComparer.Ordinal)
            .Select(entry => entry.Line);
        var digest = AgentHash.Sha256(Encoding.UTF8.GetBytes(string.Join("\n", lines)));
        return new AgentGameChangerList(effectiveDate, digest, contains);
    }
}
