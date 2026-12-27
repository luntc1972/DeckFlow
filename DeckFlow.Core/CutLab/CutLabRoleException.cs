namespace DeckFlow.Core.CutLab;

/// <summary>Specifies which roles to add to or remove from a single card.</summary>
internal sealed record CutLabRoleException
{
    /// <summary>Gets the name of the card targeted by the exception.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>Gets the roles to add to the card.</summary>
    public string[] Add { get; init; } = [];

    /// <summary>Gets the roles to remove from the card.</summary>
    public string[] Remove { get; init; } = [];

    /// <summary>Gets the reason for the exception.</summary>
    public string Reason { get; init; } = string.Empty;
}
