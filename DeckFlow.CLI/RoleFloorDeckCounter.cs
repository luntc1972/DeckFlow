using DeckFlow.Core.CutLab;
using DeckFlow.Core.Integration;
using DeckFlow.Web.Services.CutLab;

namespace DeckFlow.CLI;

/// <summary>Counts target roles in a research deck.</summary>
internal sealed class RoleFloorDeckCounter
{
    private readonly IReadOnlyDictionary<string, IReadOnlyList<string>> _rolesByCardName;
    private readonly IReadOnlyDictionary<string, string> _frontOracleTextByCardName;
    private readonly IReadOnlyDictionary<string, IReadOnlySet<string>> _enabledFamiliesByCardName;
    private readonly RoleFloorComboIndex _comboIndex;
    private readonly IReadOnlyCollection<string> _targetRoles;

    /// <summary>Creates a counter for the supplied research inputs.</summary>
    /// <param name="rolesByCardName">Known roles keyed by card name.</param>
    /// <param name="frontOracleTextByCardName">Front-face oracle text keyed by card name.</param>
    /// <param name="comboIndex">Commander Spellbook variants available to the research harness.</param>
    /// <param name="targetRoles">Roles to include in the counts.</param>
    public RoleFloorDeckCounter(
        IReadOnlyDictionary<string, IReadOnlyList<string>> rolesByCardName,
        IReadOnlyDictionary<string, string> frontOracleTextByCardName,
        RoleFloorComboIndex comboIndex,
        IReadOnlyCollection<string> targetRoles)
    {
        _rolesByCardName = CutLabCardNames.ToLastWinsDictionary(rolesByCardName, pair => pair.Key, pair => pair.Value);
        _frontOracleTextByCardName = CutLabCardNames.ToLastWinsDictionary(frontOracleTextByCardName, pair => pair.Key, pair => pair.Value);
        _enabledFamiliesByCardName = _frontOracleTextByCardName.ToDictionary(
            pair => pair.Key, pair => CutLabTokenRampPass.GetEnabledTokenFamilies([pair.Value]), CutLabCardNames.Comparer);
        _comboIndex = comboIndex;
        _targetRoles = targetRoles;
    }

    /// <summary>Counts roles for the supplied deck.</summary>
    public IReadOnlyDictionary<string, int> CountRoles(
        IReadOnlyCollection<string> mainboardCards,
        IReadOnlyCollection<string> commanderCards)
    {
        var cards = mainboardCards.Concat(commanderCards).Select(CutLabCardNames.Normalize)
            .ToHashSet(CutLabCardNames.Comparer);
        var enabledFamilies = new HashSet<string>(StringComparer.Ordinal);
        foreach (string card in cards)
        {
            if (_enabledFamiliesByCardName.TryGetValue(card, out IReadOnlySet<string>? families))
            {
                enabledFamilies.UnionWith(families);
            }
        }

        IReadOnlyList<SpellbookCombo> included = _comboIndex.FindIncluded(cards, commanderCards);
        var combosByCard = included.Count == 0 ? null : included
            .SelectMany(combo => combo.CardNames.Select(name => (Name: CutLabCardNames.Normalize(name), Combo: combo)))
            .ToLookup(piece => piece.Name, piece => piece.Combo, CutLabCardNames.Comparer);

        var roleCounts = _targetRoles.ToDictionary(role => role, _ => 0, StringComparer.Ordinal);
        foreach (string card in cards)
        {
            IReadOnlyList<string> roles = _rolesByCardName.GetValueOrDefault(card) ?? [];
            if (enabledFamilies.Count > 0)
            {
                roles = CutLabTokenRampPass.Apply(enabledFamilies, _frontOracleTextByCardName.GetValueOrDefault(card), roles);
            }

            if (combosByCard is not null && combosByCard.Contains(card))
            {
                roles = CutLabComboWinconPass.Apply(true, new CutLabCardComboMembership(combosByCard[card].ToArray(), []), roles);
            }

            foreach (string role in roles)
            {
                if (roleCounts.ContainsKey(role))
                {
                    roleCounts[role]++;
                }
            }
        }

        return roleCounts;
    }
}
