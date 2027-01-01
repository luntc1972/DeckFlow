using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>A creature created for the controller of the targeted spell or permanent.</summary>
internal sealed record TableControllerToken(int Power, int Toughness, ManaColor Color, string Subtypes, bool Flying)
{
    internal string Description => $"{Power}/{Toughness} {GoldfishCardRuleReader.RuleName(Color)} {Subtypes} creature token"
        + (Flying ? " with flying" : "");

    internal void Create(GoldfishPlayer controller) =>
        GoldfishEffects.CreateToken(controller, Power, evasive: Flying, subtypes: Subtypes.Split(' '), toughness: Toughness, colors: Color);
}
