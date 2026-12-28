using DeckFlow.Core.Integration;

namespace DeckFlow.Core.Tests.AgentTools;

internal sealed class RulingSaveNameResolver(Func<string, string?> resolve) : ICanonicalCardNameResolver
{
    private readonly List<string> _requestedNames = [];

    /// <summary>Gets the names passed to the fake resolver.</summary>
    public IReadOnlyList<string> RequestedNames => _requestedNames;

    /// <inheritdoc />
    public Task<IReadOnlyDictionary<string, string>> ResolveCanonicalNamesAsync(
        IReadOnlyList<string> cardNames, CancellationToken cancellationToken = default)
    {
        _requestedNames.AddRange(cardNames);
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string name in cardNames)
        {
            if (resolve(name) is string canonicalName)
            {
                result.Add(name, canonicalName);
            }
        }

        return Task.FromResult<IReadOnlyDictionary<string, string>>(result);
    }
}
