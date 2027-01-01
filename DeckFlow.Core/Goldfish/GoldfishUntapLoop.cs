using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>Bounded capabilities used only by the optional board finish proof.</summary>
internal sealed record GoldfishUntapLoop(CardType Requires, GoldfishUntapLoop.Ability[] Abilities, string[] OtherLines, string? SkipsUntap)
{
    internal enum Operation { UntapLands, UntapCreature, UntapSelf, Damage, ManaPerCreature }
    internal sealed record Ability(string Line, Operation Action, int Generic, int Count = 1);

    internal Ability? Find(Operation action) => Array.Find(Abilities, ability => ability.Action == action);

    // The proof accepts every required line exactly once, with no unknown clauses.
    // Other printed lines are explicit bundled context, never additional granted behavior.
    internal bool Matches(GoldfishCard card)
    {
        // Charged tiers require a separate proof that every activation remains enabled.
        if (card.Lines.Any(line => line.MinimumCharge != 0) || card.Effects.Any(effect => effect.MinimumCharge != 0))
        {
            return false;
        }
        if (Requires switch
        {
            CardType.Land => !card.IsLand,
            CardType.Creature => !card.IsCreature || card.IsLand,
            CardType.Artifact => (card.Types & CardType.Artifact) == 0 || card.IsCreature || card.IsLand,
            _ => true,
        })
        {
            return false;
        }

        int matched = 0;
        foreach (var raw in card.OracleText.AsSpan().EnumerateLines())
        {
            var line = raw.Trim();
            if (line.IsEmpty || (SkipsUntap is not null && line.SequenceEqual(SkipsUntap)))
            {
                continue;
            }
            int i = 0;
            while (i < Abilities.Length && !line.SequenceEqual(Abilities[i].Line))
            {
                i++;
            }
            if (i < Abilities.Length)
            {
                if ((matched & (1 << i)) != 0)
                {
                    return false;
                }
                matched |= 1 << i;
                continue;
            }
            int j = 0;
            while (j < OtherLines.Length && !line.SequenceEqual(OtherLines[j]))
            {
                j++;
            }
            if (j == OtherLines.Length)
            {
                return false;
            }
        }
        return matched == (1 << Abilities.Length) - 1;
    }
}
