using DeckFlow.Core.Commander;
using Xunit;

namespace DeckFlow.Core.Tests.Commander;

internal sealed record SharedBracketFixture(
    string[] Cards,
    string? Companion,
    bool DeclaredExtraTurnPlan,
    int Floor,
    CommanderConstraintCode[] FloorReasonCodes,
    CommanderBanFinding[] BanFindings)
{
    public const string RulesetId = "commander-2026-12-14";
    private const string Lutri = "Lutri, the Spellchaser";

    public static IReadOnlyDictionary<string, SharedBracketFixture> Decks { get; } =
        new Dictionary<string, SharedBracketFixture>
        {
            ["Lutri as companion"] = new(["Island"], Lutri, false, 2, [],
                [new(Lutri, CommanderBanSource.Official, CommanderCardPlacement.Companion)]),
            ["Lutri in the main deck"] = new([Lutri, "Island"], null, false, 2, [], []),
            ["Declared multi-extra-turn plan"] = new(["Time Warp", "Temporal Manipulation"], null, true, 4,
                [CommanderConstraintCode.DeclaredExtraTurns], []),
        };

    public static TheoryData<string> Cases
    {
        get
        {
            var cases = new TheoryData<string>();
            foreach (var name in Decks.Keys)
            {
                cases.Add(name);
            }

            return cases;
        }
    }
}
