using static DeckFlow.Core.Goldfish.GoldfishStatistics;
using RivalAnswer = DeckFlow.Core.Goldfish.GoldfishRival.Answer;
using PlayerAnswer = DeckFlow.Core.Goldfish.GoldfishCard.Answer;

namespace DeckFlow.Core.Goldfish;

internal sealed class GoldfishGame
{
    private readonly int _playerSeat;
    private readonly GoldfishPlayer? _player;

    internal GoldfishGame(
        GoldfishDeck? deck, PodProfile? profile, int seed, int game, GoldfishStatistics? statistics,
        GoldfishScript? script = null, int rivalDelay = 0)
    {
        Profile = profile;
        RivalDelay = rivalDelay;
        Statistics = statistics;
        Random policy = PodRules.Stream(seed, game, 1);
        _playerSeat = script?.PlayerSeat ?? policy.Next(PodRules.Rivals + 1);
        Rivals = new GoldfishRival[PodRules.Rivals];
        for (int i = 0; i < Rivals.Length; i++)
        {
            Rivals[i] = new GoldfishRival(profile, PodRules.Stream(seed, game, i + 2), i, script, rivalDelay);
        }

        _player = deck is null ? null : new GoldfishPlayer(this, deck, PodRules.Stream(seed, game, 0), policy, script);
    }

    internal PodProfile? Profile { get; }
    internal int RivalDelay { get; }
    internal GoldfishStatistics? Statistics { get; }
    internal GoldfishRival[] Rivals { get; }
    internal GoldfishPlayer? Player => _player;
    internal int Turn { get; private set; }
    internal double Life { get; set; } = PodRules.StartingLife;
    internal Outcome Result { get; set; }
    internal bool Finished => Result != Outcome.None;

    internal void Play()
    {
        _player?.Open();
        for (Turn = 1; Turn <= PodRules.TurnLimit && !Finished; Turn++)
        {
            int rivalSeat = 0;
            for (int seat = 0; seat <= Rivals.Length && !Finished; seat++)
            {
                if (seat == _playerSeat)
                {
                    _player?.TakeTurn();
                }
                else
                {
                    _player?.BeginTriggerTurn();
                    RivalTurn(rivalSeat++);
                }

                _player?.Mana.ClearFloating();
            }
        }

        Turn--;
        Statistics?.Add(Result, Turn);
    }

    internal bool Counter(GoldfishCard spell, bool commander)
    {
        if (Profile is null)
        {
            return false;
        }

        int step = spell.ManaValue >= 7 ? 3 : spell.ManaValue >= 5 ? 2 : spell.ManaValue >= 3 ? 1 : 0;
        double chance = Math.Min(3, step + (commander ? 1 : 0)) switch
        {
            1 => PodRules.LowSpellCounterChance,
            2 => PodRules.MediumSpellCounterChance,
            3 => PodRules.HighSpellCounterChance,
            _ => 0,
        };
        if (!UseAnswer(RivalAnswer.Counterspell, chance) || _player?.Protect(PlayerAnswer.Counterspell) == true)
        {
            return false;
        }

        if (Statistics is { } stats)
        {
            stats.Counters++;
        }

        return true;
    }

    internal RivalAnswer StopCombo(bool permanentPiece)
    {
        RivalAnswer stopped = RivalAnswer.Blank;
        if (UseAnswer(RivalAnswer.Counterspell, 1)
            && _player?.Protect(PlayerAnswer.Counterspell) != true)
        {
            stopped = RivalAnswer.Counterspell;
        }
        else if (permanentPiece && UseAnswer(RivalAnswer.Removal, PodRules.ComboRemovalChance)
            && _player?.Protect(PlayerAnswer.Counterspell | PlayerAnswer.TargetedRemoval) != true)
        {
            stopped = RivalAnswer.Removal;
        }

        if (stopped != RivalAnswer.Blank && Statistics is { } stats)
        {
            stats.Stopped++;
            if (stopped == RivalAnswer.Counterspell)
            {
                stats.Counters++;
            }
        }

        return stopped;
    }

    internal bool CanSweep => Profile is not null && Array.Exists(Rivals, rival =>
        rival.Alive && rival.Pressure >= PodRules.PressureGraceTurns);

    internal void Sweep()
    {
        foreach (GoldfishRival rival in Rivals)
        {
            rival.Pressure = 0;
            if (Profile?.Bracket is 3 or 4)
            {
                rival.WinTurn++;
            }
        }

        _player?.SweepCreatures();
    }

    internal void CheckLife()
    {
        if (Life <= 0)
        {
            Result = Outcome.LifeTotal;
        }
    }

