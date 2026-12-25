using System.Numerics;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed class GoldfishPolicy
{
    private readonly GoldfishPlayer _player;
    private readonly GoldfishCombos _combos;
    private IGoldfishDriver Driver => _player.Driver;

    internal GoldfishPolicy(GoldfishPlayer player, IReadOnlyList<GoldfishCombo> combos)
    {
        _player = player;
        _combos = new GoldfishCombos(player, combos);
        Search = new GoldfishSearch(player, this, _combos);
    }

    internal GoldfishSearch Search { get; }

    internal bool HasNearCombo => _combos.HasNearCombo();

    internal bool IsPiece(int id) => id >= 0 && _combos.IsPiece(_player.Card(id).Name);

    internal bool KeepOpeningHand()
    {
        int halfLands = 0;
        bool earlySpell = false;
        foreach (int id in _player.Hand)
        {
            GoldfishCard card = _player.Card(id);
            if (card.HasLandFace)
            {
                halfLands += 2;
            }
            else if (card.ManaValue <= 2 && IsMana(card))
            {
                halfLands++;
            }

            earlySpell |= !card.IsLand && card.CastingCost.IsPayable && card.ManaValue <= 3;
        }

        return halfLands is >= 4 and <= 10 && earlySpell;
    }

    internal int Discard()
    {
        int lands = 0;
        foreach (int id in _player.Hand)
        {
            if (_player.Card(id).HasLandFace)
            {
                lands++;
            }
        }

        int worst = -1;
        int worstScore = int.MaxValue;
        foreach (int id in _player.Hand)
        {
            GoldfishCard card = _player.Card(id);
            int score = card.HasLandFace ? (lands <= 3 ? 80 : 5)
                : IsPiece(id) ? 100 : card.IsModelled ? 40 - (int)card.ManaValue : 0;
            if (score < worstScore || (score == worstScore && Compare(id, worst) > 0))
            {
                worst = id;
                worstScore = score;
            }
        }

        _player.Hand.Remove(worst);
        return worst;
    }

    internal bool PlayLand()
    {
        ManaColor colors = LandColors();
        int best = ChooseLandFromHand(colors, actualLandOnly: false);
        int top = _player.TopCard;
        if (top >= 0 && _player.Card(top).IsLand && _player.CanPlayLandFromTop()
            && (best < 0 || (_player.Card(best).LandMana.Colors & ~(colors | _player.Card(top).LandMana.Colors)) == 0))
        {
            _player.RemoveTop();
            _player.EnterLand(top, !_player.Card(top).EntersUntapped);
            return true;
        }

        return _player.PlayExiledLand() || EnterLandFromHand(best, tapped: false);
    }

    internal bool PutLandFromHand(bool tapped) =>
        EnterLandFromHand(ChooseLandFromHand(LandColors(), actualLandOnly: true), tapped);

    private int ChooseLandFromHand(ManaColor colors, bool actualLandOnly)
    {
        int best = -1;
        int score = -1;
        Mana previous = default;
        bool enables = false;
        foreach (int id in _player.Hand)
        {
            GoldfishCard card = _player.Card(id);
            if (!card.HasLandFace || (actualLandOnly && !card.IsLand))
            {
                continue;
            }

            if (card.EntersUntapped && card.LandMana != previous)
            {
                previous = card.LandMana;
                enables = EnablesSpell(previous);
            }

            int value = (card.IsLand ? 100 : 0)
                + (card.EntersUntapped && enables ? 40 : 0)
                + 2 * BitOperations.PopCount((uint)(card.LandMana.Colors & ~colors))
                + (card.EntersUntapped ? 1 : 0);
            if (value > score || (value == score && Compare(id, best) < 0))
            {
                best = id;
                score = value;
            }
        }

        return best;
    }

    private bool EnterLandFromHand(int best, bool tapped)
    {
        if (best >= 0)
        {
            _player.Hand.Remove(best);
            _player.EnterLand(best, tapped || !_player.Card(best).EntersUntapped);
        }

        return best >= 0;
    }

    internal void CheckBoardCombo() => _combos.TryWin(boardOnly: true);

    internal bool CastNext(bool exileOnly = false, bool convokeOnly = false)
    {
        bool tableGame = Driver is TableGame.Seat;
        int cardsTaken = _player.CardsTakenFromOrigin;
        if (!exileOnly && !convokeOnly && Driver.CanAttemptCombos && _combos.TryWin())
        {
            if (!tableGame || _player.CardsTakenFromOrigin != cardsTaken)
            {
                return true;
            }

            if (Driver.Finished)
            {
                return false;
            }
        }

        int available = _player.Mana.Available;
        Cost? reserve = Reserve(available);
        int best = FindSpell(available, reserve, useRituals: false, out _, exileOnly, convokeOnly);
        if (best < 0 && _player.Hand.Any(id => _player.Card(id).RitualMana.Amount > 0))
        {
            best = FindSpell(available, reserve, useRituals: true, out var rituals, exileOnly, convokeOnly);
            if (rituals is not null && (!_player.Mana.CastRituals(rituals, reserve: tableGame ? SpellReserve(best, reserve) : null)
                || Driver.Finished))
            {
                return !tableGame || _player.CardsTakenFromOrigin != cardsTaken;
            }

            if (rituals is not null && !_player.Mana.Pay(_player.Card(best).CastingCost,
                _player.Tax(best), spend: false, reserve: SpellReserve(best, reserve),
                effectLife: LifeLoss(_player.Card(best))))
            {
                return !tableGame || _player.CardsTakenFromOrigin != cardsTaken;
            }
        }

        if (best < 0)
        {
            return false;
        }

        GoldfishCard spell = _player.Card(best);
        TableRemoval.Target target = default;
        if (Driver is TableGame.Seat table && spell.TableInteraction.Kind != TableRemoval.Kind.None)
        {
            target = table.FindRemoval(spell);
            if (spell.TableInteraction.Kind == TableRemoval.Kind.Sweep ? !table.CanSweepWith(spell.TableInteraction) : target.Permanent is null)
            {
                return _player.CardsTakenFromOrigin != cardsTaken;
            }
        }

        if (!_player.Mana.Pay(spell.CastingCost, _player.Tax(best), effectLife: LifeLoss(spell),
            reserve: tableGame ? SpellReserve(best, reserve) : null,
            convoke: spell.HasConvoke))
        {
            return tableGame && _player.CardsTakenFromOrigin != cardsTaken;
        }

        _player.Cast(best, target: target, paidSweep: spell.TableInteraction.Kind == TableRemoval.Kind.Sweep);
        return !tableGame || _player.CardsTakenFromOrigin != cardsTaken;
    }

    private int FindSpell(int available, Cost? reserve, bool useRituals, out List<int>? rituals, bool exileOnly, bool convokeOnly)
    {
        int best = -1;
        int bestScore = 0;
        rituals = null;
        if (!exileOnly)
        {
            for (int id = 0; id < _player.CommanderCount; id++)
            {
                if (!_player.CommanderInPlay[id])
                {
                    Consider(id, available, reserve, useRituals, ref best, ref bestScore, ref rituals, convokeOnly);
                }
            }

            foreach (int id in _player.Hand)
            {
                Consider(id, available, reserve, useRituals, ref best, ref bestScore, ref rituals, convokeOnly);
            }
        }

        IReadOnlyList<int> exiled = _player.PlayableExile;
        for (int i = 0; i < exiled.Count; i++)
        {
            Consider(exiled[i], available, reserve, useRituals, ref best, ref bestScore, ref rituals, convokeOnly);
        }

        return best;
    }

    internal int Compare(int left, int right)
    {
        if (left == right)
        {
            return 0;
        }

        string leftName = left < 0 ? "Creature token" : _player.Card(left).Name;
        string rightName = right < 0 ? "Creature token" : _player.Card(right).Name;
        int names = StringComparer.OrdinalIgnoreCase.Compare(leftName, rightName);
        return names != 0 ? names : left.CompareTo(right);
    }

    private void Consider(int id, int available, Cost? reserve, bool useRituals,
        ref int best, ref int bestScore, ref List<int>? rituals, bool convokeOnly)
    {
        GoldfishCard card = _player.Card(id);
        int tax = _player.Tax(id);
        reserve = SpellReserve(id, reserve);

        if (!CanConsider(id, card) || (convokeOnly && !card.HasConvoke)
            || (!card.HasConvoke && !useRituals && card.ManaValue + tax > available + card.CastingCost.Life / 2.0))
        {
            return;
        }

        int score = Score(id, card);
        if (score <= 0 || score < bestScore || (score == bestScore && Compare(id, best) >= 0))
        {
            return;
        }

        int lifeLoss = LifeLoss(card);
        List<int>? plan = useRituals ? _player.Mana.PlanRituals(card.CastingCost, tax, reserve, excluded: id, effectLife: lifeLoss) : null;
        if (useRituals ? plan is not null : _player.Mana.Pay(card.CastingCost, tax, spend: false, reserve: reserve, effectLife: lifeLoss, convoke: card.HasConvoke))
        {
            best = id;
            bestScore = score;
            rituals = plan;
        }
    }

    private Cost? SpellReserve(int id, Cost? reserve) =>
        Driver is TableGame.Seat && _player.IsFirstCommanderCast(id) ? null : reserve;

    internal bool WantsFreeCast(int id, GoldfishCard card) =>
        IsModelledForDriver(card) && CanConsider(id, card) && Score(id, card) > 0;

    private bool IsModelledForDriver(GoldfishCard card) =>
        card.IsModelled || (Driver is TableGame.Seat && card.TableInteraction.IsSupported);

    private bool CanConsider(int id, GoldfishCard card) =>
        !card.IsLand && Driver.Life > LifeLoss(card) && card.RitualMana.Amount == 0
        && (Driver is not TableGame.Seat || !TableCounterspell.IsCounter(card))
        && (!IsHeldAnswer(card) || (Driver is TableGame.Seat && card.TableInteraction.IsSupported))
        && (!IsPiece(id) || card.IsPermanent);

    internal static int LifeLoss(GoldfishCard card)
    {
        // A permanent's resolution effects represent its entry triggers.
        if (card.IsPermanent)
        {
            return 0;
        }

        int loss = 0;
        foreach (Effect effect in card.Effects)
        {
            if (effect.Trigger == Trigger.Resolution)
            {
                loss += LifeLoss(effect);
            }
        }

        return loss;
    }

    private static int LifeLoss(Effect effect) =>
        effect.Kind == EffectKind.LifeLoss ? effect.Amount : effect.DrawLifeLoss;

    internal void Activate()
    {
        if (!_player.HasActivations)
        {
            return;
        }

        Cost? reserve = Reserve(_player.Mana.Available);
        foreach (var permanent in _player.Board.ToArray())
        {
            int used = 0;
            foreach (Effect effect in permanent.Card.Effects)
            {
                if (effect.ActivationCost is not { } cost || permanent.Charge < effect.MinimumCharge)
                {
                    continue;
                }

                ReadOnlySpan<int> unavailable = effect.ActivationTaps ? [permanent.Id] : [];
                while (used < 5 && !Driver.Finished && !permanent.Removed
                    && (!effect.ActivationTaps || (!permanent.Tapped && _player.Ready(permanent) && !WouldAttackForLethal(permanent))))
                {
                    if (effect.Kind == EffectKind.TargetCharge && GoldfishStation.ChooseChargeTarget(_player) is null)
                    {
                        break;
                    }

                    int deploy = effect.Kind == EffectKind.DeployFromHand ? ChooseDeployment(cost.Generic + cost.Symbols.Count) : -1;
                    if (effect.Kind == EffectKind.DeployFromHand && deploy < 0)
                    {
                        break;
                    }

                    reserve = Driver is TableGame.Seat ? TableReserve() : reserve ?? Reserve(_player.Mana.Available);
                    if (!_player.Mana.Pay(cost, reserve: reserve, unavailable: unavailable, effectLife: LifeLoss(effect)))
                    {
                        break;
                    }

                    used++;
                    if (effect.ActivationTaps)
                    {
                        permanent.Tapped = true;
                    }

                    if (deploy >= 0)
                    {
                        GoldfishCard card = _player.Card(deploy);
                        int counters = DistinctLandNames();
                        _player.Hand.Remove(deploy);
                        _player.Resolve(deploy, charge: (card.Types & CardType.Spacecraft) != 0 ? counters : 0,
                            powerCounters: card.IsCreature ? counters : 0);
                    }
                    else
                    {
                        GoldfishEffects.ApplyEffect(_player, effect, permanent);
                    }
                }
            }
        }
    }

    internal void ActivateCreatureTaps()
    {
        if (!_player.HasCreatureTapActivations)
        {
            return;
        }

        foreach (var source in _player.Board.ToArray())
        {
            foreach (Effect effect in source.Card.Effects)
            {
                if (effect.ActivationSubtype is not { } subtype || source.Charge < effect.MinimumCharge)
                {
                    continue;
                }

                for (int used = 0; used < 5 && !Driver.Finished && !source.Removed; used++)
                {
                    var crew = _player.Board.Where(creature => creature.Creature && !creature.Tapped
                        && creature.Card.CreatureSubtypes.Contains(subtype, StringComparer.OrdinalIgnoreCase))
                        .Take(effect.ActivationCreatures).ToArray();
                    int target = crew.Length == effect.ActivationCreatures ? Search.FindSpacecraft() : -1;
                    if (target < 0 || (Driver is TableGame.Seat && !CanTapWithReserve(crew.Select(creature => creature.Id).ToArray())))
                    {
                        break;
                    }

                    foreach (var creature in crew)
                    {
                        creature.Tapped = true;
                    }
                    Search.PutChargedSpacecraft(target, effect.Amount);
                }
            }
        }
    }

    private int ChooseDeployment(int activationMana)
    {
        int best = -1;
        double bestValue = activationMana;
        foreach (int id in _player.Hand)
        {
            GoldfishCard card = _player.Card(id);
            if ((card.IsCreature || (card.Types & CardType.Spacecraft) != 0) && card.ManaValue > bestValue)
            {
                best = id;
                bestValue = card.ManaValue;
            }
        }

        return best;
    }

    internal void Cycle(bool usedLandDrop)
    {
        if (!_player.HasCycling || Driver.Finished || _player.TopCard < 0)
        {
            return;
        }

        int lands = 0;
        int nextMana = _player.Mana.Treasure;
        foreach (var source in _player.Board)
        {
            if (source.Land)
            {
                lands++;
                nextMana += source.Card.LandMana.Amount;
            }
            else
            {
                nextMana += Math.Max(source.Card.PermanentMana.Amount, source.Card.SacrificeMana.Amount);
            }
        }
        nextMana += _player.Hand.Any(id => _player.Card(id).HasLandFace) ? 1 : 0;

        for (int used = 0; used < 5 && !Driver.Finished && _player.TopCard >= 0; used++)
        {
            int index = _player.Hand.FindIndex(id =>
            {
                GoldfishCard card = _player.Card(id);
                return card.CyclingCost is { } cost
                    && (card.IsLand ? usedLandDrop && lands >= 5 : !card.CastingCost.IsPayable || card.ManaValue > nextMana)
                    && _player.Mana.Pay(cost, spend: false, reserve: TableReserve());
            });
            if (index < 0)
            {
                break;
            }

            int target = _player.Hand[index];
            if (!_player.Mana.Pay(_player.Card(target).CyclingCost!, reserve: TableReserve()))
            {
                break;
            }

            _player.Hand.Remove(target);
            _player.Draw(1);
        }
    }

    private bool WouldAttackForLethal(GoldfishPlayer.Permanent permanent)
    {
        if (!permanent.Creature)
        {
            return false;
        }

        int power = GoldfishEffects.Power(_player, permanent);
        return Driver.WouldAttackForLethal(permanent, power);
    }

    private int Score(int id, GoldfishCard card)
    {
        if (Driver is TableGame.Seat table && card.TableInteraction.Kind != TableRemoval.Kind.None)
        {
            if (card.TableInteraction.Kind == TableRemoval.Kind.Sweep)
            {
                return table.CanSweepWith(card.TableInteraction) ? 800 : 0;
            }

            return table.FindRemoval(card).Permanent is null ? 0 : 550;
        }
        if (!card.IsPermanent && card.IsSweeper)
        {
            return _player.CreatureCount <= 1 && Driver.CanSweep ? 800 : 0;
        }

        if (Driver.Turn <= 5 && IsMana(card))
        {
            return 700 + card.PermanentMana.Amount + card.LandsToBattlefield;
        }

        if (id < _player.CommanderCount)
        {
            return 600;
        }

        foreach (Effect effect in card.Effects)
        {
            if (effect.Kind == EffectKind.Draw)
            {
                return 500;
            }
        }

        if (card.Search is not null)
        {
            return 400;
        }

        return IsPiece(id) ? 350 : Math.Max(Threat(card), IsMana(card) ? 1 : 0);
    }

    internal static int Threat(GoldfishCard card)
    {
        int score = card.IsCreature || card.Station?.CreatureTier is not null
            ? (card.IsCreature ? 10 : 8) + card.Power * 3 + (card.IsEvasive ? 2 : 0) + (card.HasHaste ? 1 : 0)
            : card.Station is not null ? 1 : 0;
        foreach (Effect effect in card.Effects)
        {
            score += effect.Kind switch
            {
                EffectKind.Tokens => 10 + effect.Amount * effect.TokenPower * 3,
                EffectKind.OpponentLifeLoss or EffectKind.TargetOpponentLifeLoss => 10 + effect.Amount * 5,
                EffectKind.LifeGain => effect.Amount,
                EffectKind.Discover => 10 + effect.Amount,
                EffectKind.RevealLandOrDraw => 15,
                EffectKind.AdditionalLand => 15,
                EffectKind.TeamPump => 10 + effect.Amount * 3,
                EffectKind.Treasure => effect.Amount * 5,
                _ => 0,
            };
        }

        return Math.Min(349, score);
    }

    internal Cost? TableReserve() => Driver is TableGame.Seat && Driver.ShouldHoldAnswers ? Reserve(_player.Mana.Available) : null;

    internal bool CanTapWithReserve(ReadOnlySpan<int> unavailable) =>
        TableReserve() is not { } reserve || _player.Mana.Pay(reserve, spend: false, unavailable: unavailable, untappedOnly: true);

    internal Cost? Reserve(int available)
    {
        if (!Driver.ShouldHoldAnswers)
        {
            return null;
        }

        Cost? cost = null;
        int reserve = int.MaxValue;
        foreach (int id in _player.Hand)
        {
            GoldfishCard card = _player.Card(id);
            int amount = card.CastingCost.Generic + card.CastingCost.Symbols.Count;
            bool eligible = Driver is TableGame.Seat
                ? TableCounterspell.IsSupported(card)
                : IsHeldAnswer(card) && card.IsInstantSpeed && amount <= available - 2;
            if (eligible && amount < reserve
                && _player.Mana.Pay(card.CastingCost, spend: false, untappedOnly: Driver is TableGame.Seat))
            {
                reserve = amount;
                cost = card.CastingCost;
            }
        }

        return cost;
    }

    private bool EnablesSpell(Mana land)
    {
        foreach (int id in _player.Hand)
        {
            GoldfishCard card = _player.Card(id);
            if (!card.IsLand && IsModelledForDriver(card) && _player.Mana.Enables(card.CastingCost, land))
            {
                return true;
            }
        }

        return false;
    }

    internal ManaColor LandColors()
    {
        ManaColor colors = ManaColor.None;
        foreach (var permanent in _player.Board)
        {
            if (permanent.Land)
            {
                colors |= permanent.Card.LandMana.Colors;
            }
        }

        return colors;
    }

    internal int DistinctLandNames()
    {
        int names = 0;
        for (int i = 0; i < _player.Board.Count; i++)
        {
            GoldfishPlayer.Permanent land = _player.Board[i];
            if (!land.Land)
            {
                continue;
            }

            int earlier = 0;
            while (earlier < i && (!_player.Board[earlier].Land
                || !land.Card.Name.Equals(_player.Board[earlier].Card.Name, StringComparison.OrdinalIgnoreCase)))
            {
                earlier++;
            }

            if (earlier == i)
            {
                names++;
            }
        }

        return names;
    }

    private static bool IsMana(GoldfishCard card) => card.PermanentMana.Amount > 0 || card.RitualMana.Amount > 0
        || card.SacrificeMana.Amount > 0 || card.LandsToBattlefield + card.LandsToHand > 0;

    private static bool IsHeldAnswer(GoldfishCard card) => !card.IsPermanent
        && (card.Answers != Answer.None || card.IsTargetedRemoval);
}
