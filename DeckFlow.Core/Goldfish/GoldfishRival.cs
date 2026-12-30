namespace DeckFlow.Core.Goldfish;

/// <summary>Models an opposing seat using a sampled opponent profile.</summary>
internal sealed class GoldfishRival
{
    internal enum Answer { Blank, Removal, Sweeper, Counterspell }

    private readonly Random _random;
    private readonly Func<int, double>? _roll;
    private readonly Answer[] _library;
    private readonly int[] _held = new int[4];
    private readonly int _seat;
    private int _drawn;

    /// <summary>Initializes the rival’s state for this game.</summary>
    internal GoldfishRival(PodProfile? profile, Random random, int seat, GoldfishScript? script, int rivalDelay = 0)
    {
        Profile = profile;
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
    internal int Poison { get; set; }
    internal bool Alive => Life > 0 && Poison < PodRules.LethalPoison;
    internal int[] CommanderDamage { get; } = new int[2];
    internal PodProfile? Profile { get; }
    internal int WinTurn { get; set; }
    internal int Pressure { get; set; }

    /// <summary>Samples a chance event using the rival’s random stream.</summary>
    internal double Roll() => _roll?.Invoke(_seat) ?? _random.NextDouble();

    /// <summary>Advances the rival’s plan for its turn.</summary>
    internal void TakeTurn()
    {
        Pressure++;
        Draw();
        if (Profile is { } profile && Roll() < profile.ExtraDrawChance)
        {
            Draw();
        }
    }

    /// <summary>Consumes a modeled resource when the rival uses it.</summary>
    internal bool Use(Answer answer, double chance)
    {
        if (Profile is null || _held[(int)answer] == 0 || chance <= 0
            || Roll() >= chance || Roll() >= Profile.ManaOpenChance)
        {
            return false;
        }

        _held[(int)answer]--;
        return true;
    }

    /// <summary>Adds cards to the rival’s modeled hand.</summary>
    internal void Draw()
    {
        if (_drawn < _library.Length)
        {
            _held[(int)_library[_drawn++]]++;
        }
    }

    /// <summary>Populates the rival’s available resources.</summary>
    private void Fill(Answer answer, (int Minimum, int Maximum) range, ref int start)
    {
        int count = _random.Next(range.Minimum, range.Maximum + 1);
        Array.Fill(_library, answer, start, count);
        start += count;
    }

    /// <summary>Draws a prospective finishing turn from the opponent profile.</summary>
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
