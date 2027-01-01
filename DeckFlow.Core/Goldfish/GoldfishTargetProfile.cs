using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>Printed targeting contract shared by spells with the same complete front face.</summary>
internal sealed record GoldfishTargetProfile(string Text, CardType Type, GoldfishTargetProfile.Operation Action, GoldfishTargetProfile.Subject Target,
    int Count, bool UpTo, int Draw, ManaColor ResponseColor)
{
    internal enum Operation { Bounce, Blink, ReturnNonlands }
    internal enum Subject { Creature, YourCreature, Player }

    internal static string Normalize(string text) => text.Trim().ReplaceLineEndings("\n").Replace('’', '\'');

    internal bool Matches(GoldfishCard card) => card.Types == Type && Normalize(card.OracleText) == Text;

    internal bool AllowsResponse => ResponseColor != ManaColor.None;
}
