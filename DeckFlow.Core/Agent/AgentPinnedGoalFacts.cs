using System.Collections.ObjectModel;
using DeckFlow.Core.Manabase;

namespace DeckFlow.Core.Agent;

/// <summary>Card fact projections pinned for goal measurement in a single agent run.</summary>
public sealed record AgentPinnedGoalFacts
{
    private readonly Dictionary<Guid, AgentCardFacts> _castability = new();
    private readonly Dictionary<Guid, ScryfallCardData> _roleCount = new();
    private readonly ReadOnlyDictionary<Guid, AgentCardFacts> _castabilityView;
    private readonly ReadOnlyDictionary<Guid, ScryfallCardData> _roleCountView;

    /// <summary>Creates an empty facts snapshot.</summary>
    public AgentPinnedGoalFacts()
    {
        _castabilityView = new(_castability);
        _roleCountView = new(_roleCount);
    }

    /// <summary>Complete facts for exact canonical printing IDs.</summary>
    public IReadOnlyDictionary<Guid, AgentCardFacts> Castability
    {
        get => _castabilityView;
        init
        {
            _castability = CopyCompleteFacts(value);
            _castabilityView = new(_castability);
        }
    }

    /// <summary>Resolved role-assignment facts keyed by canonical card ID.</summary>
    public IReadOnlyDictionary<Guid, ScryfallCardData> RoleCount
    {
        get => _roleCountView;
        init
        {
            _roleCount = CopyCompleteFacts(value);
            _roleCountView = new(_roleCount);
        }
    }

    /// <summary>Adds a complete castability projection if its printing ID is unpinned.</summary>
    public bool TryPinCastability(Guid id, AgentCardFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        return _castability.TryAdd(id, facts);
    }

    /// <summary>Adds a resolved role projection if its card ID is unpinned.</summary>
    public bool TryPinRoleCount(Guid id, ScryfallCardData facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        return _roleCount.TryAdd(id, facts);
    }

    private static Dictionary<Guid, TFacts> CopyCompleteFacts<TFacts>(IReadOnlyDictionary<Guid, TFacts> facts)
        where TFacts : class =>
        // Why: Older snapshots recorded null lookup results that should be retried.
        facts.Where(entry => entry.Value is not null).ToDictionary(entry => entry.Key, entry => entry.Value);
}
