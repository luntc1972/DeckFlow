using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>Tracks floating mana and evaluates payments from the pilot's current sources.</summary>
internal sealed partial class GoldfishMana(GoldfishPlayer player, bool useArtifactGroups = false)
{
    private const ManaColor GenericConvoke = (ManaColor)64;
    private static readonly Mana UrzaMana = new(ManaColor.Blue, 1) { UrzaTap = true };
    internal const ManaColor AnyColor = ManaColor.White | ManaColor.Blue | ManaColor.Black | ManaColor.Red | ManaColor.Green;

    private Mana[] _sources = new Mana[104];
    private GoldfishPlayer.Permanent?[] _owners = new GoldfishPlayer.Permanent?[104];
    private int[] _spent = new int[104];
    private bool[] _talismanSources = new bool[104];
    private Mana[] _talismanUsed = [];
    private int[] _talismanAssigned = [];
    private readonly List<Mana> _floating = [];
    private int _sourceCount;
    private bool _usesConditionalMana;
    private bool _hasLegendaryColorChoice;
    private bool _paidWithLegendaryMana;

    private Dictionary<GoldfishPlayer.Permanent, GoldfishPlayer.Permanent>? _additionalTaps;
    internal int PaidColorCount { get; private set; }

    internal int Treasure
    {
        get => player.TokenCount(GoldfishTokenType.Treasure);
        set => player.SetTokenCount(GoldfishTokenType.Treasure, value);
    }

    /// <summary>Adds produced mana to the pool when the amount is positive.</summary>
    internal void Float(Mana mana)
    {
        if (mana.Amount > 0)
        {
            _floating.Add(mana);
        }
    }

    /// <summary>Clears unspent mana and other phase-scoped payment state.</summary>
    internal void ClearFloating()
    {
        _floating.Clear();
        _paidWithLegendaryMana = false;
    }

    /// <summary>Carries supported mana-granted protection from payment onto the spell on the stack.</summary>
    internal GoldfishCard ApplyPaidSpellProtection(GoldfishCard spell, bool free = false)
    {
        bool protectedByPayment = _paidWithLegendaryMana;
        _paidWithLegendaryMana = false;
        return protectedByPayment && !free && spell.IsLegendary ? TableCounterspell.WithCounterProtection(spell) : spell;
    }

    internal int Available
    {
        get
        {
            Refresh();
            return Total();
        }
    }

    /// <summary>Checks whether adding a hypothetical source would enable a currently unaffordable cost.</summary>
    internal bool Enables(Cost cost, Mana source, int tax)
    {
        Refresh(cost: cost);
        int life = (int)Math.Ceiling(player.Driver.Life) - 1;
        if (cost.Generic + cost.Symbols.Count + tax > Total() + source.Amount
            || CanPayWithOptions(cost, tax, null, life, _sourceCount, false))
        {
            return false;
        }

        Add(source);
        return CanPayWithOptions(cost, tax, null, life, _sourceCount, false);
    }

    /// <summary>Spends spare mana while retaining the spell's Sunburst and counter protection information.</summary>
    internal bool PayDrawTax(int price, Cost? pending, ReadOnlySpan<int> unavailable, bool ignoreReserve = false)
    {
        int colors = PaidColorCount;
        bool legendary = _paidWithLegendaryMana;
        try
        {
            if (ignoreReserve)
            {
                // Scripted payment can spend strategically reserved mana, subject to normal payment legality.
                return Pay(new Cost { Generic = price });
            }
            return Pay(new Cost { Generic = price }, reserve: pending ?? player.Policy.TableReserve(),
                unavailable: unavailable, persistentReserve: pending is null);
        }
        finally
        {
            PaidColorCount = colors;
            _paidWithLegendaryMana = legendary;
        }
    }

