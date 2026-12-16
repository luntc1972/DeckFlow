namespace DeckFlow.Web.Tests;

/// <summary>
/// Complete prompts captured from placeholder-test failures on Windows .NET.
/// LF goldens match emitted prompts after NormalizeForGoldenComparison normalizes line endings.
/// </summary>
internal static class BracketPromptGoldens
{
    public static string Classification(string platform) => platform switch
    {
        "ChatGPT" =>
            "EXECUTE NOW — perform the entire task defined below and output the complete result in this reply. Do not ask which task to run, do not ask for confirmation, and do not wait for further instructions; the full task is specified below.\n" +
            "\n" +
            "## Bracket Classification: Literal classification deck\n" +
            "\n" +
            "This deck classifies as **Bracket 3: Clash**.\n" +
            "\n" +
            "## WHY THIS BRACKET\n" +
            "\n" +
            "- 1 Game Changer (B3: at most 3).\n" +
            "  - Disruption: Cyclonic Rift.\n" +
            "- 0 Permanent Fast Mana Game Changers (B3: at most 0).\n" +
            "- No two-card win combos detected.\n" +
            "- No mass land denial detected.\n" +
            "- Commander ruleset effective 2026-12-14.\n" +
            "\n" +
            "Recommend only real, Commander-legal cards you are sure exist. If unsure of a card's name or text, say so plainly; do not guess.\n" +
            "\n",
        "Claude" =>
            "<bracket_classification>\n" +
            "<deck_name>Literal classification deck</deck_name>\n" +
            "<verdict>This deck classifies as Bracket 3: Clash.</verdict>\n" +
            "\n" +
            "<why_this_bracket>\n" +
            "WHY THIS BRACKET\n" +
            "\n" +
            "- 1 Game Changer (B3: at most 3).\n" +
            "  - Disruption: Cyclonic Rift.\n" +
            "- 0 Permanent Fast Mana Game Changers (B3: at most 0).\n" +
            "- No two-card win combos detected.\n" +
            "- No mass land denial detected.\n" +
            "- Commander ruleset effective 2026-12-14.\n" +
            "</why_this_bracket>\n" +
            "\n" +
            "<recommendation_guidance>\n" +
            "When recommending cards, choose only real, Commander-legal cards you are sure exist. If unsure of a card's name or text, say so plainly; do not guess.\n" +
            "</recommendation_guidance>\n" +
            "</bracket_classification>\n",
        "Gemini" =>
            "You are an expert Commander deck analyst. Review the following bracket classification and provide guidance.\n" +
            "\n" +
            "Think carefully through the evidence before responding.\n" +
            "\n" +
            "## Bracket Classification: Literal classification deck\n" +
            "\n" +
            "This deck classifies as **Bracket 3: Clash**.\n" +
            "\n" +
            "## WHY THIS BRACKET\n" +
            "\n" +
            "- 1 Game Changer (B3: at most 3).\n" +
            "  - Disruption: Cyclonic Rift.\n" +
            "- 0 Permanent Fast Mana Game Changers (B3: at most 0).\n" +
            "- No two-card win combos detected.\n" +
            "- No mass land denial detected.\n" +
            "- Commander ruleset effective 2026-12-14.\n" +
            "\n" +
            "Suggest only real, Commander-legal cards you are sure exist. If unsure of a card's name or text, say so plainly; do not guess.\n" +
            "\n",
        _ => throw new ArgumentOutOfRangeException(nameof(platform), platform, "Unknown platform."),
    };

