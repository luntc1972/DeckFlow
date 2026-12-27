namespace DeckFlow.Core.Goldfish.Swaps;

/// <summary>Measured chances of seeing all pieces of a combo and the tutors considered.</summary>
/// <param name="Rows">Fractional odds by number of cards seen.</param>
/// <param name="TutorsCounted">Candidate tutors with a known search.</param>
/// <param name="TutorsNotCounted">Candidate tutors without a known search.</param>
public sealed record ComboOddsResult(
    IReadOnlyList<(int CardsSeen, double Natural, double WithTutors)> Rows,
    IReadOnlyList<string> TutorsCounted,
    IReadOnlyList<string> TutorsNotCounted)
{
    /// <summary>Explains what the reported combo odds measure.</summary>
    public const string Meaning =
        "Chance of having seen every piece of a listed combo. This is not a chance of winning. Mana is ignored.";
}
