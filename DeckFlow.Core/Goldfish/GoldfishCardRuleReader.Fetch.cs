using System.Text.Json;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishCardRuleReader
{
    private GoldfishLandFetch LandFetch(JsonElement entry)
    {
        const string At = "landFetch";
        Fields(entry, At, "basicOnly", "entersTapped", "types", "payLife", "untapAtLands");
        bool? basic = Flag(entry, "basicOnly", At);
        bool? tapped = Flag(entry, "entersTapped", At);
        if (basic is null || tapped is null)
        {
            Error(At, "expected basicOnly and entersTapped booleans");
        }
        ManaColor types = ManaColor.None;
        if (Has(entry, "types"))
        {
            foreach (string type in Items(entry, "types", At, (item, path) =>
                Choice(item, path, ["Plains", "Island", "Swamp", "Mountain", "Forest"])))
            {
                ManaColor color = GoldfishOracle.LandTypes(type);
                if ((types & color) != 0)
                {
                    Error("landFetch.types", "duplicate land type");
                }
                types |= color;
            }
        }
        if (basic == false && types == ManaColor.None)
        {
            Error("landFetch.types", "expected a land type when basicOnly is false");
        }
        int life = Has(entry, "payLife") ? Count(entry, "payLife", At, 100) : 0;
        int untap = Has(entry, "untapAtLands") ? Count(entry, "untapAtLands", At, 100) : 0;
        if (untap > 0 && tapped != true)
        {
            Error("landFetch.untapAtLands", "requires entersTapped");
        }
        return new(basic == true, types, tapped == true, life, untap);
    }
}
