using System.Text.Json;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishCardRuleReader
{
    private GoldfishCardSpellMode SpellMode(JsonElement item, string card)
    {
        const string At = "spellMode";
        string[] common = ["type", "lines", "action"];
        var type = TypedChoice<CardType>(item, "type", At, [CardType.Instant, CardType.Sorcery]);
        var action = TypedChoice(item, "action", At, Enum.GetValues<GoldfishSpellAction>());
        string[] lines = Items(item, "lines", At, (value, field) => Choice(value, field, []));
        if (lines.Any(line => line.Length == 0 || line != line.Trim() || line.Any(char.IsControl))
            || lines.Distinct(StringComparer.Ordinal).Count() != lines.Length)
        {
            Error(At + ".lines", "expected distinct complete lines from the printed front face");
        }

        if (action == GoldfishSpellAction.GrantDeathReturn)
        {
            Fields(item, At, [.. common, "target", "lifeLoss", "tapped"]);
            Text(item, "target", At, "creature");
            if (type != CardType.Instant || lines.Length != 1 || Flag(item, "tapped", At) != true)
            {
                Error(At, "expected one printed instant instruction returning a creature tapped");
            }
            return new(type, Array.AsReadOnly(lines), action, Count(item, "lifeLoss", At, 100));
        }
        if (action is GoldfishSpellAction.SearchToHand or GoldfishSpellAction.DamageAndGainLife or GoldfishSpellAction.DoubleAndHalveLife)
        {
            if (lines.Length != 2)
            {
                Error(At + ".lines", "expected two printed instructions or split faces");
            }
            if (action == GoldfishSpellAction.SearchToHand)
            {
                Fields(item, At, [.. common, "additionalCost", "policy"]);
                bool sacrifice = Text(item, "additionalCost", At, "sacrificeCreature", "declineBargain") == "sacrificeCreature";
                Text(item, "policy", At, sacrifice ? "lowestManaValue" : "comboThenThreat");
                return new(type, Array.AsReadOnly(lines), action) { SacrificeCreature = sacrifice };
            }
            if (action == GoldfishSpellAction.DamageAndGainLife)
            {
                Fields(item, At, [.. common, "target", "x", "cost", "additionalCost"]);
                Text(item, "target", At, "opposingCreatureOrPlaneswalker");
                Text(item, "additionalCost", At, "declineExile");
                string cost = Text(item, "cost", At);
                if (!GoldfishCostParser.Parse(cost).HasX)
                {
                    Error(At + ".cost", "expected an X mana cost");
                }
                return new(type, Array.AsReadOnly(lines), action, Count(item, "x", At, 100)) { VariableCost = cost };
            }
            Fields(item, At, [.. common, "target", "face", "cost", "allowComboPiece"]);
            Text(item, "target", At, "highestLifeOpponent");
            string printed = Text(item, "cost", At);
            if (Count(item, "face", At, 2) != 2 || !GoldfishCostParser.Parse(printed).IsPayable
                || Flag(item, "allowComboPiece", At) is null)
            {
                Error(At, "expected a payable second face and an explicit combo policy");
            }
            return new(type, Array.AsReadOnly(lines), action)
            {
                FaceCost = printed,
                AllowComboPiece = Flag(item, "allowComboPiece", At) == true,
            };
        }

        int amount = 0;
        int choice = 0;
        int? lifeAtMost = null;
        string[] words = ["", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten"];
        if (action == GoldfishSpellAction.Hold)
        {
            Fields(item, At, [.. common, "removal"]);
            choice = -1;
            if (lines.Length < 3 || lines[0] != "Choose one —" || lines.Skip(1).Any(line => !line.StartsWith("• ", StringComparison.Ordinal))
                || !Has(item, "removal"))
            {
                Error(At, "hold requires a printed choice of removal modes");
            }
        }
        else if (action is GoldfishSpellAction.Draw or GoldfishSpellAction.GainLife)
        {
            bool draw = action == GoldfishSpellAction.Draw;
            Fields(item, At, draw ? [.. common, "count", "choice", "target", "removal"]
                : [.. common, "count", "choice", "removal", "lifeAtMost"]);
            if (Has(item, "lifeAtMost"))
            {
                lifeAtMost = Count(item, "lifeAtMost", At, 100);
                if (!Has(item, "removal"))
                {
                    Error(At + ".lifeAtMost", "expected removal modes before a life fallback");
                }
            }
            amount = Count(item, "count", At, draw ? 10 : 100);
            choice = Count(item, "choice", At, Math.Max(0, lines.Length - 1));
            if (draw)
            {
                Text(item, "target", At, "you");
            }
            string cards = amount == 1 ? "a card" : $"{words[draw ? amount : 0]} cards";
            string selected = draw ? $"• Target player draws {cards}." : $"• You gain {amount} life.";
            if (lines.Length < 3 || lines[0] != "Choose one —" && !(lines[0].StartsWith("Choose one. If you control a ", StringComparison.Ordinal)
                    && lines[0].EndsWith(" as you cast this spell, you may choose two instead.", StringComparison.Ordinal))
                || lines.Skip(1).Any(line => !line.StartsWith("• ", StringComparison.Ordinal))
                || choice == 0 || lines[choice] != selected)
            {
                Error(At + ".choice", "expected one numbered mode matching the selected action");
            }
        }
        else
        {
            Text(item, "target", At, "strongestReadyAlly");
            if (action == GoldfishSpellAction.AddCountersAndEvade)
            {
                Fields(item, At, [.. common, "target", "count"]);
                amount = Count(item, "count", At, 10);
                string counters = amount == 1 ? "a +1/+1 counter" : $"{words[amount]} +1/+1 counters";
                if (lines.Length != 1 || lines[0] != $"Put {counters} on target creature you control. That creature can't be blocked this turn.")
                {
                    Error(At + ".lines", "expected counters and temporary evasion on the same creature");
                }
            }
            else if (action == GoldfishSpellAction.GrantDoubleStrike)
            {
                Fields(item, At, [.. common, "target", "trampleThreshold"]);
                amount = Count(item, "trampleThreshold", At, 100);
                if (lines.Length != 2 || lines[0] != "Target creature gains double strike until end of turn."
                    || lines[1] != $"Ferocious — That creature also gains trample until end of turn if you control a creature with power {amount} or greater.")
                {
                    Error(At + ".lines", "expected double strike and the printed conditional trample threshold");
                }
            }
            else
            {
                Fields(item, At, [.. common, "target"]);
                if (lines.Length != 1)
                {
                    Error(At + ".lines", "expected a creature you control to damage each other creature and each opponent");
                }
            }
        }

        GoldfishCardSpellMode.RemovalOption[] removal = Has(item, "removal")
            ? Items(item, "removal", At, (entry, path) => RemovalOption(entry, path, lines, card))
            : [];
        if (Has(item, "removal") && (type != CardType.Instant || removal.Length == 0
            || removal.Any(option => option.Choice == choice)
            || removal.DistinctBy(option => option.Choice).Count() != removal.Length))
        {
            Error(At + ".removal", "expected distinct printed instant modes separate from the fallback");
        }

        return new(type, Array.AsReadOnly(lines), action, amount, choice)
        {
            LifeAtMost = lifeAtMost,
            Removal = Array.AsReadOnly(removal),
        };
    }

    private GoldfishCardSpellMode.RemovalOption RemovalOption(JsonElement item, string at, string[] lines, string card)
    {
        int index = Count(item, "choice", at, Math.Max(0, lines.Length - 1));
        bool damage = Text(item, "action", at, "damage", "destroy") == "damage";
        Fields(item, at, damage ? ["action", "target", "count", "choice"] : ["action", "target", "choice"]);
        int amount = damage ? Count(item, "count", at, 100) : 0;
        string subject = damage ? Text(item, "target", at, "creature") : Text(item, "target", at, "artifact", "enchantment");
        string expected = damage ? $"• {card} deals {amount} damage to target creature." : $"• Destroy target {subject}.";
        if (index <= 0 || index >= lines.Length || lines[index] != expected)
        {
            Error(at + ".choice", "expected the printed removal instruction at this mode");
        }
        var target = subject switch
        {
            "artifact" => TableRemoval.Victims.Artifact,
            "enchantment" => TableRemoval.Victims.Enchantment,
            _ => TableRemoval.Victims.Creature,
        };
        return new(index, target, amount);
    }
}
