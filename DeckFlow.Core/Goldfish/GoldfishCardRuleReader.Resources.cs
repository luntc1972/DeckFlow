using System.Text.Json;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using Token = DeckFlow.Core.Goldfish.GoldfishTokenType;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishCardRuleReader
{
    private GoldfishPrintedAbility ResourceAbility(JsonElement item, string at, string card, string line,
        CardType required, string when, string kind, bool local)
    {
        if ((required & CardType.Creature) == 0 && required is not (CardType.Artifact or CardType.Enchantment))
        {
            Error(at + ".requires", "expected a creature, artifact or enchantment");
        }

        if (kind == "noncreatureTokenPump")
        {
            Fields(item, at, "line", "requires", "when", "kind", "count");
            int amount = Count(item, "count", at, 10);
            if (when != "continuous" || (required & CardType.Creature) == 0
                || line != $"{card} gets +{amount}/+{amount} for each noncreature token you control.")
            {
                Error(at + ".line", "expected the matching noncreature token bonus");
            }
            return new(line, required, new Effect(EffectKind.NoncreatureTokenPump, Trigger.Continuous, amount));
        }
        if (kind is "chooseResource" or "chooseClueFoodTreasure")
        {
            GoldfishResourceChoice[] choices;
            if (kind == "chooseClueFoodTreasure")
            {
                // Existing author files compile to the same ordered preference as the explicit form.
                Fields(item, at, "line", "requires", "when", "kind", "count");
                choices = [new(Token.Food, 2, 3), new(Token.Clue, 2, EmptyHand: true), new(Token.Treasure)];
            }
            else
            {
                Fields(item, at, "line", "requires", "when", "kind", "count", "choices");
                choices = Items(item, "choices", at, ResourceChoice);
            }
            if (when != "enters" || line != $"When {card} enters, create your choice of a Clue token, a Food token, or a Treasure token."
                || choices.Length != 3 || choices.Select(c => c.Token).Distinct().Count() != 3
                || !choices[^1].Unconditional || choices.Take(2).Any(c => c.Unconditional))
            {
                Error(at, "expected all three printed choices in priority order, with a final unconditional choice");
            }
            return new(line, required, new Effect(EffectKind.ChooseResource, Trigger.Resolution, Count(item, "count", at, 1))
            {
                Choices = Array.AsReadOnly(choices),
            });
        }

        if (when != "continuous")
        {
            Error(at + ".when", "expected a continuous replacement");
        }
        Token[] from = [];
        Token[] to;
        bool share = false;
        int order;
        if (kind == "addFoodToTokenCreation")
        {
            Fields(item, at, "line", "requires", "when", "kind");
            to = [Token.Food];
            order = 10;
        }
        else
        {
            bool batch = Text(item, "scope", at, "each", "batch") == "batch";
            Fields(item, at, "line", "requires", "when", "kind", "scope", "from", "to", "order", "share");
            if ((batch && Has(item, "from")) || (local && Has(item, "share")))
            {
                Error(at, "batch additions have no from field and local rules cannot share");
            }
            share = Flag(item, "share", at) == true;
            order = Count(item, "order", at, 100);
            if (!batch)
            {
                from = Tokens("from");
            }
            to = Tokens("to");
        }

        string expected = from.Length switch
        {
            0 when to.Length == 1 => $"If one or more tokens would be created under your control, those tokens plus an additional {to[0]} token are created instead.",
            1 when to.Length == 2 => $"If you would create a {from[0]} token, instead create a {to[0]} token and a {to[1]} token.",
            3 when from.SequenceEqual(to) => $"If you would create a {from[0]}, {from[1]}, or {from[2]} token, instead create one of each.",
            _ => "",
        };
        if (line != expected)
        {
            Error(at + ".line", "expected the printed token replacement to match its scope, input and output");
        }
        return new(line, required, new Effect(EffectKind.ReplaceTokens, Trigger.Continuous, 1)
        {
            Replacement = new(Mask(from), Mask(to), order),
        })
        {
            ShareResource = share,
        };

        static int Mask(Token[] types) => types.Aggregate(0, (set, token) => set | GoldfishTokenReplacement.Bit(token));

        Token[] Tokens(string key)
        {
            var values = Enum.GetValues<Token>();
            var names = Array.ConvertAll(values, RuleName);
            var tokens = Items(item, key, at, (value, path) => values[Array.IndexOf(names, Choice(value, path, names))]);
            if (tokens.Distinct().Count() != tokens.Length)
            {
                Error(at + "." + key, "expected distinct token types");
            }
            return tokens;
        }
    }

    private GoldfishResourceChoice ResourceChoice(JsonElement item, string at)
    {
        Fields(item, at, "token", "minMana", "maxLife", "emptyHand");
        return new(TypedChoice<Token>(item, "token", at, [Token.Clue, Token.Food, Token.Treasure]),
            Has(item, "minMana") ? Count(item, "minMana", at, 100) : 0,
            Has(item, "maxLife") ? Count(item, "maxLife", at, 100) : null,
            Flag(item, "emptyHand", at) == true);
    }
}