    public static string Balancer(string platform) => platform switch
    {
        "ChatGPT" =>
            "EXECUTE NOW — perform the entire task defined below and output the complete result in this reply. Do not ask which task to run, do not ask for confirmation, and do not wait for further instructions; the full task is specified below.\n" +
            "\n" +
            "## Bracket Classification: Literal balancer deck\n" +
            "\n" +
            "This deck classifies as **Bracket 5: Unlimited**.\n" +
            "\n" +
            "## WHY THIS BRACKET\n" +
            "\n" +
            "- Tier 4 is ruled out by mass land denial.\n" +
            "- 4 Game Changers.\n" +
            "  - Disruption: Cyclonic Rift.\n" +
            "  - Resource Advantage: The One Ring.\n" +
            "  - Permanent Fast Mana: Mana Vault; Mox Diamond.\n" +
            "- 2 Permanent Fast Mana Game Changers.\n" +
            "- 2-card win combo: Thassa's Oracle + Demonic Consultation.\n" +
            "- 2-card win combo: Thassa's Oracle + Tainted Pact.\n" +
            "- Mass land denial (Bracket 5 floor reason): Armageddon; Ravages of War.\n" +
            "- Extra-turn cards for review: Time Warp; Temporal Manipulation.\n" +
            "- Commander ruleset effective 2026-12-14.\n" +
            "\n" +
            "Recommend only real, Commander-legal cards you are sure exist. If unsure of a card's name or text, say so plainly; do not guess.\n" +
            "\n" +
            "## FLOOR VIOLATIONS — cards that exceed B2 Battlecruiser\n" +
            "\n" +
            "- 4 Game Changers: Cyclonic Rift; The One Ring; Mana Vault; Mox Diamond.\n" +
            "- 2 Permanent Fast Mana Game Changers: Mana Vault; Mox Diamond.\n" +
            "- Two-card win combos: Thassa's Oracle; Demonic Consultation; Tainted Pact.\n" +
            "- Mass land denial: Armageddon; Ravages of War.\n" +
            "\n" +
            "## STARTER CUTS to reach B2 Battlecruiser\n" +
            "\n" +
            "- Run no Game Changers.\n" +
            "- Cut Thassa's Oracle or Demonic Consultation: breaks a two-card win combo.\n" +
            "- Cut Thassa's Oracle or Tainted Pact: breaks a two-card win combo.\n" +
            "- Remove mass land denial: Armageddon; Ravages of War.\n" +
            "\n" +
            "A starting point, not a verdict — use an AI to turn these into power-equivalent swaps.\n",
        "Claude" =>
            "<bracket_classification>\n" +
            "<deck_name>Literal balancer deck</deck_name>\n" +
            "<verdict>This deck classifies as Bracket 5: Unlimited.</verdict>\n" +
            "\n" +
            "<why_this_bracket>\n" +
            "WHY THIS BRACKET\n" +
            "\n" +
            "- Tier 4 is ruled out by mass land denial.\n" +
            "- 4 Game Changers.\n" +
            "  - Disruption: Cyclonic Rift.\n" +
            "  - Resource Advantage: The One Ring.\n" +
            "  - Permanent Fast Mana: Mana Vault; Mox Diamond.\n" +
            "- 2 Permanent Fast Mana Game Changers.\n" +
            "- 2-card win combo: Thassa's Oracle + Demonic Consultation.\n" +
            "- 2-card win combo: Thassa's Oracle + Tainted Pact.\n" +
            "- Mass land denial (Bracket 5 floor reason): Armageddon; Ravages of War.\n" +
            "- Extra-turn cards for review: Time Warp; Temporal Manipulation.\n" +
            "- Commander ruleset effective 2026-12-14.\n" +
            "</why_this_bracket>\n" +
            "\n" +
            "<recommendation_guidance>\n" +
            "When recommending cards, choose only real, Commander-legal cards you are sure exist. If unsure of a card's name or text, say so plainly; do not guess.\n" +
            "</recommendation_guidance>\n" +
            "\n" +
            "<balancer>\n" +
            "<floor_violations heading=\"FLOOR VIOLATIONS — cards that exceed B2 Battlecruiser\">\n" +
            "- 4 Game Changers: Cyclonic Rift; The One Ring; Mana Vault; Mox Diamond.\n" +
            "- 2 Permanent Fast Mana Game Changers: Mana Vault; Mox Diamond.\n" +
            "- Two-card win combos: Thassa's Oracle; Demonic Consultation; Tainted Pact.\n" +
            "- Mass land denial: Armageddon; Ravages of War.\n" +
            "</floor_violations>\n" +
            "\n" +
            "<starter_cuts heading=\"STARTER CUTS to reach B2 Battlecruiser\">\n" +
            "- Run no Game Changers.\n" +
            "- Cut Thassa's Oracle or Demonic Consultation: breaks a two-card win combo.\n" +
            "- Cut Thassa's Oracle or Tainted Pact: breaks a two-card win combo.\n" +
            "- Remove mass land denial: Armageddon; Ravages of War.\n" +
            "A starting point, not a verdict — use an AI to turn these into power-equivalent swaps.\n" +
            "</starter_cuts>\n" +
            "</balancer>\n" +
            "</bracket_classification>\n",
        "Gemini" =>
            "You are an expert Commander deck analyst. Review the following bracket classification and provide guidance.\n" +
            "\n" +
            "Think carefully through the evidence before responding.\n" +
            "\n" +
            "## Bracket Classification: Literal balancer deck\n" +
            "\n" +
            "This deck classifies as **Bracket 5: Unlimited**.\n" +
            "\n" +
            "## WHY THIS BRACKET\n" +
            "\n" +
            "- Tier 4 is ruled out by mass land denial.\n" +
            "- 4 Game Changers.\n" +
            "  - Disruption: Cyclonic Rift.\n" +
            "  - Resource Advantage: The One Ring.\n" +
            "  - Permanent Fast Mana: Mana Vault; Mox Diamond.\n" +
            "- 2 Permanent Fast Mana Game Changers.\n" +
            "- 2-card win combo: Thassa's Oracle + Demonic Consultation.\n" +
            "- 2-card win combo: Thassa's Oracle + Tainted Pact.\n" +
            "- Mass land denial (Bracket 5 floor reason): Armageddon; Ravages of War.\n" +
            "- Extra-turn cards for review: Time Warp; Temporal Manipulation.\n" +
            "- Commander ruleset effective 2026-12-14.\n" +
            "\n" +
            "Suggest only real, Commander-legal cards you are sure exist. If unsure of a card's name or text, say so plainly; do not guess.\n" +
            "\n" +
            "## FLOOR VIOLATIONS — cards that exceed B2 Battlecruiser\n" +
            "\n" +
            "- 4 Game Changers: Cyclonic Rift; The One Ring; Mana Vault; Mox Diamond.\n" +
            "- 2 Permanent Fast Mana Game Changers: Mana Vault; Mox Diamond.\n" +
            "- Two-card win combos: Thassa's Oracle; Demonic Consultation; Tainted Pact.\n" +
            "- Mass land denial: Armageddon; Ravages of War.\n" +
            "\n" +
            "## STARTER CUTS to reach B2 Battlecruiser\n" +
            "\n" +
            "- Run no Game Changers.\n" +
            "- Cut Thassa's Oracle or Demonic Consultation: breaks a two-card win combo.\n" +
            "- Cut Thassa's Oracle or Tainted Pact: breaks a two-card win combo.\n" +
            "- Remove mass land denial: Armageddon; Ravages of War.\n" +
            "\n" +
            "A starting point, not a verdict — use an AI to turn these into power-equivalent swaps.\n",
        _ => throw new ArgumentOutOfRangeException(nameof(platform), platform, "Unknown platform."),
    };

