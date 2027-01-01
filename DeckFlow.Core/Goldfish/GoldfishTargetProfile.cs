using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>Printed targeting contract shared by spells with the same complete front face.</summary>
internal sealed record GoldfishTargetProfile(string Text, CardType Type, GoldfishTargetProfile.Operation Action, GoldfishTargetProfile.Subject Target,
    int Count, bool UpTo, int Draw, ManaColor ResponseColor, GoldfishTargetProfile.RemovalRiders? Removal = null)
{
    internal enum Operation { Bounce, Blink, ReturnNonlands, Exile, Destroy, Shuffle, PhaseOut }
    internal enum Subject { Creature, YourCreature, Player, Permanent, NonlandPermanent }

    internal sealed record RemovalRiders(bool GainPower, int? ProliferateAtMost, TableControllerToken? ControllerToken, bool RevealTopPermanent);

    private const string ProliferateReminder =
        " (Choose any number of permanents and/or players, then give each another counter of each kind already there.)";
    internal int PowerCounters { get; init; }

    internal static string Normalize(string text)
    {
        const string Reminder = " (Treat it and anything attached to it as though they don't exist until its controller's next turn.)";
        string normalized = text.Trim().ReplaceLineEndings("\n").Replace('’', '\'');
        return normalized.EndsWith("It phases out." + Reminder, StringComparison.Ordinal)
            ? normalized[..^Reminder.Length] : normalized;
    }

    internal bool Matches(GoldfishCard card) => card.Types == Type && MatchesText(Normalize(card.OracleText));

    internal bool MatchesText(string normalized) => normalized == Text
        || Removal?.ProliferateAtMost is not null && normalized == Text + ProliferateReminder;

    internal static string WithoutReminder(string normalized) => normalized.EndsWith(ProliferateReminder, StringComparison.Ordinal)
        ? normalized[..^ProliferateReminder.Length] : normalized;

    internal bool AllowsResponse => ResponseColor != ManaColor.None || Type == CardType.Instant && Removal is not null;
}
