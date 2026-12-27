namespace DeckFlow.Core.CutLab;

/// <summary>Specifies which roles to add to or remove from a single card.</summary>
internal sealed record CutLabRoleException
{
    public CutLabRoleException()
    {
    }

    public string Name { get; init; } = string.Empty;
    public string[] Add { get; init; } = [];
    public string[] Remove { get; init; } = [];
    public string Reason { get; init; } = string.Empty;
}
