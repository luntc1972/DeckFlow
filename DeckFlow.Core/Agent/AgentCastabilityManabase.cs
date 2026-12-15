using DeckFlow.Core.Analysis;
using DeckFlow.Core.Manabase;

namespace DeckFlow.Core.Agent;

/// <summary>Adapts caller-supplied facts to the standard manabase classification profile.</summary>
internal static class AgentCastabilityManabase
{
    // Why: Web seeds its bundled accuracy flag on and restricted lands off.
    internal const bool IsSingleton = true;
    internal const bool RampCreditV2 = true;
    internal const bool LandRampSim = true;
    internal const bool PayLifeUntapped = true;
    internal const bool CheckLandUntapped = true;
    internal const bool RestrictedLands = false;

    internal static ManabaseDeck Classify(IReadOnlyList<CardFact> cards)
        => ManabaseClassifier.Classify(cards, IsSingleton, RampCreditV2, LandRampSim,
            PayLifeUntapped, CheckLandUntapped, RestrictedLands);

    internal static string? PrintedManaCost(AgentCardFacts facts)
        // Why: A multiface spell uses its front face's cost, even when that face has no printed cost.
        => facts.Faces?.FirstOrDefault() is { } front ? front.ManaCost : facts.ManaCost;

    internal static CardFact ToCardFact(
        AgentCardQuantity entry, AgentCardFacts facts, string name, string[] commanderIdentity)
    {
        AgentCardFaceFacts? front = facts.Faces?.FirstOrDefault();
        string typeLine = (front is null ? facts.TypeLine : front.TypeLine) ?? "";
        string? manaCost = PrintedManaCost(facts);
        string frontText = (front is null ? facts.OracleText : front.OracleText) ?? "";
        string[] faceTexts = facts.Faces?.Select(face => face.OracleText ?? "").ToArray() ?? [];
        string oracleText = faceTexts.Length == 0 ? frontText : string.Join("\n", faceTexts);
        string[] types = Types(typeLine);
        bool frontIsLand = types.Contains("Land", StringComparer.OrdinalIgnoreCase);
        // Why: Only a modal double-faced card can be played as its land back face.
        AgentCardFaceFacts? backLand = !frontIsLand
            && string.Equals(facts.Layout, "modal_dfc", StringComparison.OrdinalIgnoreCase)
            ? facts.Faces?.Skip(1).FirstOrDefault(face =>
                Types(face.TypeLine ?? "").Contains("Land", StringComparer.OrdinalIgnoreCase))
            : null;
        string? landText = frontIsLand ? frontText : backLand?.OracleText;
        string productionText = backLand is null ? frontText : backLand.OracleText ?? "";
        string[] productionTypes = backLand is null ? types : Types(backLand.TypeLine ?? "");

        return new CardFact
        {
            // Why: Conditional Mox rules and the simulation seed use canonical card names.
            Name = name,
            Quantity = entry.Quantity,
            ManaCost = manaCost,
            ManaValue = ManaCostParser.Parse(manaCost).ManaValue,
            TypeLine = typeLine,
            OracleText = oracleText,
            FrontFaceOracleText = frontText,
            FaceOracleTexts = faceTexts,
            IsCommander = entry.Zone == AgentZone.CommandZone,
            Layout = facts.Layout,
            HasLandFace = frontIsLand || backLand is not null,
            LandFaceOracleText = landText,
            ManaAmount = ManaProductionAmount.Parse(oracleText),
            // Why: An empty supplied list is authoritative, so infer only when the field is missing.
            ProducedMana = facts.ProducedMana ?? AgentGoldfishManabase.ProducedMana(
                OracleText.StripReminderText(productionText).Trim(),
                productionTypes, frontIsLand || backLand is not null, commanderIdentity),
        };
    }

    private static string[] Types(string typeLine)
        => typeLine.Split(['—', '–', ' '], StringSplitOptions.RemoveEmptyEntries);
}
