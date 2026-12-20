using DeckFlow.Core.CutLab;
using DeckFlow.Core.Manabase;
using DeckFlow.Web.Models;

namespace DeckFlow.Web.Services.CutLab;

/// <summary>Builds the Cut Lab page's card-text and combo-badge view dictionaries from the raw analysis inputs.</summary>
internal static class CutLabPagePresentation
{
    internal static IReadOnlyDictionary<string, CutLabCardTextView> BuildCardTextByCardName(
        IReadOnlyList<CutLabPoolCard> pool,
        IReadOnlyList<ScryfallCardData> preResolvedCards)
    {
        IReadOnlyDictionary<string, ScryfallCardData> resolvedByName = CutLabCardNames.ToLastWinsDictionary(
            preResolvedCards,
            card => card.Name);
        Dictionary<string, CutLabCardTextView> cardTextByCardName = new(StringComparer.OrdinalIgnoreCase);

        foreach (CutLabPoolCard card in pool)
        {
            if (resolvedByName.TryGetValue(CutLabCardNames.Normalize(card.Name), out ScryfallCardData? resolvedCard))
            {
                (string? power, string? toughness) = ResolvePowerAndToughness(resolvedCard);
                cardTextByCardName[card.Name] = new CutLabCardTextView
                {
                    TypeLine = resolvedCard.TypeLine,
                    ManaCost = resolvedCard.ManaCost,
                    SetCode = resolvedCard.Set,
                    CollectorNumber = resolvedCard.CollectorNumber,
                    OracleText = ResolveOracleText(resolvedCard),
                    Power = power,
                    Toughness = toughness,
                    Cmc = card.LastKnownCmc,
                    CastPercent = card.LastKnownCastPercent,
                };
            }
        }

        return cardTextByCardName;
    }

    private static string? ResolveOracleText(ScryfallCardData card)
    {
        if (!string.IsNullOrWhiteSpace(card.OracleText))
        {
            return card.OracleText;
        }

        if (card.CardFaces is not { Count: > 0 } faces)
        {
            return card.OracleText;
        }

        string joined = string.Join(
            "\n\n//\n\n",
            faces
                .Where(face => !string.IsNullOrWhiteSpace(face.OracleText))
                .Select(face => string.IsNullOrWhiteSpace(face.Name)
                    ? face.OracleText!.Trim()
                    : $"{face.Name}\n{face.OracleText!.Trim()}"));

        return joined.Length > 0 ? joined : card.OracleText;
    }

    private static (string? Power, string? Toughness) ResolvePowerAndToughness(ScryfallCardData card)
    {
        var power = card.Power;
        var toughness = card.Toughness;
        if (string.IsNullOrWhiteSpace(card.OracleText)
            && (string.IsNullOrWhiteSpace(power) || string.IsNullOrWhiteSpace(toughness))
            && card.CardFaces is { Count: > 0 })
        {
            power = card.CardFaces[0].Power;
            toughness = card.CardFaces[0].Toughness;
        }

        return !string.IsNullOrWhiteSpace(power) && !string.IsNullOrWhiteSpace(toughness)
            ? (power, toughness)
            : (null, null);
    }

    internal static IReadOnlyDictionary<string, CutLabComboBadgeView> BuildComboBadgeByCardName(
        IReadOnlyDictionary<string, CutLabCardComboMembership> cardComboMembership)
    {
        Dictionary<string, CutLabComboBadgeView> comboBadgeByCardName = new(CutLabCardNames.Comparer);

        foreach ((string normalizedCardName, CutLabCardComboMembership membership) in cardComboMembership)
        {
            if (CutLabSharedHelpers.DescribeComboBadge(membership) is { } badge)
            {
                comboBadgeByCardName[normalizedCardName] = new CutLabComboBadgeView
                {
                    BadgeState = badge.State,
                    Context = badge.Context,
                };
            }
        }

        return comboBadgeByCardName;
    }
}
