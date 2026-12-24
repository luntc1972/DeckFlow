namespace DeckFlow.Core.Goldfish;

internal sealed class GoldfishRival
{
    internal enum Answer { Blank, Removal, Sweeper, Counterspell }

    private readonly PodProfile? _profile;
    private readonly Random _random;
    private readonly Func<int, double>? _roll;
    private readonly Answer[] _library;
    private readonly int[] _held = new int[4];
    private readonly int _seat;
    private int _drawn;

    internal GoldfishRival(PodProfile? profile, Random random, int seat, GoldfishScript? script, int rivalDelay = 0)
    {
        _profile = profile;
        _random = random;
        _seat = seat;
        _roll = script?.RivalRoll;
        if (profile is null)
        {
            _library = [];
            WinTurn = int.MaxValue;
            return;
        }

        _library = script?.RivalAnswers?[seat] ?? new Answer[PodRules.RivalLibrarySize];
        if (script?.RivalAnswers is null)
        {
            int start = 0;
            Fill(Answer.Removal, profile.Removal, ref start);
            Fill(Answer.Sweeper, profile.Sweepers, ref start);
            Fill(Answer.Counterspell, profile.Counters, ref start);
            random.Shuffle(_library);
        }

        WinTurn = (script?.RivalWinTurn ?? SampleWinTurn(profile)) + rivalDelay;
        for (int i = 0; i < PodRules.HandSize; i++)
        {
            Draw();
        }
    }

    internal double Life { get; set; } = PodRules.StartingLife;
    internal const int LethalPoison = 10;
    internal int Poison { get; set; }
    internal bool Alive => Life > 0 && Poison < LethalPoison;
    internal int[] CommanderDamage { get; } = new int[2];
    internal int WinTurn { get; set; }
    internal int Pressure { get; set; }

    internal double Roll() => _roll?.Invoke(_seat) ?? _random.NextDouble();

    internal void TakeTurn()
    {
        Pressure++;
        Draw();
        if (_profile is { } profile && Roll() < profile.ExtraDrawChance)
        {
            Draw();
        }
    }

    internal bool Use(Answer answer, double chance)
    {
        if (_profile is null || _held[(int)answer] == 0 || chance <= 0
            || Roll() >= chance || Roll() >= _profile.ManaOpenChance)
        {
            return false;
        }

        _held[(int)answer]--;
        return true;
    }

    internal void Draw()
    {
        if (_drawn < _library.Length)
        {
            _held[(int)_library[_drawn++]]++;
        }
    }

    private void Fill(Answer answer, (int Minimum, int Maximum) range, ref int start)
    {
        int count = _random.Next(range.Minimum, range.Maximum + 1);
        Array.Fill(_library, answer, start, count);
        start += count;
    }

    private int SampleWinTurn(PodProfile profile)
    {
        var (minimum, mode, maximum) = profile.WinTurns;
        double roll = Roll();
        int width = maximum - minimum;
        double sample = roll < (double)(mode - minimum) / width
            ? minimum + Math.Sqrt(roll * width * (mode - minimum))
            : maximum - Math.Sqrt((1 - roll) * width * (maximum - mode));
        return Math.Max(minimum, (int)Math.Round(sample, MidpointRounding.AwayFromZero));
    }
}
