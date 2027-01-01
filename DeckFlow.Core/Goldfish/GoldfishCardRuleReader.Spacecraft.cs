using System.Text.Json;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishCardRuleReader
{
    private GoldfishPrintedAbility SpacecraftAbility(JsonElement item, string at, string card, string line,
        CardType required, string when, string kind)
    {
        if ((required & CardType.Spacecraft) == 0)
        {
            Error(at + ".requires", "expected spacecraft");
        }
        string body = line;
        int minimum = item.TryGetProperty("minimumCharge", out _) ? Count(item, "minimumCharge", at, 100) : 0;
        if (GoldfishStation.TryTier(line, out int tier, out string text))
        {
            if (minimum != tier)
            {
                Error(at + ".minimumCharge", "expected the printed charge threshold");
            }
            body = text;
        }

        EffectKind effect;
        switch (when, kind)
        {
            case ("selfEnters", "phaseOut"):
                Fields(item, at, "line", "requires", "when", "kind", "includeSource", "target", "upTo", "policy");
                Text(item, "target", at, "yourCreature");
                _ = Count(item, "upTo", at, 1);
                string policy = Text(item, "policy", at, "threatened", "firstEligible");
                if (Flag(item, "includeSource", at) != true)
                {
                    Error(at + ".line", "expected source and optional controlled creature phasing on entry");
                }
                return new(line, required, new Effect(EffectKind.PhaseOutWithAlly, Trigger.Resolution, 1)
                {
                    PhaseFirstEligible = policy == "firstEligible",
                });
            case ("tap", "manaEqualToCharge"):
                Fields(item, at, "line", "requires", "when", "kind", "minimumCharge", "mana");
                Text(item, "mana", at, "oneColor");
                if (body != $"{{T}}: Add X mana of any one color, where X is the number of charge counters on {card}.")
                {
                    Error(at + ".line", "expected the printed charge-based mana ability");
                }
                effect = EffectKind.ManaEqualToCharge;
                break;
            case ("yourTurn", "castFromGraveyard"):
                Fields(item, at, "line", "requires", "when", "kind", "minimumCharge", "spell", "sacrifice", "limit");
                Text(item, "spell", at, "permanent");
                Text(item, "sacrifice", at, "land");
                _ = Count(item, "limit", at, 1);
                if (body != "Once during each of your turns, you may cast a permanent spell from your graveyard by sacrificing a land in addition to paying its other costs.")
                {
                    Error(at + ".line", "expected the printed graveyard casting permission");
                }
                effect = EffectKind.CastFromGraveyard;
                break;
            case ("yourTurn", "hexproofDuringYourTurn"):
                Fields(item, at, "line", "requires", "when", "kind", "minimumCharge", "appliesTo");
                Text(item, "appliesTo", at, "sourceAndCreatures");
                if (body != "During your turn, this Spacecraft and creatures you control have hexproof.")
                {
                    Error(at + ".line", "expected the printed hexproof grant");
                }
                effect = EffectKind.HexproofDuringYourTurn;
                break;
            default:
                Error(at + ".kind", "unsupported spacecraft timing or ability");
                throw new InvalidOperationException();
        }
        return new(line, required, new Effect(effect, Trigger.Continuous, 1)
        {
            MinimumCharge = minimum,
            GraveyardSacrificeLand = effect == EffectKind.CastFromGraveyard,
        });
    }
}
