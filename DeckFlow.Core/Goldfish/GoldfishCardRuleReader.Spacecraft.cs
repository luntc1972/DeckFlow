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

        void Expect(string printed)
        {
            if (body != printed)
            {
                Error(at + ".line", "expected the corresponding printed ability");
            }
        }

        void Optional(string victim)
        {
            Text(item, "target", at, victim);
            _ = Count(item, "upTo", at, 1);
            Text(item, "policy", at, "largestVulnerableOpponent");
        }

        EffectKind effect;
        switch (when, kind)
        {
            case ("continuous", "hexproof"):
                Fields(item, at, "line", "requires", "when", "kind", "minimumCharge");
                if (minimum <= 0 || !body.Split(", ").Contains("hexproof", StringComparer.OrdinalIgnoreCase))
                {
                    Error(at + ".line", "expected printed hexproof with a charge threshold");
                }
                effect = EffectKind.SelfHexproof;
                break;
            case ("selfEnters", "destroy") when item.TryGetProperty("all", out _):
                Fields(item, at, "line", "requires", "when", "kind", "all");
                Text(item, "all", at, "tappedCreatures");
                Expect($"When {GoldfishOracle.ShortName(card)} enters, destroy all tapped creatures.");
                return new(line, required, new Effect(EffectKind.DestroyPermanents, Trigger.Resolution, 1) { TappedCreaturesOnly = true });
            case ("selfEnters", "destroy"):
                Fields(item, at, "line", "requires", "when", "kind", "target", "upTo", "policy");
                Optional("artifactOrEnchantment");
                Expect($"When {GoldfishOracle.ShortName(card)} enters, destroy up to one target artifact or enchantment.");
                return new(line, required, new Effect(EffectKind.DestroyPermanents, Trigger.Resolution, 1)
                {
                    OptionalTarget = TableRemoval.Victims.Artifact | TableRemoval.Victims.Enchantment,
                });
            case ("selfEntersOrDies", "discardHand"):
                Fields(item, at, "line", "requires", "when", "kind", "optional", "draw", "policy");
                Text(item, "draw", at, "discardedCount");
                Text(item, "policy", at, "keepComboPieces");
                if (Flag(item, "optional", at) != true)
                {
                    Error(at + ".optional", "expected an optional exchange");
                }
                Expect($"When {GoldfishOracle.ShortName(card)} enters or dies, you may discard your hand. If you do, draw a card for each card discarded this way.");
                return new(line, required, new Effect(EffectKind.ExchangeHand, Trigger.Resolution, 1),
                    new Effect(EffectKind.ExchangeHand, Trigger.SelfDies, 1));
            case ("teamAttack", "damage"):
                Fields(item, at, "line", "requires", "when", "kind", "target", "upTo", "policy", "count", "minimumCharge");
                Optional("creatureOrPlaneswalker");
                int damage = Count(item, "count", at, 100);
                Expect($"Whenever you attack, {GoldfishOracle.ShortName(card)} deals {damage} damage to up to one target creature or planeswalker.");
                return new(line, required, new Effect(EffectKind.DamagePermanent, Trigger.TeamAttack, damage)
                {
                    OptionalTarget = TableRemoval.Victims.Creature | TableRemoval.Victims.Planeswalker,
                    MinimumCharge = minimum,
                });
            case ("combatDamageToOpponent", "damage"):
                Fields(item, at, "line", "requires", "when", "kind", "amount", "each", "minimumCharge", "abilityWord");
                Text(item, "amount", at, "eventDamage");
                Text(item, "each", at, "otherOpponent");
                string prefix = item.TryGetProperty("abilityWord", out _) ? Text(item, "abilityWord", at) + " — " : "";
                Expect($"{prefix}Whenever {GoldfishOracle.ShortName(card)} deals combat damage to an opponent, it deals that much damage to each other opponent.");
                return new(line, required, new Effect(EffectKind.DamageOtherOpponents, Trigger.CombatDamage, 1) { MinimumCharge = minimum });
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