    /// <summary>Tests or commits a mana payment, accounting for tax, life, convoke, and reserves.</summary>
    internal bool Pay(Cost cost, int tax = 0, bool spend = true, Cost? reserve = null, ReadOnlySpan<int> unavailable = default,
        int effectLife = 0, bool convoke = false, bool persistentReserve = true, bool untappedOnly = false,
        bool allowReadyConvoke = false, Span<int> manaLeft = default)
    {
        if (spend)
        {
            _paidWithLegendaryMana = false;
        }

        if (effectLife > 0 && player.Driver.Life <= effectLife)
        {
            return false;
        }

        int life = (int)Math.Ceiling(player.Driver.Life) - 1 - effectLife;
        bool keepsReserveUntapped = persistentReserve && player.Driver.KeepsReserveUntapped;
        if (!TryPreparePayment(cost, tax, reserve, life, keepsReserveUntapped, unavailable, convoke, untappedOnly,
            allowReadyConvoke, null, out int manaSources, out int pain))
        {
            return false;
        }

        if (!spend)
        {
            MeasureManaLeft(manaLeft, manaSources);
            return true;
        }

        PaidColorCount = player.HasManaModels ? SunburstColors(manaSources) : 0;
        _paidWithLegendaryMana = cost.LegendarySpell && _hasLegendaryColorChoice && UseLegendaryColorChoice(cost, tax, life);
        int floatingCount = _floating.Count;
        int treasureSpent = 0;
        if (_usesConditionalMana)
        {
            // Activate conditional sources before sacrificing permanents that enable them.
            for (int i = floatingCount + 1; i < manaSources; i++)
            {
                if (_spent[i] > 0 && _owners[i] is { Card.ConditionalMana: not ManaCondition.None } conditional)
                {
                    player.Tap(conditional);
                }
            }
        }
        for (int i = 0; i < _sourceCount; i++)
        {
            int used = _spent[i];
            if (used == 0)
            {
                continue;
            }

            Mana remaining = _sources[i] with { Amount = _sources[i].Amount - used };
            if (i < floatingCount)
            {
                _floating[i] = remaining;
            }
            else if (i == floatingCount)
            {
                Treasure -= used;
                treasureSpent = used;
            }
            else if (_owners[i] is { } owner)
            {
                if (i >= manaSources)
                {
                    player.Tap(owner);
                    continue;
                }

                if (!_sources[i].UrzaTap && owner.Card.Name == "Pentad Prism")
                {
                    owner.Charge -= used;
                    continue;
                }

                if (AdditionalTap(owner, i) is { } helper)
                {
                    player.Tap(helper);
                }

                if (owner.Land && owner.Tapped && player.CanSacrificeLandForMana)
                {
                    player.Remove(owner);
                }
                else if (!_sources[i].UrzaTap && SacrificesForMana(owner))
                {
                    player.Remove(owner);
                }
                else if (owner.Card.ConditionalMana == ManaCondition.None)
                {
                    // Count a source once per payment so affordability never assumes a future untap.
                    player.Tap(owner);
                }

                Float(remaining);
            }
            else
            {
                _groups?.Commit(player, i);
            }
        }

        if (pain > 0)
        {
            player.Driver.DamageSelf(pain);
        }
        player.Driver.ChangeLife(-(double)cost.Life, checkForLoss: false);
        if (treasureSpent > 0)
        {
            player.TreasurePaymentCommitted(treasureSpent);
        }
        return true;
    }

    /// <summary>Use the same source order for ritual forecasts and committed payments.</summary>
    private bool TryPreparePayment(Cost cost, int tax, Cost? reserve, int life, bool keepsReserveUntapped,
        ReadOnlySpan<int> unavailable, bool convoke, bool untappedOnly, bool allowReadyConvoke,
        RitualSources? forecast, out int manaSources, out int pain)
    {
        pain = 0;
        int floatingCount = forecast?.Floating.Count ?? _floating.Count;
        bool tapTreasures = CanTapTokenMana && (forecast?.Treasure ?? Treasure) > 0;
        manaSources = PreparePayment(cost, reserve, unavailable, convoke, untappedOnly, allowReadyConvoke, tapTreasures, forecast);
        if (!CanPayWithOptions(cost, tax, reserve, life, manaSources, keepsReserveUntapped, floatingCount))
        {
            if (!tapTreasures)
            {
                return false;
            }

            // Try the printed Treasure ability when preserving all Treasures could not fund the payment.
            manaSources = PreparePayment(cost, reserve, unavailable, convoke, untappedOnly, allowReadyConvoke, tapTreasures: false, forecast);
            if (!CanPayWithOptions(cost, tax, reserve, life, manaSources, keepsReserveUntapped, floatingCount))
            {
                return false;
            }
        }

        pain = player.HasManaModels ? TalismanDamage(cost, tax, life, manaSources, floatingCount) : 0;
        return pain == 0 || pain + cost.Life <= life;
    }

    /// <summary>Collects sources eligible for the contemplated payment and adds supported alternatives.</summary>
    private int PreparePayment(Cost cost, Cost? reserve, ReadOnlySpan<int> unavailable, bool convoke,
        bool untappedOnly, bool allowReadyConvoke, bool tapTreasures, RitualSources? forecast)
    {
        Refresh(unavailable, tapTreasures, cost, reserve, forecast);
        if (untappedOnly)
        {
            _sources.AsSpan(0, _floating.Count).Clear();
        }

        int manaSources = _sourceCount;
        if (convoke)
        {
            foreach (var creature in player.Board)
            {
                if (_additionalTaps?.ContainsValue(creature) != true && creature.Creature && !creature.Tapped && (allowReadyConvoke || player.AfterCombat || !player.Ready(creature))
                    && !unavailable.Contains(creature.Id) && Array.IndexOf(_owners, creature, 0, manaSources) < 0)
                {
                    ManaColor colors = creature.Card.CreatureColors;
                    Add(new Mana(colors == ManaColor.None ? GenericConvoke : colors, 1), creature);
                    _groups?.BindConvoke(this, creature, _sourceCount - 1);
                }
            }
        }

        return manaSources;
    }

