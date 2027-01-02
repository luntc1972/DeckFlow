using static DeckFlow.Core.Goldfish.GoldfishCard;
using Permanent = DeckFlow.Core.Goldfish.GoldfishPlayer.Permanent;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishMana
{
    private readonly ArtifactGroups? _groups = useArtifactGroups ? new() : null;

    private sealed class RitualSources(List<Mana> floating, int treasure)
    {
        internal List<Mana> Floating { get; } = [.. floating];
        internal HashSet<Permanent> Spent { get; } = [];
        internal HashSet<Permanent>? PowerSpent { get; set; }
        internal HashSet<Permanent>? Sacrificed { get; private set; }
        internal ManaColor LandSacrificeColors { get; set; }
        internal Dictionary<Permanent, int> ChargeSpent { get; } = [];
        internal int UntrackedTreasuresSpent { get; set; }
        internal int Treasure { get; set; } = treasure;

        internal RitualSources Fork()
        {
            var copy = new RitualSources(Floating, Treasure)
            {
                LandSacrificeColors = LandSacrificeColors,
                UntrackedTreasuresSpent = UntrackedTreasuresSpent,
                PowerSpent = PowerSpent is null ? null : [.. PowerSpent],
                Sacrificed = Sacrificed is null ? null : [.. Sacrificed],
            };
            copy.Spent.UnionWith(Spent);
            foreach (var (piece, charges) in ChargeSpent)
            {
                copy.ChargeSpent.Add(piece, charges);
            }
            return copy;
        }

        internal void Sacrifice(Permanent source)
        {
            Spent.Add(source);
            (Sacrificed ??= []).Add(source);
        }
    }

    // Replay the exact first-choice payment. A ritual can split a pair even when the target needs both members.
    private void SpendGroupedForecast(RitualSources forecast, Mana output)
    {
        int floating = forecast.Floating.Count;
        for (int i = 0; i < _sourceCount; i++)
        {
            if (_spent[i] == 0)
            {
                continue;
            }

            Mana remaining = _sources[i] with { Amount = _sources[i].Amount - _spent[i] };
            if (i < floating)
            {
                forecast.Floating[i] = remaining;
            }
            else if (i == floating)
            {
                int needed = _spent[i];
                forecast.Treasure -= needed;
                // The committed token payment consumes the newest available Treasure first.
                for (int j = player.Board.Count - 1; j >= 0 && needed > 0; j--)
                {
                    var token = player.Board[j];
                    if (AvailableTreasure(token, forecast))
                    {
                        forecast.Sacrifice(token);
                        needed--;
                    }
                }
                // Aggregated Treasures have no battlefield objects in decks without token tracking.
                forecast.UntrackedTreasuresSpent += needed;
            }
            else if (_owners[i] is { } owner)
            {
                if (_sources[i].ConsumesCharge)
                {
                    forecast.ChargeSpent[owner] = forecast.ChargeSpent.GetValueOrDefault(owner) + _spent[i];
                    continue;
                }
                // A creature reserved for sacrifice may also tap, but its Treasure was already deducted.
                if (AvailableTreasure(owner, forecast))
                {
                    forecast.Treasure--;
                }
                if (SacrificesSource(i, owner))
                {
                    forecast.Sacrifice(owner);
                }
                else
                {
                    forecast.Spent.Add(owner);
                }
                if (AdditionalTap(owner, i) is { } helper)
                {
                    forecast.Spent.Add(helper);
                }
                if (remaining.Amount > 0)
                {
                    forecast.Floating.Add(remaining);
                }
            }
            else if (_powerSlots?.GetValueOrDefault(i) is { } powerSource)
            {
                (forecast.PowerSpent ??= []).Add(powerSource);
                if (remaining.Amount > 0)
                {
                    forecast.Floating.Add(remaining);
                }
            }
            else
            {
                _groups!.MarkSpent(forecast.Spent, i);
            }
        }
        if (output.Amount > 0)
        {
            forecast.Floating.Add(output);
        }
    }

    private bool CanPayWithOptions(Cost cost, int tax, Cost? reserve, int life, int manaSources, bool persistentReserve,
        int floatingCount = -1)
    {
        if (CanPayWithTapGrant(cost, tax, reserve, life, manaSources, persistentReserve, floatingCount))
        {
            return true;
        }

        if (_groups is null)
        {
            return false;
        }

        // Try the individual mana sources first. Convert only as many groups as could supply colored pips.
        int limit = cost.Symbols.Count + (reserve?.Symbols.Count ?? 0);
        int enabled = 0;
        while (enabled < limit && _groups.Switch(this, enabled, true))
        {
            enabled++;
            if (CanPayWithTapGrant(cost, tax, reserve, life, manaSources, persistentReserve, floatingCount))
            {
                return true;
            }
        }

        // Enables may append a hypothetical source and retry without refreshing.
        while (enabled > 0)
        {
            _groups.Switch(this, --enabled, false);
        }
        return false;
    }

    /// <summary>Maps each unit of mana to a disjoint set of permanents. Only a committed payment taps them.</summary>
    private sealed class ArtifactGroups
    {
        private readonly record struct Member(Permanent Piece, int Slot, Mana Original, int Priority = 0);
        private readonly record struct Group(int First, int Count);

        private readonly Dictionary<GoldfishTokenType, int> _costs = new();
        private readonly Dictionary<Permanent, int> _slots = new();
        private readonly Dictionary<Permanent, (int Group, int Member)> _assigned = new();
        private readonly List<Member> _members = new();
        private readonly List<Group> _groups = new();
        private readonly List<int> _alternatives = new();
        private int _start;

        // Convoke slots follow the mana slots so a reserved spell cannot spend them.
        // Offer the individual creatures first and switch off their slots when the group pays.
        internal void BindConvoke(GoldfishMana mana, Permanent creature, int slot)
        {
            if (!_assigned.TryGetValue(creature, out var position))
            {
                return;
            }

            _members[position.Member] = new(creature, slot, mana._sources[slot]);
            if (mana._sources[_start + position.Group].Amount > 0)
            {
                mana._sources[_start + position.Group] = default;
                _alternatives.Add(position.Group);
            }
        }

        internal void Refresh(GoldfishMana mana, GoldfishPlayer player, ReadOnlySpan<int> unavailable, ManaColor needed,
            HashSet<Permanent>? spent, ReservedPermanents reserved)
        {
            _costs.Clear();
            _slots.Clear();
            _members.Clear();
            _assigned.Clear();
            _groups.Clear();
            _alternatives.Clear();
            _start = mana._sourceCount;
            foreach (var source in player.Board)
            {
                if (source.Removed || source.Card.Rules.Count == 0)
                {
                    continue;
                }

                foreach (var rule in source.Card.Rules)
                {
                    if (rule.When == GoldfishRuleEvent.ManaAbility && source.Charge >= rule.MinimumCharge
                        && rule.Actions[0] is { Action: GoldfishOperation.TapArtifactsForMana, Resource: { } type } action)
                    {
                        _costs[type] = Math.Min(action.Count, _costs.GetValueOrDefault(type, int.MaxValue));
                    }
                }
            }
            if (_costs.Count == 0)
            {
                return;
            }

            for (int i = 0; i < _start; i++)
            {
                if (!mana._sources[i].ConsumesCharge && mana._owners[i] is { Artifact: true } owner)
                {
                    _slots[owner] = i;
                }
            }

            foreach (var (type, count) in _costs)
            {
                string subtype = type.ToString();
                int first = _members.Count;
                foreach (var piece in player.Board)
                {
                    if (!piece.Artifact || piece.Removed || piece.Tapped || mana._additionalTaps?.ContainsValue(piece) == true || spent?.Contains(piece) == true
                        || unavailable.Contains(piece.Id) || reserved.Contains(piece) || _assigned.ContainsKey(piece)
                        || (piece.ResourceToken != type && !piece.Card.Subtypes.Contains(subtype, StringComparer.OrdinalIgnoreCase)))
                    {
                        continue;
                    }

                    int slot = _slots.GetValueOrDefault(piece, -1);
                    Mana original = slot < 0 ? default : mana._sources[slot];
                    // Leave useful colored sources free, including a lone creature outside a complete group.
                    int priority = slot >= 0 ? 3 : piece.Creature ? 1 : 0;
                    ManaColor colors = slot >= 0 ? original.Colors : piece.Card.CreatureColors;
                    _members.Add(new(piece, slot, original, (colors & needed) != 0 ? priority + 1 : priority));
                }

                // Use otherwise idle artifacts before taking any away from another mana ability.
                int end = _members.Count;
                _members.Sort(first, end - first, MemberOrder);
                for (; first + count <= end; first += count)
                {
                    bool competing = _members[first + count - 1].Slot >= 0;
                    if (competing)
                    {
                        _alternatives.Add(_groups.Count);
                    }
                    _groups.Add(new(first, count));
                    mana.Add(competing ? default : new Mana(AnyColor, 1));
                    for (int i = first; i < first + count; i++)
                    {
                        _assigned.Add(_members[i].Piece, (_groups.Count - 1, i));
                    }
                }
            }
        }

        private static readonly Comparer<Member> MemberOrder = Comparer<Member>.Create((left, right) =>
            left.Priority.CompareTo(right.Priority));

        internal bool Switch(GoldfishMana mana, int alternative, bool grouped)
        {
            if (alternative >= _alternatives.Count)
            {
                return false;
            }

            int index = _alternatives[alternative];
            var group = _groups[index];
            mana._sources[_start + index] = grouped ? new Mana(AnyColor, 1) : default;
            for (int i = group.First; i < group.First + group.Count; i++)
            {
                var member = _members[i];
                if (member.Slot >= 0)
                {
                    mana._sources[member.Slot] = grouped ? default : member.Original;
                }
            }
            return true;
        }

        internal void MarkSpent(HashSet<Permanent> spent, int slot)
        {
            var group = _groups[slot - _start];
            for (int i = group.First; i < group.First + group.Count; i++)
            {
                spent.Add(_members[i].Piece);
            }
        }

        internal void Commit(GoldfishPlayer player, int slot)
        {
            var group = _groups[slot - _start];
            for (int i = group.First; i < group.First + group.Count; i++)
            {
                player.Tap(_members[i].Piece);
            }
        }
    }
}
