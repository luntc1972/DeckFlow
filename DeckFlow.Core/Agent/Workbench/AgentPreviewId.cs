namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Wraps the lowercase SHA-256 identifier of a stored preview.</summary>
public readonly record struct AgentPreviewId
{
    private AgentPreviewId(string value)
    {
        Value = value;
    }

    /// <summary>Gets the validated value. The default struct has no value.</summary>
    public string? Value { get; private init; }

    /// <summary>Parses exactly 64 lowercase hexadecimal characters.</summary>
    public static bool TryParse(string? value, out AgentPreviewId previewId)
    {
        if (value is not { Length: 64 } || !value.All(character =>
                character is (>= '0' and <= '9') or (>= 'a' and <= 'f')))
        {
            previewId = default;
            return false;
        }

        previewId = new AgentPreviewId(value);
        return true;
    }
}
