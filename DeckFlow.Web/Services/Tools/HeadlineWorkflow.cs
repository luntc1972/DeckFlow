namespace DeckFlow.Web.Services.Tools;

/// <summary>A tool featured in the home page headline.</summary>
public sealed record HeadlineWorkflow
{
    /// <summary>The tool linked from the headline.</summary>
    public required ToolDefinition Tool { get; init; }

    /// <summary>The short description shown in the headline.</summary>
    public required string Description { get; init; }
}
