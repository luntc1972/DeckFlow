using System.Text.Json;
using System.Text.RegularExpressions;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishCardRuleReader
{
    private GoldfishPrintedAbility PrintedPermission(JsonElement item, string at, string line, CardType required, string when, string kind)
    {
        void Expect(string printed)
        {
            if (line != printed)
            {
                Error(at + ".line", "expected the complete instruction matching the printed ability");
            }
        }

        string ReadCost()
        {
            string text = Text(item, "cost", at);
            if (!Regex.IsMatch(text, @"\A(?:\{[1-9][0-9]?\})?(?:\{[WUBRGC]\}){0,10}\z") || text.Length == 0)
            {
                Error(at + ".cost", "expected a nonempty printed mana cost");
                return "{1}";
            }
            return text;
        }

        const CardType ArtifactCreature = CardType.Artifact | CardType.Creature;
        switch (required, when, kind)
        {
            case (CardType.Creature, "continuous", "castFromTop"):
                Fields(item, at, "line", "requires", "when", "kind", "filter", "limit");
                Text(item, "filter", at, "artifact");
                Text(item, "limit", at, "onceEachOwnTurn");
                Expect("Once during each of your turns, you may cast an artifact spell from the top of your library.");
                return new(line, required, new Effect(EffectKind.ArtifactFromTop, Trigger.Continuous, 1));

            case (CardType.Sorcery, "graveyard", "beamMeUp"):
                Fields(item, at, "line", "requires", "when", "kind", "cost");
                string alternate = ReadCost();
                Expect($"Beam me up {alternate}");
                return new(line, required, new Effect(EffectKind.BeamMeUp, Trigger.Continuous, 1)
                {
                    PrintedMana = GoldfishCostParser.Parse(alternate),
                });

            case (CardType.Artifact, "activate", "cantBeBlocked"):
                Fields(item, at, "line", "requires", "when", "kind", "cost", "tap", "target");
                Text(item, "target", at, "creatureYouControl");
                if (Flag(item, "tap", at) != true)
                {
                    Error(at + ".tap", "expected a tap cost");
                }
                string cost = ReadCost();
                Expect($"{cost}, {{T}}: Target creature you control can't be blocked this turn.");
                return new(line, required, new Effect(EffectKind.TapForEvasion, Trigger.Activation, 1)
                {
                    TargetedTap = new GoldfishLandActivation(line, GoldfishCostParser.Parse(cost), GoldfishLandAction.CantBeBlocked,
                        false, false, Target: GoldfishLandTarget.Creature),
                });

            case (ArtifactCreature, "artifactCreatureCombatDamage", "createArtifactCreature"):
                Fields(item, at, "line", "requires", "when", "kind", "cost", "subtype", "power", "toughness");
                string price = ReadCost();
                int power = Count(item, "power", at, 20);
                int toughness = Count(item, "toughness", at, 20);
                string subtype = Text(item, "subtype", at);
                if (!Regex.IsMatch(subtype, @"\A[A-Z][a-z]{1,30}\z"))
                {
                    Error(at + ".subtype", "expected a single creature subtype");
                }
                Expect($"Artifact creatures you control have \"Whenever this creature deals combat damage to a player, you may pay {price}. If you do, create a {power}/{toughness} colorless {subtype} artifact creature token.\"");
                return new(line, required, new Effect(EffectKind.PaidArtifactCreature, Trigger.ArtifactCreatureCombatDamage, 1)
                {
                    PrintedMana = GoldfishCostParser.Parse(price),
                    GrantedToken = new GoldfishCard
                    {
                        Name = subtype,
                        IsCreature = true,
                        IsPermanent = true,
                        Types = CardType.Creature | CardType.Artifact,
                        CreatureSubtypes = [subtype],
                        Power = power,
                        Toughness = toughness,
                    },
                });

            default:
                Error(at, "unsupported printed source, trigger, or action");
                return new(line, required, new Effect(EffectKind.ArtifactFromTop, Trigger.Continuous, 0));
        }
    }
}