    public static string ComboDetectionUnavailable(string platform) => platform switch
    {
        "ChatGPT" =>
            "EXECUTE NOW — perform the entire task defined below and output the complete result in this reply. Do not ask which task to run, do not ask for confirmation, and do not wait for further instructions; the full task is specified below.\n" +
            "\n" +
            "## Bracket Classification: Literal unavailable combo deck\n" +
            "\n" +
            "This deck classifies as **Bracket 2: Battlecruiser**.\n" +
            "\n" +
            "## WHY THIS BRACKET\n" +
            "\n" +
            "- 0 Game Changers (B2: at most 0).\n" +
            "- 0 Permanent Fast Mana Game Changers (B2: at most 0).\n" +
            "- Two-card combo detection unavailable.\n" +
            "- No mass land denial detected.\n" +
            "- Provisional floor: a complete two-card combo could raise this floor.\n" +
            "- Commander ruleset effective 2026-12-14.\n" +
            "\n" +
            "Recommend only real, Commander-legal cards you are sure exist. If unsure of a card's name or text, say so plainly; do not guess.\n" +
            "\n",
        "Claude" =>
            "<bracket_classification>\n" +
            "<deck_name>Literal unavailable combo deck</deck_name>\n" +
            "<verdict>This deck classifies as Bracket 2: Battlecruiser.</verdict>\n" +
            "\n" +
            "<why_this_bracket>\n" +
            "WHY THIS BRACKET\n" +
            "\n" +
            "- 0 Game Changers (B2: at most 0).\n" +
            "- 0 Permanent Fast Mana Game Changers (B2: at most 0).\n" +
            "- Two-card combo detection unavailable.\n" +
            "- No mass land denial detected.\n" +
            "- Provisional floor: a complete two-card combo could raise this floor.\n" +
            "- Commander ruleset effective 2026-12-14.\n" +
            "</why_this_bracket>\n" +
            "\n" +
            "<recommendation_guidance>\n" +
            "When recommending cards, choose only real, Commander-legal cards you are sure exist. If unsure of a card's name or text, say so plainly; do not guess.\n" +
            "</recommendation_guidance>\n" +
            "</bracket_classification>\n",
        "Gemini" =>
            "You are an expert Commander deck analyst. Review the following bracket classification and provide guidance.\n" +
            "\n" +
            "Think carefully through the evidence before responding.\n" +
            "\n" +
            "## Bracket Classification: Literal unavailable combo deck\n" +
            "\n" +
            "This deck classifies as **Bracket 2: Battlecruiser**.\n" +
            "\n" +
            "## WHY THIS BRACKET\n" +
            "\n" +
            "- 0 Game Changers (B2: at most 0).\n" +
            "- 0 Permanent Fast Mana Game Changers (B2: at most 0).\n" +
            "- Two-card combo detection unavailable.\n" +
            "- No mass land denial detected.\n" +
            "- Provisional floor: a complete two-card combo could raise this floor.\n" +
            "- Commander ruleset effective 2026-12-14.\n" +
            "\n" +
            "Suggest only real, Commander-legal cards you are sure exist. If unsure of a card's name or text, say so plainly; do not guess.\n" +
            "\n",
        _ => throw new ArgumentOutOfRangeException(nameof(platform), platform, "Unknown platform."),
    };
}
