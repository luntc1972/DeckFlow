using System.Text.Json;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishCardRuleReader
{
    private GoldfishPrintedAbility LibraryAbility(JsonElement item, string at, string line, CardType required, string when, string kind)
    {
        string[] common = ["requires", "line", "when", "kind", "policy"];
        string[] words = ["zero", "one", "two", "three", "four", "five", "six", "seven"];
        void Expect(string text)
        {
            if (line != text)
            {
                Error(at + ".line", "expected matching printed effect, amount and timing");
            }
        }

        Effect effect;
        switch (required, when, kind)
        {
            case (CardType.Artifact, "activation", "reorderLibrary"):
                Fields(item, at, [.. common, "cost", "count"]);
                Text(item, "policy", at, "highestScore");
                int look = Count(item, "count", at, words.Length - 1);
                string printed = Text(item, "cost", at);
                var cost = GoldfishCostParser.Parse(printed);
                if (!cost.IsPayable || cost.HasX || cost.Generic <= 0 || printed != $"{{{cost.Generic}}}" || look < 2)
                {
                    Error(at, "expected a positive generic cost and two or more cards");
                }
                Expect($"{printed}: Look at the top {words[look]} cards of your library, then put them back in any order.");
                effect = new Effect(EffectKind.ReorderLibrary, Trigger.Activation, look) { ActivationCost = cost };
                break;
            case (CardType.Artifact, "activation", "drawThenTop"):
                Fields(item, at, [.. common, "cost", "count"]);
                Text(item, "policy", at, "comboPiece");
                Text(item, "cost", at, "{T}");
                _ = Count(item, "count", at, 1);
                Expect("{T}: Draw a card, then put this artifact on top of its owner's library.");
                effect = new Effect(EffectKind.DrawThenTop, Trigger.Activation, 1) { ActivationCost = new Cost(), ActivationTaps = true };
                break;
            case (CardType.Enchantment, "drawStep", "drawThenPayOrTop"):
                Fields(item, at, [.. common, "count", "lifePerCard", "reserve"]);
                Text(item, "policy", at, "keepBestExtra");
                int count = Count(item, "count", at, words.Length - 1);
                int life = Count(item, "lifePerCard", at, 100);
                int reserve = Count(item, "reserve", at, 100);
                if (count < 2)
                {
                    Error(at + ".count", "expected two or more cards");
                }
                Expect($"At the beginning of your draw step, you may draw {words[count]} additional cards. If you do, choose {words[count]} cards in your hand drawn this turn. For each of those cards, pay {life} life or put the card on top of your library.");
                effect = new Effect(EffectKind.DrawThenPayOrTop, Trigger.DrawStep, count) { DrawLifeLoss = life, LifeReserve = reserve };
                break;
            case (CardType.Sorcery, "resolve", "searchToBattlefield"):
                Fields(item, at, [.. common, "cost", "find", "fromZone", "maximumManaValue", "maxX", "bonus"]);
                Text(item, "find", at, "creature");
                Text(item, "maximumManaValue", at, "x");
                Text(item, "policy", at, "spareMana");
                bool graveyard = Text(item, "fromZone", at, "libraryOrGraveyard", "library") == "libraryOrGraveyard";
                string mana = Text(item, "cost", at);
                if (!GoldfishCostParser.Parse(mana).HasX || mana.Count(c => c == 'X') != 1)
                {
                    Error(at + ".cost", "expected one X in the printed cost");
                }
                int maximum = Count(item, "maxX", at, 100);
                int? threshold = null;
                string bonus = "";
                if (Has(item, "bonus"))
                {
                    var grant = Get(item, "bonus");
                    string field = at + ".bonus";
                    Fields(grant, field, "minimumX", "power", "toughness", "haste", "until");
                    threshold = Count(grant, "minimumX", field, 100);
                    Text(grant, "power", field, "x");
                    Text(grant, "toughness", field, "x");
                    Text(grant, "until", field, "endOfTurn");
                    if (Flag(grant, "haste", field) != true)
                    {
                        Error(field + ".haste", "expected haste");
                    }
                    bonus = $" If X is {threshold} or more, creatures you control get +X/+X and gain haste until end of turn.";
                }
                string zones = graveyard ? "library and/or graveyard" : "library";
                string ending = graveyard ? " and put it onto the battlefield. If you search your library this way, shuffle."
                    : ", put it onto the battlefield, then shuffle.";
                Expect($"Search your {zones} for a creature card with mana value X or less{ending}{bonus}");
                effect = new Effect(EffectKind.SearchForCreature, Trigger.Resolution, 1)
                {
                    VariableSearch = new(mana, maximum, graveyard, threshold),
                };
                break;
            default:
                Error(at + ".kind", "expected a supported source type, timing and library instruction");
                throw new InvalidOperationException();
        }
        return new(line, required, effect) { WordingPrefix = line };
    }
}
