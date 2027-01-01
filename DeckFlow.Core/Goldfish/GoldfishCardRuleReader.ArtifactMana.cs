using System.Text.Json;
using System.Text.RegularExpressions;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishCardRuleReader
{
    internal sealed record ArtifactManaGrant(string Line, ManaColor Color, bool Shared);

    private ArtifactManaGrant ReadArtifactMana(JsonElement item, bool local)
    {
        const string At = "artifactMana";
        Fields(item, At, "line", "color", "shared");
        bool shared = Flag(item, "shared", At) == true;
        if (local && shared)
        {
            Error(At + ".shared", "a local grant can only apply to its named card");
        }
        string line = Text(item, "line", At);
        var match = Regex.Match(line, @"\ATap an untapped artifact you control: Add \{([WUBRGC])\}\.\z");
        var color = match.Success ? GoldfishCostParser.Color(match.Groups[1].Value) : ManaColor.None;
        if (color == ManaColor.None || Text(item, "color", At) != RuleName(color))
        {
            Error(At + ".line", "expected a single untapped artifact cost and the configured mana symbol");
        }
        return new(line, color, shared);
    }
}
