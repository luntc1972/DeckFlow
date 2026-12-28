namespace DeckFlow.Core.Manabase;

/// <summary>Concrete <see cref="IManabaseRunRequest"/> for typed callers such as the CLI and agent tools.</summary>
public sealed class ManabaseRunRequest : IManabaseRunRequest
{
    private string _deckSource = string.Empty;
    private string _deckName = string.Empty;
    private string _companionName = string.Empty;
    private string _selectedCommander = string.Empty;
    private string _costOverridesText = string.Empty;

    /// <inheritdoc />
    public string DeckSource
    {
        get => _deckSource;
        init => _deckSource = value ?? string.Empty;
    }

    /// <inheritdoc />
    public string DeckName
    {
        get => _deckName;
        init => _deckName = value ?? string.Empty;
    }

    /// <inheritdoc />
    public string CompanionName
    {
        get => _companionName;
        init => _companionName = value ?? string.Empty;
    }

    /// <inheritdoc />
    public string SelectedCommander
    {
        get => _selectedCommander;
        init => _selectedCommander = value ?? string.Empty;
    }

    /// <inheritdoc />
    public string CostOverridesText
    {
        get => _costOverridesText;
        init => _costOverridesText = value ?? string.Empty;
    }

    /// <inheritdoc />
    public ManabaseMode Mode { get; set; } = ManabaseMode.Casual;

    /// <inheritdoc />
    public CommanderImportance CommanderImportance { get; set; } = CommanderImportance.Standard;

    /// <inheritdoc />
    public int? Bracket { get; set; }

    /// <summary>Inclusive turn deadline for a first commander cast.</summary>
    public int? CommanderByTurn { get; init; }

    /// <summary>Optional answer to keep available after the first commander cast.</summary>
    public string? HoldAnswerName { get; init; }
}
