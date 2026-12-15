namespace DeckFlow.Core.Commander;

/// <summary>Identifies a Commander Game Changer by its canonical name and category.</summary>
public sealed class CommanderGameChanger
{
    internal CommanderGameChanger(string name, CommanderGameChangerCategory category, string[] aliases)
    {
        Name = name;
        Category = category;
        Aliases = Array.AsReadOnly(aliases);
    }

    /// <summary>Gets the canonical card name.</summary>
    public string Name { get; }

    /// <summary>Gets the card's published category.</summary>
    public CommanderGameChangerCategory Category { get; }

    /// <summary>Gets alternate names recognized by the ruleset.</summary>
    public IReadOnlyList<string> Aliases { get; }
}