    /// <summary>Tests whether discarding spare cards to Skirge would produce enough black mana without spending them.</summary>
    internal bool CanPayAfterSkirge(Cost cost, int tax = 0, Cost? reserve = null, int excluded = -1,
        ReadOnlySpan<int> unavailable = default, ReadOnlySpan<int> pending = default, int effectLife = 0)
    {
        if (!cost.IsPayable || !HasLiveSkirge())
        {
            return false;
        }

        int usable = 0;
        foreach (int id in player.Hand)
        {
            if (CanDiscardForMana(id, excluded, pending))
            {
                usable++;
            }
        }

        if (usable == 0)
        {
            return false;
        }

        Refresh(unavailable, cost: cost, reserve: reserve);
        int life = (int)Math.Ceiling(player.Driver.Life) - 1 - effectLife;
        bool persistent = player.Driver.KeepsReserveUntapped;
        if (life < 0 || (_groups is null
            ? CanPay(cost, tax, reserve, life, persistentReserve: persistent)
            : CanPayWithOptions(cost, tax, reserve, life, _sourceCount, persistent)))
        {
            return false;
        }

        int option = 0;
        int index = _floating.Count;
        do
        {
            AddForecastFloating(new Mana(ManaColor.Black, usable), index);
            if (CanPay(cost, tax, reserve, life, persistentReserve: persistent, floatingCount: index + 1))
            {
                return true;
            }
        }
        while (TryNextForecast(unavailable, cost, reserve, option++));
        return false;
    }

    // Forecasts move slots when adding floating mana. Rebuild before changing which artifacts are grouped.
    private bool TryNextForecast(ReadOnlySpan<int> unavailable, Cost cost, Cost? reserve, int option, int extraPips = 0)
    {
        if (_groups is null)
        {
            return false;
        }

        Refresh(unavailable, cost: cost, reserve: reserve);
        return _groups.TryForecast(this, option, cost.Symbols.Count + (reserve?.Symbols.Count ?? 0) + extraPips);
    }

    /// <summary>Chooses the least useful card that may be discarded for mana.</summary>
    private int SelectManaDiscard(int excluded, ReadOnlySpan<int> pending)
    {
        int discard = -1;
        int worst = int.MaxValue;
        foreach (int id in player.Hand)
        {
            if (CanDiscardForMana(id, excluded, pending))
            {
                int score = player.Policy.Score(id, player.Card(id));
                if (score < worst || (score == worst && player.Policy.Compare(id, discard) > 0))
                {
                    discard = id;
                    worst = score;
                }
            }
        }

        return discard;
    }

    /// <summary>Checks whether the pilot controls an active Skirge mana ability.</summary>
    private bool HasLiveSkirge() =>
        player.HasSkirgeMana && !player.Driver.Finished && player.Board.Any(permanent => !permanent.Removed
            && permanent.Card.Effects.Any(effect => effect.Kind == EffectKind.SkirgeDiscardMana && permanent.IsActive(effect)));

    /// <summary>Excludes the intended spell, pending pieces, and held answers from mana discards.</summary>
    private bool CanDiscardForMana(int id, int excluded, ReadOnlySpan<int> pending) =>
        id != excluded && !pending.Contains(id) && !player.Policy.IsPiece(id) && !GoldfishPolicy.IsHeldAnswer(player.Card(id));

    /// <summary>Finds a sequence of rituals that can fund the target cost without committing the casts.</summary>
    internal List<int>? PlanRituals(Cost cost, int tax = 0, Cost? reserve = null,
        ReadOnlySpan<int> unavailable = default, ReadOnlySpan<int> pending = default, int excluded = -1, int effectLife = 0, Span<int> manaLeft = default)
    {
        if (!cost.IsPayable || !player.Hand.Any(id => player.RitualForecast(player.Card(id)).Amount > 0))
        {
            return null;
        }

        bool table = player.Driver.KeepsReserveUntapped;
        int life = (int)Math.Ceiling(player.Driver.Life) - 1;
        int floatingCount = _floating.Count;
        RitualSources? forecast = _groups is null ? null : new(_floating, Treasure);
        if (forecast is null)
        {
            Refresh(unavailable);
        }
        if (life < effectLife || CanPayRitualPlanCost(cost, tax, reserve, life - effectLife, table, floatingCount,
            unavailable, forecast, out _))
        {
            return null;
        }

        // Spend only scratch mana until a hand-order sequence pays for the follow-up.
        List<int> plan = [];
        foreach (int id in player.Hand)
        {
            GoldfishCard card = player.Card(id);
            Mana output = player.RitualForecast(card);
            if (output.Amount <= 0 || id == excluded || pending.Contains(id) || !player.CanCastManaModel(id))
            {
                continue;
            }

            int lifeLoss = GoldfishPolicy.LifeLoss(player, id);
            if (life < lifeLoss)
            {
                continue;
            }

            Cost ritualCost = player.CostToPay(id, out int ritualTax);
            if (!CanPayRitualPlanCost(ritualCost, ritualTax, table ? reserve : null, life - lifeLoss,
                table, floatingCount, unavailable, forecast, out int pain))
            {
                continue;
            }

            plan.Add(id);
            if (forecast is null)
            {
                SpendForecastMana(output, ref floatingCount);
            }
            else
            {
                SpendGroupedForecast(forecast, output);
                floatingCount = forecast.Floating.Count;
            }
            life -= ritualCost.Life + lifeLoss + pain;
            if (life >= effectLife && CanPayRitualPlanCost(cost, tax, reserve, life - effectLife, table,
                floatingCount, unavailable, forecast, out _))
            {
                MeasureManaLeft(manaLeft, _sourceCount, floatingCount);
                return plan;
            }
        }

        return null;
    }

