using System.Text.Json;
using System.Text.RegularExpressions;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishCardRuleReader
{
    private GoldfishSaga Saga(JsonElement value)
    {
        if (Has(value, "requires"))
        {
            return TokenSaga(value);
        }
        Fields(value, "saga", "chapters");
        var chapters = Items(value, "chapters", "saga", SagaChapter);
        string[] numerals = ["I", "II", "III", "IV", "V"];
        for (int i = 0; i < chapters.Length; i++)
        {
            if (i >= numerals.Length || chapters[i].Number != i + 1
                || !chapters[i].Line.StartsWith(numerals[i] + " — ", StringComparison.Ordinal))
            {
                Error($"saga.chapters[{i}]", "expected consecutive single chapter lines starting with I");
            }
        }
        foreach (var action in new[] { GoldfishChapterAction.GrantTapMana, GoldfishChapterAction.GrantLandActivation })
        {
            if (chapters.Count(chapter => chapter.Action == action) > 1)
            {
                Error("saga.chapters", "only one grant of each kind is supported");
            }
        }
        return new(Array.AsReadOnly(chapters));
    }

    private GoldfishSaga TokenSaga(JsonElement value)
    {
        Fields(value, "saga", "requires", "chapters");
        Text(value, "requires", "saga", "enchantment");
        string[] numerals = ["I", "II", "III", "IV", "V", "VI"];
        var chapters = new List<GoldfishSagaChapter>();
        _ = Items(value, "chapters", "saga", (item, at) =>
        {
            int first = Count(item, "number", at, numerals.Length);
            int last = Count(item, "through", at, numerals.Length);
            if (first != chapters.Count + 1 || last < first || first < 1)
            {
                Error(at, "expected consecutive chapters starting with I");
                return false;
            }
            string line = Text(item, "line", at);
            string labels = string.Join(", ", numerals[(first - 1)..last]);
            var action = TypedChoice<GoldfishChapterAction>(item, "action", at,
                [GoldfishChapterAction.CreateToken, GoldfishChapterAction.CopyToken]);
            GoldfishTokenType? token = null;
            string instruction;
            if (action == GoldfishChapterAction.CreateToken)
            {
                Fields(item, at, "number", "through", "line", "action", "token");
                token = TypedChoice<GoldfishTokenType>(item, "token", at,
                    [GoldfishTokenType.Treasure, GoldfishTokenType.Food, GoldfishTokenType.Clue]);
                instruction = $"Create a {token} token.";
            }
            else
            {
                Fields(item, at, "number", "through", "line", "action", "target", "policy");
                Text(item, "target", at, "yourNonSagaToken");
                Text(item, "policy", at, "scalingThenResource");
                instruction = "Create a token that's a copy of target non-Saga token you control.";
            }
            if (line != $"{labels} — {instruction}")
            {
                Error(at + ".line", "expected matching chapter numbers and token instruction");
            }
            for (int index = first; index <= last; index++)
            {
                chapters.Add(new(index, line, action, Token: token));
            }
            return true;
        });
        return new(chapters.AsReadOnly(), Land: false);
    }

    internal static void ValidateSagaGrants(string path, GoldfishSaga saga,
        GoldfishScalingTokenTemplates templates, List<string> errors)
    {
        for (int i = 0; i < saga.Chapters.Count; i++)
        {
            var chapter = saga.Chapters[i];
            if (chapter.Activation is { ScalingToken: { } kind } activation
                && chapter.Line.Split(" — ", 2).Last() != templates.Grant(kind, activation.Cost.Generic))
            {
                errors.Add($"{path} saga.chapters[{i}].line — expected the configured mana cost, tap cost, and token instruction.");
            }
        }
    }

    private GoldfishSagaChapter SagaChapter(JsonElement item, string at)
    {
        int number = Count(item, "number", at, 5);
        string line = Text(item, "line", at);
        if (line != line.Trim() || line.Contains('\r') || line.Contains('\n'))
        {
            Error(at + ".line", "expected one printed chapter");
        }
        string instruction = line.Split(" — ", 2).Last();
        var action = TypedChoice<GoldfishChapterAction>(item, "action", at,
            [GoldfishChapterAction.GrantTapMana, GoldfishChapterAction.GrantLandActivation, GoldfishChapterAction.SearchToBattlefield]);
        switch (action)
        {
            case GoldfishChapterAction.GrantTapMana:
                Fields(item, at, "number", "line", "action", "colors", "amount");
                var colors = Items(item, "colors", at, (value, field) =>
                    Choice(value, field, ["white", "blue", "black", "red", "green", "colorless"]));
                var grant = Regex.Match(instruction, @"\AThis Saga gains ""\{T\}: Add \{([WUBRGC])\}\.""\z");
                var color = grant.Success ? GoldfishCostParser.Color(grant.Groups[1].Value) : ManaColor.None;
                if (color == ManaColor.None || colors.Length != 1 || colors[0] != RuleName(color))
                {
                    Error(at + ".colors", "expected one color matching the printed tap ability");
                }
                return new(number, line, action, new Mana(color, Count(item, "amount", at, 1)));
            case GoldfishChapterAction.GrantLandActivation:
                Fields(item, at, "number", "line", "action", "cost", "tap", "kind");
                if (Flag(item, "tap", at) != true)
                {
                    Error(at + ".tap", "expected true");
                }
                Text(item, "kind", at, "construct");
                string cost = Text(item, "cost", at);
                if (!Regex.IsMatch(cost, @"\A\{[1-9][0-9]?\}\z"))
                {
                    Error(at + ".cost", "expected a positive generic mana cost");
                }
                return new(number, line, action, Activation: new GoldfishLandActivation(line, GoldfishCostParser.Parse(cost),
                    GoldfishLandAction.CreateToken, false, false, Count: 1)
                { ScalingToken = GoldfishScalingToken.Construct });
            default:
                Fields(item, at, "number", "line", "action", "type", "printedCosts", "shuffle");
                Text(item, "type", at, "artifact");
                if (Flag(item, "shuffle", at) != true)
                {
                    Error(at + ".shuffle", "expected true");
                }
                string[] costs = Items(item, "printedCosts", at, (value, field) => Choice(value, field, ["{0}", "{1}"]));
                if (costs.Distinct(StringComparer.Ordinal).Count() != costs.Length)
                {
                    Error(at + ".printedCosts", "expected unique printed costs");
                }
                string match = "Search your library for an artifact card with mana cost " + string.Join(" or ", costs)
                    + ", put it onto the battlefield, then shuffle.";
                if (instruction != match)
                {
                    Error(at + ".line", "expected the configured card type, printed costs, destination, and shuffle");
                }
                return new(number, line, action, SearchType: CardType.Artifact, PrintedCosts: Array.AsReadOnly(costs));
        }
    }
}
