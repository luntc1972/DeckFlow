using System.Text.Json;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishCardRuleReader
{
    private GoldfishCoinTransform ReadCoinTransform(JsonElement item, string name)
    {
        const string At = "coinTransform";
        bool legacy = Has(item, "lossDamage");
        if (legacy)
        {
            Fields(item, At, "line", "entry", "lossDamage", "startingLoyalty", "colors", "loyalty");
        }
        else
        {
            Fields(item, At, "line", "when", "turn", "lose", "win", "entry", "entryBonus", "startingLoyalty", "colors", "loyalty");
        }
        string[] names = name.Split(" // ");
        if (names.Length != 2 || names.Any(string.IsNullOrWhiteSpace) || names[0] == names[^1])
        {
            Error(At, "expected two distinct face names");
        }
        string front = names[0].Split(',')[0];
        string back = names[^1].Split(',')[0];
        int loyalty = Count(item, "startingLoyalty", At, 100);
        string line = Text(item, "line", At);
        string entry = Text(item, "entry", At);
        var flip = legacy
            ? new GoldfishCoinFlip(Trigger.InstantOrSorceryCast, true,
                new(GoldfishFlipAction.DamageSelf, Count(item, "lossDamage", At, 100)),
                new(GoldfishFlipAction.ReturnTransformed), Trigger.InstantOrSorceryCast, 1)
            : ReadCoinFlip(item, At);
        ValidateCoinText(flip, front, back, line, entry, At);
        var colors = Items(item, "colors", At, (color, at) => Choice(color, at, ["white", "blue", "black", "red", "green"]));
        if (colors.Distinct().Count() != colors.Length)
        {
            Error(At + ".colors", "expected distinct colors");
        }
        ManaColor mask = ManaColor.None;
        foreach (var color in colors)
        {
            if (Enum.TryParse<ManaColor>(color, ignoreCase: true, out var component))
            {
                mask |= component;
            }
        }
        var modes = Items(item, "loyalty", At, (mode, at) => LoyaltyMode(mode, at, back));
        if (modes.Select(m => m.Line).Distinct().Count() != modes.Length
            || modes.Any(m => m.Kind is not (GoldfishLoyaltyMode.Action.ReduceInstantSorceryCost
                or GoldfishLoyaltyMode.Action.DamageThenDrawIfColor)))
        {
            Error(At + ".loyalty", "expected distinct supported damage and cost reduction modes");
        }
        return new(line, entry, flip, loyalty, mask, modes);
    }

    private GoldfishCoinFlip ReadCoinFlip(JsonElement item, string at)
    {
        Trigger trigger = Text(item, "when", at, "castSpell", "castInstantOrSorcery", "castNoncreature") switch
        {
            "castNoncreature" => Trigger.NoncreatureCast,
            "castSpell" => Trigger.SpellCast,
            _ => Trigger.InstantOrSorceryCast,
        };
        bool own = Text(item, "turn", at, "own", "any") == "own";
        var lose = ReadFlipOutcome(Get(item, "lose"), at + ".lose");
        var win = ReadFlipOutcome(Get(item, "win"), at + ".win");
        if ((lose.Kind == GoldfishFlipAction.ReturnTransformed) == (win.Kind == GoldfishFlipAction.ReturnTransformed))
        {
            Error(at, "exactly one flip outcome must return the source transformed");
        }
        var bonus = Get(item, "entryBonus");
        string path = at + ".entryBonus";
        Fields(bonus, path, "per", "count");
        Trigger per = Text(bonus, "per", path, "spell", "instantOrSorcery", "noncreature") switch
        {
            "noncreature" => Trigger.NoncreatureCast,
            "spell" => Trigger.SpellCast,
            _ => Trigger.InstantOrSorceryCast,
        };
        return new(trigger, own, lose, win, per, Count(bonus, "count", path, 10));
    }

    private GoldfishFlipOutcome ReadFlipOutcome(JsonElement item, string at)
    {
        var kind = TypedChoice<GoldfishFlipAction>(item, "kind", at,
            [GoldfishFlipAction.DamageSelf, GoldfishFlipAction.GainLife, GoldfishFlipAction.ReturnTransformed]);
        if (kind == GoldfishFlipAction.ReturnTransformed)
        {
            Fields(item, at, "kind", "optional");
            if (Flag(item, "optional", at) != true)
            {
                Error(at + ".optional", "expected an optional transformed return");
            }
            return new(kind);
        }
        Fields(item, at, "kind", "count");
        return new(kind, Count(item, "count", at, 100));
    }

    private void ValidateCoinText(GoldfishCoinFlip flip, string front, string back, string line, string entry, string at)
    {
        string spells = flip.When switch
        {
            Trigger.SpellCast => "a spell",
            Trigger.NoncreatureCast => "a noncreature spell",
            _ => "an instant or sorcery spell",
        };
        string during = flip.OwnTurnOnly ? " during your turn" : "";
        string lead = $"Whenever you cast {spells}{during}, flip a coin. ";
        string Outcome(GoldfishFlipOutcome outcome, string pronoun) => outcome.Kind switch
        {
            GoldfishFlipAction.DamageSelf => $"{front} deals {outcome.Count} damage to you.",
            GoldfishFlipAction.GainLife => $"you gain {outcome.Count} life.",
            _ => $"you may exile {front}. If you do, return {pronoun} to the battlefield transformed under "
                + (pronoun == "him" ? "his" : pronoun == "her" ? "her" : "its") + " owner's control.",
        };
        string[] pronouns = ["him", "her", "it"];
        if (!pronouns.Any(p => line == lead + $"If you lose the flip, {Outcome(flip.Lose, p)} If you win the flip, {Outcome(flip.Win, p)}"))
        {
            Error(at + ".line", "expected the exact cast trigger and both coin flip outcomes");
        }

        string[] words = ["", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten"];
        string counters = flip.BonusCount == 1 ? "an additional loyalty counter" : $"{words[flip.BonusCount]} additional loyalty counters";
        string counted = flip.BonusFor switch
        {
            Trigger.SpellCast => "spell",
            Trigger.NoncreatureCast => "noncreature spell",
            _ => "instant and sorcery spell",
        };
        if (!pronouns.Any(p => entry == $"{back} enters with {counters} on {p} for each {counted} you've cast this turn."))
        {
            Error(at + ".entry", "expected the exact entry instruction for this planeswalker");
        }
    }
}