    private void SpendForecastMana(Mana output, ref int floatingCount)
    {
        for (int i = 0; i < _sourceCount; i++)
        {
            _sources[i] = _sources[i] with { Amount = _sources[i].Amount - _spent[i] };
        }

        // Match real payment order: floating mana, Treasure, then untapped permanents.
        for (int i = floatingCount + 1; i < _sourceCount; i++)
        {
            if (_spent[i] == 0)
            {
                continue;
            }

            InsertForecastFloatingMana(floatingCount++, i, _sources[i]);
        }

        Add(default);
        InsertForecastFloatingMana(floatingCount++, _sourceCount - 1, output);
    }

    /// <summary>Moves mana into the forecast's floating pool, where it no longer costs life.</summary>
    private void InsertForecastFloatingMana(int index, int last, Mana mana)
    {
        Array.Copy(_sources, index, _sources, index + 1, last - index);
        _sources[index] = mana;
        if (player.HasManaModels)
        {
            Array.Copy(_talismanSources, index, _talismanSources, index + 1, last - index);
            _talismanSources[index] = false;
        }
    }

    /// <summary>Checks a forecast payment against the life left after earlier rituals.</summary>
    private bool CanPayRitualPlanCost(Cost cost, int tax, Cost? reserve, int life, bool table, int floatingCount,
        ReadOnlySpan<int> unavailable, RitualSources? forecast, out int pain)
    {
        if (forecast is not null)
        {
            return TryPreparePayment(cost, tax, reserve, life, table, unavailable, convoke: false, untappedOnly: false,
                allowReadyConvoke: false, forecast, out _, out pain);
        }

        pain = 0;
        if (!CanPay(cost, tax, reserve, life, persistentReserve: table, floatingCount: floatingCount))
        {
            return false;
        }

        pain = player.HasManaModels ? TalismanDamage(cost, tax, life, _sourceCount, floatingCount) : 0;
        return pain == 0 || pain + cost.Life <= life;
    }

