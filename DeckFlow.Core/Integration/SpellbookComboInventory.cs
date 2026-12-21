using DeckFlow.Core.Models;

namespace DeckFlow.Core.Integration;

/// <summary>Inventory facts parsed from one Commander Spellbook variant.</summary>
public sealed record SpellbookComboInventory
{
    /// <summary>Provider variant ID.</summary>
    public string Id { get; init; } = string.Empty;

    /// <summary>Explicit Spellbook combo group IDs linking related concrete variants.</summary>
    public IReadOnlyList<string> Groups { get; init; } = [];

    /// <summary>Explicit component combo IDs reported by Spellbook.</summary>
    public IReadOnlyList<string> Dependencies { get; init; } = [];

    /// <summary>Card dependencies on the variant.</summary>
    public IReadOnlyList<SpellbookComboPiece> Pieces { get; init; } = [];

    /// <summary>Bounded prerequisite prose from the provider.</summary>
    public IReadOnlyList<ProviderTextExcerpt> Prerequisites { get; init; } = [];

    /// <summary>Reported mana requirement, when supplied.</summary>
    public string? ManaNeeded { get; init; }

    /// <summary>Reported numeric mana requirement, when supplied.</summary>
    public int? ManaValueNeeded { get; init; }

    /// <summary>Provider names or IDs for required card templates.</summary>
    public IReadOnlyList<string> RequiredTemplates { get; init; } = [];

    /// <summary>Whether any dependency is an unresolved card template.</summary>
    public bool HasTemplateDependencies { get; init; }
}
