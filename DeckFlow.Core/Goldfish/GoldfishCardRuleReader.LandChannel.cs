using System.Text.Json;
using System.Text.RegularExpressions;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishCardRuleReader
{
    private GoldfishLandChannel LandChannel(JsonElement entry)
    {
        const string At = "landChannel";
        Fields(entry, At, "line", "cost", "discount", "action", "targets", "replacement");
        string line = Text(entry, "line", At);
        string cost = Text(entry, "cost", At);
        if (!Regex.IsMatch(cost, @"\A(?:\{[1-9][0-9]?\})?\{[WUBRG]\}\z"))
        {
            Error(At + ".cost", "expected generic mana followed by one colored pip");
        }
        Text(entry, "discount", At, "legendaryCreatures");
        bool destroy = Text(entry, "action", At, "destroy", "returnToHand") == "destroy";
        bool search = Has(entry, "replacement");
        if (search)
        {
            Text(entry, "replacement", At, "basicLandType");
            if (!destroy)
            {
                Error(At + ".replacement", "expected a destroy action");
            }
        }

        var allowed = Enum.GetValues<GoldfishChannelTarget>();
        var names = Array.ConvertAll(allowed, RuleName);
        var targets = Items(entry, "targets", At, (item, path) => Choice(item, path, names));
        GoldfishChannelTarget mask = 0;
        foreach (string name in targets)
        {
            int index = Array.IndexOf(names, name);
            if (index >= 0)
            {
                mask |= allowed[index];
            }
        }
        if (targets.Length == 0 || targets.Distinct(StringComparer.Ordinal).Count() != targets.Length)
        {
            Error(At + ".targets", "expected one or more distinct target types");
        }

        var words = targets.Select(type => type == "nonbasicLand" ? "nonbasic land" : type).ToArray();
        string types = words.Length < 3 ? string.Join(" or ", words) : string.Join(", ", words[..^1]) + ", or " + words[^1];
        string action = destroy ? $"Destroy target {types} an opponent controls." : $"Return target {types} to its owner's hand.";
        string extra = search ? " That player may search their library for a land card with a basic land type, put it onto the battlefield, then shuffle." : "";
        if (line != $"Channel — {cost}, Discard this card: {action}{extra} This ability costs {{1}} less to activate for each legendary creature you control.")
        {
            Error(At + ".line", "expected the complete channel text matching the cost, targets and action");
        }
        return new(line, GoldfishCostParser.Parse(cost), mask, destroy, search);
    }
}
