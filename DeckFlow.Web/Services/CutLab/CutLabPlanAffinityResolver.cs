using DeckFlow.Core.Analysis;
using DeckFlow.Core.CutLab;
using DeckFlow.Web.Models.CutLab;

namespace DeckFlow.Web.Services.CutLab;

/// <summary>
/// Describes how strongly a pool card supports the checked plan profile.
/// </summary>
public sealed record CutLabPlanAffinity(
    IReadOnlyList<CutLabPlanAffinityTheme> OffPlanThemes,
    int Score,
    bool IsInCheckedCommanderTheme = false)
{
    /// <summary>Gets whether this card matches at least one checked plan signal.</summary>
    public bool IsOnPlan => Score > 0;

    /// <summary>Gets the affinity used when no plan evidence applies.</summary>
    public static CutLabPlanAffinity Neutral { get; } = new([], 0);
}

/// <summary>Identifies an unchecked commander theme supporting a pool card.</summary>
public sealed record CutLabPlanAffinityTheme(string Slug, string DisplayName);

/// <summary>
/// Resolves checked strategy and commander-theme membership for a Cut Lab pool.
/// </summary>
public static class CutLabPlanAffinityResolver
{
    // Why: ComboProtectionRank remains the dominant proposal tier because CutLabCutRoundEngine applies it as the primary OrderBy key and plan affinity only as ThenBy. This cap separately keeps "matches one box", "matches two", and "matches three or more" distinguishable without unbounded growth.
    internal const int OnPlanScoreCap = 3;

    /// <summary>Resolves plan affinity for every card in <paramref name="pool"/>.</summary>
    public static IReadOnlyDictionary<string, CutLabPlanAffinity> ResolveAll(
        IReadOnlyList<CutLabAnalyzedCard> pool,
        CutLabPlanProfile? planProfile,
        IReadOnlyDictionary<string, IReadOnlyList<string>> themeCardNamesBySlug,
        IReadOnlyList<CutLabCommanderTheme> allKnownThemes)
    {
        ArgumentNullException.ThrowIfNull(pool);
        ArgumentNullException.ThrowIfNull(themeCardNamesBySlug);
        ArgumentNullException.ThrowIfNull(allKnownThemes);

        IReadOnlyList<string> effectiveStrategies = CutLabArchetypeCatalog.EffectiveStrategies(planProfile);
        if (planProfile is null || (effectiveStrategies.Count == 0 && planProfile.CommanderThemes.Count == 0))
        {
            return CutLabCardNames.ToLastWinsDictionary(pool, card => card.Name, _ => CutLabPlanAffinity.Neutral);
        }

        Dictionary<string, HashSet<string>> normalizedThemeCards = BuildThemeCardIndex(themeCardNamesBySlug);
        HashSet<string> checkedThemeSlugs = new(planProfile.CommanderThemes.Select(theme => theme.Slug), StringComparer.OrdinalIgnoreCase);
        HashSet<string> checkedStrategySlugs = new(effectiveStrategies, StringComparer.OrdinalIgnoreCase);
        Dictionary<string, CutLabCommanderTheme> knownThemesBySlug = allKnownThemes
            .GroupBy(theme => theme.Slug, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Last(), StringComparer.OrdinalIgnoreCase);
        IReadOnlyList<CutLabCommanderTheme> checkedThemes = planProfile.CommanderThemes
            .Select(theme => knownThemesBySlug.TryGetValue(theme.Slug, out CutLabCommanderTheme? knownTheme)
                ? knownTheme
                : new CutLabCommanderTheme { Slug = theme.Slug })
            // Why: Commander-implied themes supplement a user plan without changing EDHREC evidence availability.
            .Concat(CutLabLocalThemeMatcher.ImpliedThemes(pool.Where(card => card.IsCommander))
                .Where(checkedThemeSlugs.Add)
                .Select(slug => new CutLabCommanderTheme { Slug = slug }))
            .ToArray();
        IReadOnlyList<CutLabCommanderTheme> offPlanThemes = allKnownThemes
            .Where(theme => !checkedThemeSlugs.Contains(theme.Slug))
            .ToArray();
        IReadOnlyList<DeckPlanStrategyEntry> checkedStrategies = DeckPlanStrategyCatalog.Entries
            .Where(strategy => checkedStrategySlugs.Contains(strategy.Slug))
            .ToArray();

        return CutLabCardNames.ToLastWinsDictionary(pool, card => card.Name, card => ResolveCard(
            card,
            checkedThemes,
            offPlanThemes,
            checkedStrategies,
            normalizedThemeCards));
    }

    /// <summary>Gets a card's affinity, returning neutral when it is absent from the resolved pool.</summary>
    public static CutLabPlanAffinity For(IReadOnlyDictionary<string, CutLabPlanAffinity> affinities, string cardName)
    {
        ArgumentNullException.ThrowIfNull(affinities);
        ArgumentNullException.ThrowIfNull(cardName);

        return affinities.TryGetValue(CutLabCardNames.Normalize(cardName), out CutLabPlanAffinity? affinity)
            ? affinity
            : CutLabPlanAffinity.Neutral;
    }

    private static Dictionary<string, HashSet<string>> BuildThemeCardIndex(IReadOnlyDictionary<string, IReadOnlyList<string>> themeCardNamesBySlug)
    {
        Dictionary<string, HashSet<string>> index = new(StringComparer.OrdinalIgnoreCase);
        foreach ((string slug, IReadOnlyList<string> names) in themeCardNamesBySlug)
        {
            index[slug] = new HashSet<string>(names.Select(CutLabCardNames.Normalize), CutLabCardNames.Comparer);
        }

        return index;
    }

    private static CutLabPlanAffinity ResolveCard(
        CutLabAnalyzedCard card,
        IReadOnlyList<CutLabCommanderTheme> checkedThemes,
        IReadOnlyList<CutLabCommanderTheme> offPlanThemes,
        IReadOnlyList<DeckPlanStrategyEntry> checkedStrategies,
        IReadOnlyDictionary<string, HashSet<string>> normalizedThemeCards)
    {
        string normalizedName = CutLabCardNames.Normalize(card.Name);
        IReadOnlySet<string> madeFamilies = TokenFamilyCatalog.GetMadeTokenFamilies(card.SemanticProfile?.OracleText);
        int onPlanThemeCount = checkedThemes.Count(theme =>
            IsThemeMember(theme.Slug, normalizedName, normalizedThemeCards) || CutLabLocalThemeMatcher.Matches(theme.Slug, card, madeFamilies));
        CutLabPlanAffinityTheme[] resolvedOffPlanThemes = offPlanThemes
            .Where(theme => IsThemeMember(theme.Slug, normalizedName, normalizedThemeCards))
            .Select(theme => new CutLabPlanAffinityTheme(theme.Slug, theme.DisplayName))
            .ToArray();
        int onPlanStrategyCount = checkedStrategies.Count(strategy => DeckPlanStrategyCatalog.MatchesCategories(strategy, card.Categories));
        int score = Math.Min(onPlanThemeCount + onPlanStrategyCount, OnPlanScoreCap);

        return score == 0 && resolvedOffPlanThemes.Length == 0
            ? CutLabPlanAffinity.Neutral
            : new CutLabPlanAffinity(resolvedOffPlanThemes, score, onPlanThemeCount > 0);
    }

    private static bool IsThemeMember(string slug, string normalizedName, IReadOnlyDictionary<string, HashSet<string>> normalizedThemeCards) =>
        normalizedThemeCards.TryGetValue(slug, out HashSet<string>? names) && names.Contains(normalizedName);
}