    internal void CheckOpponents(Outcome method)
    {
        foreach (GoldfishRival rival in Rivals)
        {
            if (rival.Alive)
            {
                return;
            }
        }

        Result = method;
    }

    private bool UseAnswer(RivalAnswer answer, double chance)
    {
        foreach (GoldfishRival rival in Rivals)
        {
            if (rival.Alive && rival.Use(answer, chance))
            {
                return true;
            }
        }

        return false;
    }

    private void RivalTurn(int seat)
    {
        GoldfishRival rival = Rivals[seat];
        if (Profile is not { } profile || !rival.Alive)
        {
            return;
        }

        rival.TakeTurn();
        if (Turn >= rival.WinTurn)
        {
            if (!StopRivalWin(seat))
            {
                Result = Outcome.RivalWin;
                return;
            }

            rival.WinTurn += profile.RetryDelay;
        }

        rival.Use(RivalAnswer.Counterspell, PodRules.AnswerUsedElsewhereChance);
        if (_player is { } player)
        {
            FightPlayer(rival, player);
        }
        else
        {
            rival.Use(RivalAnswer.Removal, PodRules.AnswerUsedElsewhereChance);
        }

        ApplyPressure(rival, profile);
    }

    private bool StopRivalWin(int seat)
    {
        for (int offset = 1; offset < Rivals.Length; offset++)
        {
            GoldfishRival other = Rivals[(seat + offset) % Rivals.Length];
            if (other.Alive && (other.Use(RivalAnswer.Counterspell, 1)
                || other.Use(RivalAnswer.Removal, PodRules.ComboRemovalChance)))
            {
                return true;
            }
        }

        if (_player is null || !_player.Protect(PlayerAnswer.Counterspell, stopWin: true))
        {
            return false;
        }

        if (Statistics is { } stats)
        {
            stats.RivalWinsStopped++;
        }

        return true;
    }

    private void FightPlayer(GoldfishRival rival, GoldfishPlayer player)
    {
        int creatures = player.CreatureCount;
        double sweepChance = PodRules.SweeperChance * (creatures >= 3 ? PodRules.ThreeCreatureSweeperMultiplier
            : creatures == 2 ? PodRules.TwoCreatureSweeperMultiplier : 1);
        if (Turn >= PodRules.EarliestSweeperTurn && rival.Use(RivalAnswer.Sweeper, sweepChance)
            && !player.Protect(PlayerAnswer.Counterspell | PlayerAnswer.Destroy))
        {
            player.SweepCreatures();
            if (Statistics is { } stats)
            {
                stats.Sweepers++;
            }
        }

        var target = player.RemovalTarget();
        if (target is null)
        {
            rival.Use(RivalAnswer.Removal, PodRules.AnswerUsedElsewhereChance);
        }
        else if (!rival.Use(RivalAnswer.Removal, PodRules.AnswerUsedElsewhereChance))
        {
            double chance = player.Ahead ? PodRules.AheadRemovalChance
                : creatures <= 1 ? PodRules.LittleRemovalChance : PodRules.NormalRemovalChance;
            if (target.Card.HasBoardProtection)
            {
                chance *= PodRules.BoardProtectionMultiplier;
            }

            if (rival.Use(RivalAnswer.Removal, chance))
            {
                if (!player.Protect(PlayerAnswer.Counterspell | PlayerAnswer.TargetedRemoval))
                {
                    player.Remove(target);
                }
            }
        }
    }

    private void ApplyPressure(GoldfishRival rival, PodProfile profile)
    {
        if (rival.Pressure <= PodRules.PressureGraceTurns)
        {
            return;
        }

        Span<int> targets = stackalloc int[PodRules.Rivals];
        int count = 0;
        // A passive player has a seat but does not end the clock when eliminated.
        if (Life > 0)
        {
            targets[count++] = -1;
        }

        for (int i = 0; i < Rivals.Length; i++)
        {
            if (Rivals[i].Alive && Rivals[i] != rival)
            {
                targets[count++] = i;
            }
        }

        if (count == 0)
        {
            return;
        }

        int target = targets[(int)(rival.Roll() * count)];
        double damage = rival.Roll() * profile.PressureGrowth * (rival.Pressure - PodRules.PressureGraceTurns);
        if (target >= 0)
        {
            Rivals[target].Life -= damage;
            return;
        }

        Life -= damage * (_player?.Ahead == true ? PodRules.AheadPressureMultiplier : 1)
            * (_player?.CreatureCount >= 3 ? PodRules.WideBoardPressureMultiplier : 1);
        if (_player is not null)
        {
            CheckLife();
        }
    }
}