    /// <summary>Pays for and casts the selected rituals in their planned order.</summary>
    internal bool CastRituals(List<int> rituals, ReadOnlySpan<int> unavailable = default, Cost? reserve = null)
    {
        foreach (int id in rituals)
        {
            if (player.Driver.Finished || !player.CanCastManaModel(id) || !Pay(player.CostToPay(id, out int tax), tax, reserve: reserve,
                unavailable: unavailable, effectLife: GoldfishPolicy.LifeLoss(player, id))
                || !player.Cast(id))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Tests a payment using an eligible artifact as an additional source of blue mana.</summary>
    private bool CanPayWithUrzaOption(Cost cost, int tax, Cost? reserve, int life, int manaSources, bool persistentReserve,
        int floatingCount)
    {
        if (CanPay(cost, tax, reserve, life, manaSources, persistentReserve, floatingCount))
        {
            return true;
        }

        if (!player.HasArtifactBlueMana)
        {
            return false;
        }

        // A multi-mana artifact can supply its own output or Urza's one blue, never both.
        for (int i = 0; i < manaSources; i++)
        {
            Mana native = _sources[i];
            if (!native.UrzaBlueAlternative)
            {
                continue;
            }

            _sources[i] = UrzaMana;
            if (CanPay(cost, tax, reserve, life, manaSources, persistentReserve, floatingCount))
            {
                return true;
            }

            _sources[i] = native;
        }

        return false;
    }

    /// <summary>Checks current sources for a payment that satisfies the cost and retained reserve.</summary>
    private bool CanPay(Cost cost, int tax, Cost? reserve, int life, int manaSources = -1, bool persistentReserve = false,
        int floatingCount = -1)
    {
        floatingCount = floatingCount < 0 ? _floating.Count : floatingCount;
        SetLegendaryColorChoices(_sources.AsSpan(0, _sourceCount), cost.LegendarySpell);
        return cost.Generic + cost.Symbols.Count + tax <= Total()
            && ((ManaPayment.TryPay(_sources.AsSpan(0, _sourceCount), cost, _spent.AsSpan(0, _sourceCount), life, tax)
                    && (reserve is null || LeavesAnswer(reserve, life - cost.Life, manaSources < 0 ? _sourceCount : manaSources,
                        persistentReserve, floatingCount)))
                || (player.Driver.KeepsReserveUntapped && reserve is not null
                    && TryPayWithReserve(cost, reserve, tax, life, manaSources, persistentReserve, floatingCount)));
    }

    /// <summary>Tries an alternative allocation that keeps the selected answer affordable.</summary>
    private bool TryPayWithReserve(Cost cost, Cost reserve, int tax, int life, int manaSources, bool persistentReserve, int floatingCount)
    {
        int count = manaSources < 0 ? _sourceCount : manaSources;
        Array.Clear(_spent, count, _sourceCount - count);
        if (ManaPayment.TryPayWithReserve(_sources.AsSpan(0, count), cost, reserve, _spent.AsSpan(0, count), life, tax)
            && ((!persistentReserve && !_usesConditionalMana && !_hasLegendaryColorChoice)
                || LeavesAnswer(reserve, life - cost.Life, count, persistentReserve, floatingCount)))
        {
            return true;
        }

        if (!persistentReserve && !_usesConditionalMana && !_hasLegendaryColorChoice)
        {
            return false;
        }

        // Keep whole permanents untapped so their remaining mana survives the end of the turn.
        Span<Mana> usable = _sourceCount <= ManaPayment.StackSourceLimit
            ? stackalloc Mana[_sourceCount] : new Mana[_sourceCount];
        _sources.AsSpan(0, _sourceCount).CopyTo(usable);
        SetLegendaryColorChoices(usable, reserve.LegendarySpell);
        if (!ManaPayment.TryPay(usable[floatingCount..count], reserve, _spent.AsSpan(floatingCount, count - floatingCount), life - cost.Life))
        {
            return false;
        }

        _sources.AsSpan(0, _sourceCount).CopyTo(usable);
        usable[floatingCount] = usable[floatingCount] with { Amount = usable[floatingCount].Amount - _spent[floatingCount] };
        for (int i = floatingCount + 1; i < count; i++)
        {
            if (_spent[i] != 0)
            {
                usable[i] = default;
            }
        }

        return ManaPayment.TryPay(usable, cost, _spent.AsSpan(0, _sourceCount), life, tax)
            && ((!_usesConditionalMana && !_hasLegendaryColorChoice)
                || LeavesAnswer(reserve, life - cost.Life, count, persistentReserve, floatingCount));
    }

    /// <summary>Checks whether unspent eligible sources can still pay for the reserved answer.</summary>
    private bool LeavesAnswer(Cost cost, int life, int manaSources, bool persistentReserve, int floatingCount)
    {
        if (cost.Generic + cost.Symbols.Count > Total() - SpentTotal())
        {
            return false;
        }

        Span<Mana> remaining = manaSources <= ManaPayment.StackSourceLimit
            ? stackalloc Mana[manaSources] : new Mana[manaSources];
        Span<int> spent = manaSources <= ManaPayment.StackSourceLimit
            ? stackalloc int[manaSources] : new int[manaSources];
        var conditions = ConditionsAfterPayment(floatingCount, manaSources);
        for (int i = 0; i < manaSources; i++)
        {
            remaining[i] = persistentReserve && (i < floatingCount || (i > floatingCount && _spent[i] > 0))
                ? default
                : RemainingMana(i, conditions);
        }

        SetLegendaryColorChoices(remaining, cost.LegendarySpell);
        return ManaPayment.TryPay(remaining, cost, spent, life);
    }

    /// <summary>Allows restricted colored mana for legendary spells while retaining colorless mode.</summary>
    private void SetLegendaryColorChoices(Span<Mana> sources, bool legendarySpell)
    {
        if (!_hasLegendaryColorChoice)
        {
            return;
        }

        foreach (ref Mana source in sources)
        {
            if (source.LegendaryColorChoice)
            {
                source = source with
                {
                    Colors = legendarySpell ? ManaColor.Colorless | AnyColor : ManaColor.Colorless,
                };
            }
        }
    }

    /// <summary>Verifies that a selected source paid in its legendary-only colored mode.</summary>
    private bool UseLegendaryColorChoice(Cost cost, int tax, int life)
    {
        Span<Mana> selected = _sourceCount <= ManaPayment.StackSourceLimit
            ? stackalloc Mana[_sourceCount] : new Mana[_sourceCount];
        Span<int> spent = _sourceCount <= ManaPayment.StackSourceLimit
            ? stackalloc int[_sourceCount] : new int[_sourceCount];
        for (int i = 0; i < selected.Length; i++)
        {
            selected[i] = _sources[i] with { Amount = _spent[i] };
        }

        // Confirm a legal payment with at least one selected source in its colored-only mode.
        // This distinguishes that ability from paying a colorless symbol with the same Halfling.
        for (int i = 0; i < selected.Length; i++)
        {
            Mana source = selected[i];
            if (!source.LegendaryColorChoice || source.Amount == 0)
            {
                continue;
            }

            selected[i] = source with { Colors = AnyColor };
            if (ManaPayment.TryPay(selected, cost, spent, life, tax) && spent[i] > 0)
            {
                spent.CopyTo(_spent);
                return true;
            }

            selected[i] = source;
        }

        return false;
    }

    internal bool CanTapLegendaryCreature => player.AfterCombat && player.HasLegendaryCreatureMana
        && player.Board.Exists(source => source.Card.Effects.Any(effect =>
            effect.Kind == EffectKind.LegendaryCreatureMana && source.IsActive(effect)));

    /// <summary>Identifies an owner that is sacrificed instead of tapped when used for mana.</summary>
    private static bool SacrificesForMana(GoldfishPlayer.Permanent owner) =>
        owner.Card.SacrificeMana.Amount > 0 && owner.Card.PermanentMana.Amount == 0 && !owner.Land;

    /// <summary>Collects the modeled mana colors available from the pilot's legendary permanents.</summary>
    private ManaColor LegendaryColors(int manaSources = 0)
    {
        ManaColor colors = ManaColor.None;
        foreach (var source in player.Board)
        {
            if (source.Card.IsLegendary && (source.Creature || source.Card.IsPlaneswalker))
            {
                int index = manaSources > 0 && SacrificesForMana(source) ? Array.IndexOf(_owners, source, 0, manaSources) : -1;
                if (index < 0 || _spent[index] == 0 || _sources[index].UrzaTap)
                {
                    colors |= source.Card.PermanentColors;
                }
            }
        }

        return colors;
    }

    /// <summary>Calculates remaining artifacts and legendary colors after the planned payment.</summary>
    private (int Artifacts, ManaColor Legendary) ConditionsAfterPayment(int floatingCount, int manaSources)
    {
        if (!_usesConditionalMana)
        {
            return default;
        }

        int artifacts = player.ArtifactCount - _spent[floatingCount];
        for (int i = floatingCount + 1; i < manaSources; i++)
        {
            if (_spent[i] > 0 && !_sources[i].UrzaTap && _owners[i] is { Artifact: true } owner && SacrificesForMana(owner))
            {
                artifacts--;
            }
        }

        return (artifacts, LegendaryColors(manaSources));
    }

    /// <summary>Computes the remaining mana of one source after spending and conditional-source adjustments.</summary>
    private Mana RemainingMana(int index, (int Artifacts, ManaColor Legendary) conditions)
    {
        Mana left = _sources[index] with { Amount = _sources[index].Amount - _spent[index] };
        return (left.UrzaTap ? null : _owners[index]?.Card.ConditionalMana) switch
        {
            ManaCondition.LegendaryColors when conditions.Legendary == ManaColor.None => default,
            ManaCondition.LegendaryColors => left with { Colors = left.Colors & conditions.Legendary },
            ManaCondition.Metalcraft when conditions.Artifacts < 3 => default,
            _ => left,
        };
    }

    internal bool CanTapTokenMana => player.HasTokenGreenMana && player.Board.Exists(source =>
        !source.Removed && source.Card.Effects.Any(effect => effect.Kind == EffectKind.TokenGreenMana && source.IsActive(effect)));

    /// <summary>Rebuilds the source list from floating mana, resources, and usable permanents.</summary>
    private void Refresh(ReadOnlySpan<int> unavailable = default, bool tapTreasures = false, Cost? cost = null,
        Cost? reserve = null, RitualSources? forecast = null)
    {
        _sourceCount = 0;
        _additionalTaps?.Clear();
        _usesConditionalMana = false;
        _hasLegendaryColorChoice = false;
        foreach (Mana mana in forecast?.Floating ?? _floating)
        {
            Add(mana);
        }

        Add(new Mana(AnyColor, tapTreasures ? 0 : forecast?.Treasure ?? Treasure));
        bool canTapLegendary = CanTapLegendaryCreature;
        bool canTapArtifact = player.HasArtifactBlueMana && player.Board.Exists(source => source.Card.Effects.Any(effect =>
            effect.Kind == EffectKind.ArtifactBlueMana && source.IsActive(effect)));
        int? artifacts = null;
        ManaColor? legendary = null;
        bool canTapTokens = CanTapTokenMana;
        foreach (var permanent in player.Board)
        {
            if (unavailable.Contains(permanent.Id) || forecast?.Spent.Contains(permanent) == true)
            {
                continue;
            }

            if (permanent.Tapped && permanent.Land && player.CanSacrificeLandForMana)
            {
                Add(new Mana(ManaColor.Black, 1), permanent);
                continue;
            }

            GoldfishCard card = permanent.Card;
            if (permanent.Tapped && card.Name != "Pentad Prism")
            {
                continue;
            }
            Mana mana = card.ConditionalMana switch
            {
                ManaCondition.LegendaryColors => new Mana(legendary ??= LegendaryColors(), 1),
                ManaCondition.Metalcraft => (artifacts ??= player.ArtifactCount) >= 3 ? card.PermanentMana : default,
                _ => permanent.Land ? card.LandMana : card.PermanentMana.Amount > 0 ? card.PermanentMana : card.SacrificeMana,
            };
            if (player.HasManaModels && !permanent.Land)
            {
                mana = card.Name switch
                {
                    "Talisman of Progress" => new Mana(ManaColor.Colorless | ManaColor.White | ManaColor.Blue, 1),
                    "Talisman of Hierarchy" => new Mana(ManaColor.Colorless | ManaColor.White | ManaColor.Black, 1),
                    "Talisman of Creativity" => new Mana(ManaColor.Colorless | ManaColor.Blue | ManaColor.Red, 1),
                    "Pentad Prism" => new Mana(AnyColor, permanent.Charge),
                    _ => mana,
                };
            }

            if (!permanent.Land && card.Rules.Count > 0 && NeedsCreatureTap(permanent) && player.Ready(permanent))
            {
                mana = WithCreatureMana(permanent, unavailable, forecast, canTapTokens, canTapArtifact);
            }

            if (player.HasSpockModels && player.SpockMana(permanent) is int bonus && bonus > 0)
            {
                mana = new Mana(AnyColor, mana.Amount + bonus);
            }

            if (canTapTokens && permanent.Id == -1 && mana.Amount == 0 && _additionalTaps?.ContainsValue(permanent) != true
                && (tapTreasures || permanent.ResourceToken != GoldfishTokenType.Treasure))
            {
                mana = new Mana(ManaColor.Green, 1);
            }

            if (canTapLegendary && permanent.Creature && card.IsLegendary && card.SacrificeMana.Amount == 0
                && (mana.Amount <= 1 || !player.Ready(permanent)))
            {
                Add(new Mana(AnyColor, 1), permanent);
            }
            else
            {
                bool nativeReady = mana.Amount > 0 && mana.Colors != ManaColor.None && player.Ready(permanent);
                bool inTreasurePool = permanent.ResourceToken == GoldfishTokenType.Treasure && !tapTreasures && player.Ready(permanent);
                if (canTapArtifact && permanent.Artifact && !inTreasurePool)
                {
                    Mana available = !nativeReady ? UrzaMana
                        : mana.Amount == 1 && !SacrificesForMana(permanent) && !mana.LegendaryColorChoice
                            ? mana with { Colors = mana.Colors | ManaColor.Blue }
                            : mana with { UrzaBlueAlternative = true };
                    Add(available, permanent);
                }
                else if (nativeReady)
                {
                    Add(mana, permanent);
                }
            }
        }

        if (_groups is not null)
        {
            _groups.Refresh(this, player, unavailable, NeededColors(cost) | NeededColors(reserve), forecast?.Spent);
        }
    }

    private static ManaColor NeededColors(Cost? cost)
    {
        ManaColor colors = ManaColor.None;
        if (cost is not null)
        {
            foreach (var symbol in cost.Symbols)
            {
                colors |= symbol.Colors;
            }
        }
        return colors;
    }

    private static bool NeedsCreatureTap(GoldfishPlayer.Permanent source)
    {
        foreach (var rule in source.Card.Rules)
        {
            if (rule.Actions[0].Action == GoldfishOperation.TapWithCreatureForMana && source.Charge >= rule.MinimumCharge)
            {
                return true;
            }
        }
        return false;
    }

    private GoldfishPlayer.Permanent? AdditionalTap(GoldfishPlayer.Permanent owner, int index) =>
        _sources[index].UrzaTap ? null : _additionalTaps?.GetValueOrDefault(owner);

    /// <summary>Pair a mana source with an otherwise idle creature, including one that just entered.</summary>
    private Mana WithCreatureMana(GoldfishPlayer.Permanent source, ReadOnlySpan<int> unavailable, RitualSources? forecast,
        bool canTapTokens, bool canTapArtifact)
    {
        GoldfishPlayer.Permanent? helper = null;
        foreach (var creature in player.Board)
        {
            if (creature.Creature && creature != source && !creature.Tapped && !creature.Removed
                && !unavailable.Contains(creature.Id) && forecast?.Spent.Contains(creature) != true
                && _additionalTaps?.ContainsValue(creature) != true
                && creature.Card.PermanentMana.Amount == 0 && creature.Card.SacrificeMana.Amount == 0
                && !(creature.Artifact && canTapArtifact) && !(CanTapLegendaryCreature && creature.Card.IsLegendary)
                && creature.ResourceToken != GoldfishTokenType.Treasure && !NeedsCreatureTap(creature))
            {
                helper = creature;
                if (!canTapTokens || creature.Id != -1 || !player.Ready(creature))
                {
                    break;
                }
            }
        }

        if (helper is null)
        {
            return default;
        }

        // An otherwise usable green token is the last choice. Its own slot may already have been added.
        if (canTapTokens && helper.Id == -1)
        {
            int slot = Array.IndexOf(_owners, helper, 0, _sourceCount);
            if (slot >= 0)
            {
                _sources[slot] = default;
            }
        }
        (_additionalTaps ??= new())[source] = helper;
        return new Mana(AnyColor, 1);
    }

    /// <summary>Rechecks selected mana with each Talisman restricted to colorless, charging only needed colors.</summary>
    private int TalismanDamage(Cost cost, int tax, int life, int manaSources, int floatingCount)
    {
        if (cost.Symbols.Count == 0)
        {
            return 0;
        }

        int first = floatingCount + 1;
        while (first < manaSources && !SpentTalisman(first))
        {
            first++;
        }

        if (first == manaSources)
        {
            return 0;
        }

        if (_sourceCount > ManaPayment.StackSourceLimit && _talismanUsed.Length < _sourceCount)
        {
            _talismanUsed = new Mana[_sources.Length];
            _talismanAssigned = new int[_sources.Length];
        }

        Span<Mana> used = _sourceCount <= ManaPayment.StackSourceLimit
            ? stackalloc Mana[_sourceCount] : _talismanUsed.AsSpan(0, _sourceCount);
        Span<int> assigned = _sourceCount <= ManaPayment.StackSourceLimit
            ? stackalloc int[_sourceCount] : _talismanAssigned.AsSpan(0, _sourceCount);
        for (int i = 0; i < _sourceCount; i++)
        {
            used[i] = _sources[i] with { Amount = _spent[i] };
        }

        int pain = 0;
        for (int i = first; i < manaSources; i++)
        {
            if (SpentTalisman(i))
            {
                var colored = used[i];
                used[i] = new Mana(ManaColor.Colorless, 1);
                if (!ManaPayment.TryPay(used, cost, assigned, life, tax))
                {
                    used[i] = colored;
                    pain++;
                }
            }
        }

        return pain;
    }

    /// <summary>Chooses distinct colors where possible for the two generic mana spent on Pentad Prism.</summary>
    private int SunburstColors(int manaSources)
    {
        ManaColor colors = ManaColor.None;
        int coloredUnits = 0;
        for (int i = 0; i < manaSources; i++)
        {
            if (_spent[i] > 0 && (_sources[i].Colors & AnyColor) != 0 && (_sources[i].Colors & ManaColor.Colorless) == 0)
            {
                colors |= _sources[i].Colors;
                coloredUnits += _spent[i];
            }
        }

        return Math.Min(2, Math.Min(coloredUnits, System.Numerics.BitOperations.PopCount((uint)colors)));
    }

    /// <summary>Identifies selected Talisman mana that may cost life.</summary>
    private bool SpentTalisman(int index) => _spent[index] > 0 && !_sources[index].UrzaTap && _talismanSources[index];

    /// <summary>Appends a mana source and records the permanent that provides it when applicable.</summary>
    private void Add(Mana mana, GoldfishPlayer.Permanent? owner = null)
    {
        if (_sourceCount == _sources.Length)
        {
            Array.Resize(ref _sources, _sourceCount * 2);
            Array.Resize(ref _owners, _sources.Length);
            Array.Resize(ref _spent, _sources.Length);
            Array.Resize(ref _talismanSources, _sources.Length);
        }

        _sources[_sourceCount] = mana;
        _talismanSources[_sourceCount] = owner?.Card.Name is
            "Talisman of Progress" or "Talisman of Hierarchy" or "Talisman of Creativity";
        _owners[_sourceCount++] = owner;
        _usesConditionalMana |= owner is { Card.ConditionalMana: not ManaCondition.None };
        _hasLegendaryColorChoice |= mana.LegendaryColorChoice;
    }

    /// <summary>Reports remaining mana from the current payment when the caller requests it.</summary>
    private void MeasureManaLeft(Span<int> result, int manaSources, int? floatingCount = null)
    {
        if (result.IsEmpty)
        {
            return;
        }

        int remaining = 0;
        var conditions = ConditionsAfterPayment(floatingCount ?? _floating.Count, manaSources);
        for (int i = 0; i < manaSources; i++)
        {
            remaining += RemainingMana(i, conditions).Amount;
        }

        result[0] = remaining;
    }

    /// <summary>Totals the mana offered by all currently enumerated sources.</summary>
    private int Total()
    {
        int total = 0;
        for (int i = 0; i < _sourceCount; i++)
        {
            total += _sources[i].Amount;
        }

        return total;
    }

    /// <summary>Totals mana consumed by the current payment allocation.</summary>
    private int SpentTotal()
    {
        int total = 0;
        for (int i = 0; i < _sourceCount; i++)
        {
            total += _spent[i];
        }

        return total;
    }
}
