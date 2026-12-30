namespace DeckFlow.Core.Goldfish;

/// <summary>Recognizes continuous casting limits from individual lines of Oracle text.</summary>
internal static class GoldfishCastingRestrictions
{
    /// <summary>Identifies which casts a permanent restricts and which players it affects.</summary>
    internal enum Rule
    {
        None,
        OneSpell,
        OneNoncreature,
        OneNonartifact,
        OpponentsFromHand,
        OpponentsDuringYourTurn,
        OpponentsSpellsAndAbilitiesDuringYourTurn,
    }

    /// <summary>Finds the first supported casting restriction on the active face.</summary>
    internal static Rule Read(string oracleText)
    {
        foreach (string line in oracleText.Split('\n', StringSplitOptions.TrimEntries))
        {
            Rule rule = ReadLine(line);
            if (rule != Rule.None)
            {
                return rule;
            }
        }

        return Rule.None;
    }

    /// <summary>Matches a complete restriction after normalizing apostrophes and final punctuation.</summary>
    internal static Rule ReadLine(string line) => line.Trim().TrimEnd('.').Replace('’', '\'') switch
    {
        "Each player can't cast more than one spell each turn" => Rule.OneSpell,
        "Each player can't cast more than one noncreature spell each turn" => Rule.OneNoncreature,
        "Each player who has cast a nonartifact spell this turn can't cast additional nonartifact spells" => Rule.OneNonartifact,
        "Your opponents can't cast spells from anywhere other than their hands" => Rule.OpponentsFromHand,
        "Your opponents can't cast spells during your turn" => Rule.OpponentsDuringYourTurn,
        "During your turn, your opponents can't cast spells or activate abilities of artifacts, creatures, or enchantments"
            => Rule.OpponentsSpellsAndAbilitiesDuringYourTurn,
        _ => Rule.None,
    };
}
