using DeckFlow.Core.Models;

namespace DeckFlow.Core.Modular;

/// <summary>Read-only prepared configuration referencing the caller's project.</summary>
public sealed class ModularDeckAssembly
{
    internal ModularDeckAssembly(ModularDeckProject project, ModularDeckSelection? selection,
        ModularStrategyModule? strategy, ModularManaSupportModule? manaSupport,
        IReadOnlyList<DeckEntry> mainboardEntries, IReadOnlyList<DeckEntry> entries)
    {
        Project = project;
        Selection = selection;
        Strategy = strategy;
        ManaSupport = manaSupport;
        MainboardEntries = mainboardEntries;
        Entries = entries;
    }

    /// <summary>The caller's project.</summary>
    public ModularDeckProject Project { get; }

    /// <summary>The requested selection.</summary>
    public ModularDeckSelection? Selection { get; }

    /// <summary>The resolved strategy.</summary>
    public ModularStrategyModule? Strategy { get; }

    /// <summary>The resolved mana support module.</summary>
    public ModularManaSupportModule? ManaSupport { get; }

    /// <summary>The assembled mainboard entries.</summary>
    public IReadOnlyList<DeckEntry> MainboardEntries { get; }

    /// <summary>All assembled entries, beginning with the command zone.</summary>
    public IReadOnlyList<DeckEntry> Entries { get; }
}
