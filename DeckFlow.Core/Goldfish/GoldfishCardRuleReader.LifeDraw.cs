using System.Text.Json;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishCardRuleReader
{
    private GoldfishPrintedAbility LifeDrawAbility(JsonElement item, string at, string line, CardType required, string when, string kind)
    {
        string[] common = ["line", "requires", "when", "kind"];
        if ((required & CardType.Creature) == 0)
        {
            Error(at + ".requires", "expected a creature source for this ability");
        }
        if (when == "lifeGained" && kind == "payGainedLifeToDraw")
        {
            Fields(item, at, common);
            Match("Whenever you gain life, you may pay that much life. If you do, draw that many cards.");
            return new(line, required, new Effect(EffectKind.DrawWithGainedLife, Trigger.LifeGained, 0) { AmountFromLifeEvent = true });
        }
        if (when == "enters" && kind == "surveilThenDraw")
        {
            Fields(item, at, [.. common, "count", "lifeLoss"]);
            int surveil = Count(item, "count", at, 10);
            int loss = Count(item, "lifeLoss", at, 100);
            Match($"When this creature enters, surveil {surveil}. Then for each card you put on top of your library, you draw a card and you lose {loss} life.");
            return new(line, required, new Effect(EffectKind.SurveilThenDraw, Trigger.Resolution, surveil) { DrawLifeLoss = loss });
        }

        int amount = Count(item, "count", at, 100);
        int gain = Count(item, "gain", at, 100);
        if (when == "activation" && kind == "drainOpponents")
        {
            Fields(item, at, [.. common, "count", "gain", "tap"]);
            if (Flag(item, "tap", at) != true)
            {
                Error(at + ".tap", "expected a tap cost");
            }
            Match($"{{T}}: Each opponent loses {amount} life and you gain {gain} life.");
            return new(line, required, new Effect(EffectKind.OpponentLifeLoss, Trigger.Activation, amount)
            {
                ActivationTaps = true,
                ActivationCost = new Cost(),
                DrainLifeGain = gain,
            });
        }
        if (when != "cardDrawn" || kind != "drainTargetOpponent")
        {
            Error(at + ".when", "unsupported life and draw event");
        }

        Fields(item, at, [.. common, "minimumGraveyardPermanents", "count", "gain"]);
        string[] numbers = ["", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten"];
        int minimum = Count(item, "minimumGraveyardPermanents", at, numbers.Length - 1);
        string noun = minimum == 1 ? "is one or more permanent cards" : $"are {numbers[minimum]} or more permanent cards";
        Match($"Descend {minimum} — Whenever you draw a card, if there {noun} in your graveyard, target opponent loses {amount} life and you gain {gain} life.");
        return new(line, required, new Effect(EffectKind.TargetOpponentLifeLoss, Trigger.CardDrawn, amount)
        {
            MinimumGraveyardPermanents = minimum,
            DrainLifeGain = gain,
        });

        void Match(string expected)
        {
            if (line != expected)
            {
                Error(at + ".line", "expected the complete printed line matching the event, amounts and costs");
            }
        }
    }
}
